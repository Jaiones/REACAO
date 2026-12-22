using System.Globalization;
using GeometryGym.Ifc;
using Reacao.Core.Model;
using Reacao.Core.Preprocessing;

namespace Reacao.Interop.Ifc;

/// <summary>Resultado de uma exportação IFC: o arquivo (texto STEP) e o que ficou de fora.</summary>
public sealed record IfcExportResult(string Text, IReadOnlyList<string> Warnings);

/// <summary>
/// Exporta o modelo analítico para IFC4 (ADR 0150): nós como <c>IfcStructuralPointConnection</c>, barras como
/// <c>IfcStructuralCurveMember</c> (com o z local do Reação como <c>Axis</c>), apoios e ligações das pontas por
/// <c>IfcBoundaryNodeCondition</c>, casos de carga por <c>IfcStructuralLoadCase</c>. O arquivo vai em unidades SI
/// (N, m, Pa, kg), como a GeometryGym declara; o núcleo trabalha em kN e m. O que não tem equivalente vai para a lista
/// de avisos e não entra no arquivo.
/// </summary>
public static class IfcExporter
{
    /// <summary>kN → N, kN/m² → Pa, t/m³ → kg/m³, kN/m → N/m, kN·m → N·m.</summary>
    internal const double Kilo = 1000.0;

    public static IfcExportResult Export(StructuralModel model, string name = "Reação")
    {
        ArgumentNullException.ThrowIfNull(model);
        var warnings = new List<string>();
        var db = new DatabaseIfc(GeometryGym.Ifc.ModelView.Ifc4NotAssigned);
        var building = new IfcBuilding(db, name);
        _ = new IfcProject(building, name, IfcUnitAssignment.Length.Metre);
        var analysis = new IfcStructuralAnalysisModel(
            building,
            name,
            model.Space == ModelSpace.PlaneXZ ? IfcAnalysisModelTypeEnum.IN_PLANE_LOADING_2D : IfcAnalysisModelTypeEnum.LOADING_3D);

        var nodes = new Dictionary<int, IfcStructuralPointConnection>();
        foreach (var n in model.Nodes.OrderBy(n => n.Id))
        {
            nodes[n.Id] = new IfcStructuralPointConnection(analysis, new IfcVertexPoint(new IfcCartesianPoint(db, n.X, n.Y, n.Z)))
            {
                Name = n.Id.ToString(CultureInfo.InvariantCulture),
            };
        }

        foreach (var s in model.Supports)
        {
            if (s.Axes is not null)
            {
                warnings.Add($"Apoio inclinado no nó {s.Node.Id}: exportado nos eixos globais.");
            }

            nodes[s.Node.Id].AppliedCondition = Condition(db, $"apoio {s.Node.Id}", s.Fixes.Select((f, i) => f ? double.PositiveInfinity : s.Springs[i]).ToArray());
        }

        var usages = new Dictionary<(Section, Material), IfcMaterialProfileSetUsage>();
        var materials = new Dictionary<Material, IfcMaterial>();
        var members = new Dictionary<int, IfcStructuralCurveMember>();
        foreach (var m in model.Members.OrderBy(m => m.Id))
        {
            Warn(m, warnings);
            if (!usages.TryGetValue((m.Section, m.Material), out var usage))
            {
                if (!materials.TryGetValue(m.Material, out var material))
                {
                    materials[m.Material] = material = Material(db, m.Material);
                }

                var profile = Profile(db, m.Section);
                usages[(m.Section, m.Material)] = usage = new IfcMaterialProfileSetUsage(new IfcMaterialProfileSet(m.Section.Name, new IfcMaterialProfile(m.Section.Name, material, profile)));
            }

            var axes = m.LocalAxes();
            var z = new IfcDirection(db, axes[2, 0], axes[2, 1], axes[2, 2]);
            var start = new IfcStructuralCurveMember.ExtremityAttributes();
            var end = new IfcStructuralCurveMember.ExtremityAttributes();
            if (m.ConnectionAtStart != EndConnection.Rigid)
            {
                start.BoundaryCondition = Condition(db, $"início da barra {m.Id}", m.ConnectionAtStart.Stiffnesses);
            }

            if (m.ConnectionAtEnd != EndConnection.Rigid)
            {
                end.BoundaryCondition = Condition(db, $"fim da barra {m.Id}", m.ConnectionAtEnd.Stiffnesses);
            }

            var member = new IfcStructuralCurveMember(analysis, nodes[m.Start.Id], start, nodes[m.End.Id], end, usage, z, m.Id)
            {
                PredefinedType = (m.Behavior, m.AxialLimit) switch
                {
                    (_, AxialLimit.TensionOnly) => IfcStructuralCurveMemberTypeEnum.TENSION_MEMBER,
                    (_, AxialLimit.CompressionOnly) => IfcStructuralCurveMemberTypeEnum.COMPRESSION_MEMBER,
                    (MemberBehavior.Truss, _) => IfcStructuralCurveMemberTypeEnum.PIN_JOINED_MEMBER,
                    _ => IfcStructuralCurveMemberTypeEnum.RIGID_JOINED_MEMBER,
                },
            };
            members[m.Id] = member;
        }

        // Lajes e paredes: superfície do modelo analítico (contorno, aberturas, espessura e material).
        var plates = new Dictionary<int, IfcStructuralSurfaceMember>();
        var solid = new List<(int Plate, string Lost)>();
        foreach (var p in model.Plates.OrderBy(p => p.Id))
        {
            if (!materials.TryGetValue(p.Material, out var material))
            {
                materials[p.Material] = material = Material(db, p.Material);
            }

            plates[p.Id] = Surface(db, analysis, p, material);
            var lost = new List<string>();
            if (p.System is not null) lost.Add("tipo de laje (nervuras, vigotas, alveolar)");
            if (p.Regions is { Count: > 0 }) lost.Add("regiões (maciça, capitel, rebaixo)");
            if (p.Tendons is { Count: > 0 }) lost.Add("cabos de protensão");
            if (p.StiffnessFactor != 1) lost.Add("fator de rigidez");
            if (lost.Count > 0)
            {
                solid.Add((p.Id, string.Join(", ", lost)));
            }
        }

        // Um aviso por tipo de perda: a barra de mensagens mostra só os primeiros, e um por laje esconderia os outros.
        warnings.AddRange(solid.GroupBy(x => x.Lost).Select(g => (g.Count() == 1 ? $"Placa {g.First().Plate}: exportada como superfície maciça"
            : $"Placas {string.Join(", ", g.Take(10).Select(x => x.Plate))}{(g.Count() > 10 ? $" e mais {g.Count() - 10}" : "")}: exportadas como superfície maciça")
            + $"; ficaram de fora {g.Key}."));

        var cases = new Dictionary<LoadCase, IfcStructuralLoadCase>(ReferenceEqualityComparer.Instance);
        foreach (var c in model.LoadCases)
        {
            cases[c] = ExportCase(db, analysis, model, c, nodes, members, plates, warnings);
        }

        // Combinação = grupo LOAD_COMBINATION com os casos ligados por IfcRelAssignsToGroupByFactor, um por termo (na ordem).
        foreach (var combination in model.Combinations)
        {
            var group = new IfcStructuralLoadGroup(analysis, combination.Name, IfcLoadGroupTypeEnum.LOAD_COMBINATION)
            {
                Purpose = combination.Kind.ToString(),
                Description = combination.Description ?? "",
            };
            foreach (var (c, factor) in combination.Terms)
            {
                _ = new IfcRelAssignsToGroupByFactor(new[] { cases[c] }, group, factor);
            }
        }

        if (model.Shells.Count > 0 || model.Solids.Count > 0)
        {
            warnings.Add("Cascas e sólidos: não exportados (só nós, barras, placas, apoios e cargas de barra, de nó e de placa).");
        }

        if (model.Diaphragms.Count > 0 || model.EqualConstraints.Count > 0 || model.RigidBodies.Count > 0)
        {
            warnings.Add("Diafragmas e restrições entre nós: não exportados.");
        }

        // O IFC leva o pórtico de barras: o resto do modelo fica no .reacao e é avisado, para não sumir em silêncio.
        var left = new List<string>();
        void Left(int count, string what)
        {
            if (count > 0)
                left.Add($"{count} {what}");
        }

        Left(model.LoadPanels.Count, "pano(s) de carga (a carga deles vai repartida nas barras)");
        Left(model.DesignCriteria.Count, "critério(s) de projeto");
        Left(model.Foundations.Count, "fundação(ões)");
        Left(model.Connections.Count, "ligação(ões)");
        Left(model.Reinforcements.Count + model.SlabReinforcements.Count, "armadura(s) adotada(s)");
        Left(model.SeismicCases.Count, "caso(s) sísmico(s)");
        Left(model.Wind is null ? 0 : 1, "dado(s) do vento (os casos gerados vão como casos comuns)");
        if (left.Count > 0)
        {
            warnings.Add($"Não exportados (ficam só no .reacao): {string.Join(", ", left)}.");
        }

        return new IfcExportResult(db.ToString(FormatIfcSerialization.STEP), warnings);
    }

    private static void Warn(Member m, List<string> warnings)
    {
        if (!m.IsPrismatic)
        {
            warnings.Add($"Barra {m.Id}: seção variável exportada com a seção inicial.");
        }

        if (!m.OffsetAtStart.IsZero || !m.OffsetAtEnd.IsZero)
        {
            warnings.Add($"Barra {m.Id}: trecho rígido não exportado.");
        }

        if (m.Foundation is { IsActive: true })
        {
            warnings.Add($"Barra {m.Id}: base elástica não exportada.");
        }

        if (m.Modifiers is not null)
        {
            warnings.Add($"Barra {m.Id}: modificadores de rigidez não exportados.");
        }
    }

    private static IfcStructuralLoadCase ExportCase(
        DatabaseIfc db,
        IfcStructuralAnalysisModel analysis,
        StructuralModel model,
        LoadCase c,
        Dictionary<int, IfcStructuralPointConnection> nodes,
        Dictionary<int, IfcStructuralCurveMember> members,
        Dictionary<int, IfcStructuralSurfaceMember> plates,
        List<string> warnings)
    {
        var lc = new IfcStructuralLoadCase(analysis, c.Name)
        {
            ActionType = c.Nature switch
            {
                LoadNature.Permanent => IfcActionTypeEnum.PERMANENT_G,
                LoadNature.Exceptional or LoadNature.Seismic => IfcActionTypeEnum.EXTRAORDINARY_A,
                LoadNature.Unspecified => IfcActionTypeEnum.NOTDEFINED,
                _ => IfcActionTypeEnum.VARIABLE_Q,
            },
            Purpose = c.Nature.ToString(),
        };
        if (c.IncludeSelfWeight)
        {
            lc.SelfWeightCoefficients = Tuple.Create(0.0, 0.0, -c.SelfWeightFactor);
        }

        foreach (var l in c.NodalLoads)
        {
            var f = new IfcStructuralLoadSingleForce(db, l.Fx * Kilo, l.Fy * Kilo, l.Fz * Kilo) { MomentX = l.Mx * Kilo, MomentY = l.My * Kilo, MomentZ = l.Mz * Kilo };
            _ = new IfcStructuralPointAction(lc, nodes[l.Node.Id], f, true);
        }

        foreach (var l in c.UniformLoads)
        {
            var (v, global) = Vector(l.Direction, l.Value * Kilo);
            _ = new IfcStructuralCurveAction(lc, members[l.Member.Id], new IfcStructuralLoadLinearForce(db, v[0], v[1], v[2], 0, 0, 0), global, l.Projected, IfcStructuralCurveActivityTypeEnum.CONST);
        }

        // O IFC não tem pano: a carga dele vai como o cálculo a reparte nas barras.
        var fromPanels = new List<MemberDistributedLoad>();
        foreach (var l in c.PanelLoads)
        {
            var share = model.FindLoadPanel(l.Panel) is { } panel ? PanelLoadDistribution.Distribute(model, panel, l) : null;
            fromPanels.AddRange(Merged(share?.Loads ?? []));
            if (share is null || Math.Abs(share.Unassigned) > 1e-9)
            {
                warnings.Add($"Caso \"{c.Name}\", pano {l.Panel}: {(share is null ? "o pano não existe e a carga ficou" : FormattableString.Invariant($"{Math.Abs(share.Unassigned):0.###} kN sem barra perto ficaram"))} fora do arquivo.");
            }
        }

        foreach (var l in c.DistributedLoads.Concat(fromPanels))
        {
            var (a, b) = (Vector(l.Direction, l.StartValue * Kilo), Vector(l.Direction, l.EndValue * Kilo));
            var configuration = new IfcStructuralLoadConfiguration(
                new IfcStructuralLoadLinearForce(db, a.V[0], a.V[1], a.V[2], 0, 0, 0),
                l.StartPosition,
                new IfcStructuralLoadLinearForce(db, b.V[0], b.V[1], b.V[2], 0, 0, 0),
                l.EndPosition ?? l.Member.Length);
            _ = new IfcStructuralCurveAction(lc, members[l.Member.Id], configuration, a.Global, l.Projected, IfcStructuralCurveActivityTypeEnum.POLYGONAL);
        }

        foreach (var l in c.PointLoads)
        {
            var (v, global) = Vector(l.Direction, l.Value * Kilo);
            _ = new IfcStructuralCurveAction(lc, members[l.Member.Id], new IfcStructuralLoadSingleForce(db, v[0], v[1], v[2]), l.Position, global);
        }

        foreach (var l in c.PointMoments)
        {
            var (v, global) = Vector(l.Direction, l.Value * Kilo);
            var f = new IfcStructuralLoadSingleForce(db, 0, 0, 0) { MomentX = v[0], MomentY = v[1], MomentZ = v[2] };
            _ = new IfcStructuralCurveAction(lc, members[l.Member.Id], f, l.Position, global);
        }

        foreach (var l in c.TemperatureLoads)
        {
            if (l.GradientY != 0 || l.GradientZ != 0 || (l.UniformAtEnd ?? l.Uniform) != l.Uniform)
            {
                // O IFC dá a diferença de temperatura entre as faces (ΔT_Y, ΔT_Z), que pede a altura da seção; o Reação
                // guarda o gradiente por metro.
                warnings.Add($"Temperatura na barra {l.Member.Id} (caso \"{c.Name}\"): só a parte uniforme foi exportada.");
            }

            _ = new IfcStructuralCurveAction(lc, members[l.Member.Id], new IfcStructuralLoadTemperature(db, l.Uniform, 0, 0), false, false, IfcStructuralCurveActivityTypeEnum.CONST);
        }

        // Pressão na placa: força por área na superfície, no z local (a normal do contorno) ou num eixo global.
        var platePressures = 0;
        foreach (var l in c.PlatePressures.Where(l => plates.ContainsKey(l.Plate)))
        {
            var v = l.Value * Kilo;
            var force = new IfcStructuralLoadPlanarForce(db);
            switch (l.Direction)
            {
                case ShellLoadDirection.GlobalX: force.PlanarForceX = v; break;
                case ShellLoadDirection.GlobalY: force.PlanarForceY = v; break;
                default: force.PlanarForceZ = v; break;
            }

            _ = new IfcStructuralPlanarAction(lc, plates[l.Plate], force, l.Direction != ShellLoadDirection.LocalZ, false);
            platePressures++;
        }

        var others = c.DistributedMoments.Count + c.Elongations.Count + c.SupportDisplacements.Count + c.ShellPressures.Count + c.ShellTemperatures.Count
            + c.ShellPointLoads.Count + c.ShellEdgeLoads.Count + c.SolidFaceLoads.Count + c.SolidTemperatures.Count + c.SolidPressures.Count
            + c.PlatePressures.Count - platePressures;
        if (others > 0)
        {
            warnings.Add($"Caso \"{c.Name}\": {others} carga(s) sem equivalente exportado (momento distribuído, alongamento imposto, recalque, cargas de casca, sólido ou placa).");
        }

        return lc;
    }

    /// <summary>
    /// Junta os degraus de um pano em cada barra (centenas por barra, dezenas de MB no arquivo) em até quatro trechos
    /// lineares, cada um com a mesma força e o mesmo momento dos degraus que substitui.
    /// </summary>
    internal static IEnumerable<MemberDistributedLoad> Merged(IReadOnlyList<MemberDistributedLoad> steps)
    {
        foreach (var bar in steps.GroupBy(l => (l.Member, l.Direction, l.Projected)))
        {
            var runs = new List<List<MemberDistributedLoad>>();
            foreach (var l in bar.OrderBy(l => l.StartPosition))
            {
                // Vão pequeno entre degraus é da grade do pano; o grande é trecho sem carga.
                if (runs.Count == 0 || l.StartPosition - End(runs[^1][^1]) > l.Member.Length / 20)
                    runs.Add([]);
                runs[^1].Add(l);
            }

            foreach (var part in runs.SelectMany(run => run.Chunk((run.Count + 3) / 4)))
            {
                var (from, to) = (part[0].StartPosition, End(part[^1]));
                var (force, moment) = (0.0, 0.0);
                foreach (var l in part)
                {
                    var length = End(l) - l.StartPosition;
                    force += (l.StartValue + l.EndValue) / 2 * length;
                    moment += l.StartValue * length * (l.StartPosition - from + length / 2) + (l.EndValue - l.StartValue) * length / 2 * (l.StartPosition - from + 2 * length / 3);
                }

                var span = to - from;
                var (mean, tilt) = (force / span, 6 * (moment - force * span / 2) / (span * span));
                yield return new MemberDistributedLoad(part[0].Member, bar.Key.Direction, mean - tilt, mean + tilt, from, to, bar.Key.Projected);
            }
        }

        static double End(MemberDistributedLoad l) => l.EndPosition ?? l.Member.Length;
    }

    /// <summary>Componentes da carga numa direção e se ela é global (true) ou local (false).</summary>
    private static (double[] V, bool Global) Vector(LoadDirection d, double value) => d switch
    {
        LoadDirection.LocalX => (new[] { value, 0, 0 }, false),
        LoadDirection.LocalY => (new[] { 0, value, 0 }, false),
        LoadDirection.LocalZ => (new[] { 0, 0, value }, false),
        LoadDirection.GlobalX => (new[] { value, 0, 0 }, true),
        LoadDirection.GlobalY => (new[] { 0, value, 0 }, true),
        _ => (new[] { 0, 0, value }, true),
    };

    /// <summary>Condição de nó: infinito = travado, 0 = livre, outro valor = mola (kN/m e kN·m/rad → N/m e N·m/rad).</summary>
    private static IfcBoundaryNodeCondition Condition(DatabaseIfc db, string name, IReadOnlyList<double> k)
    {
        IfcTranslationalStiffnessSelect T(double v) => double.IsPositiveInfinity(v) ? new(true) : v == 0 ? new(false) : new(v * Kilo);
        IfcRotationalStiffnessSelect R(double v) => double.IsPositiveInfinity(v) ? new(true) : v == 0 ? new(false) : new(v * Kilo);
        return new IfcBoundaryNodeCondition(db, name, T(k[0]), T(k[1]), T(k[2]), R(k[3]), R(k[4]), R(k[5]));
    }

    private static IfcMaterial Material(DatabaseIfc db, Material m)
    {
        var material = new IfcMaterial(db, m.Name);
        var mechanical = new IfcMaterialProperties("Pset_MaterialMechanical", material);
        mechanical.AddProperty(new IfcPropertySingleValue(db, "YoungModulus", new IfcModulusOfElasticityMeasure(m.ElasticModulus * Kilo)));
        if (m.ShearModulus > 0)
        {
            mechanical.AddProperty(new IfcPropertySingleValue(db, "ShearModulus", new IfcModulusOfElasticityMeasure(m.ShearModulus * Kilo)));
        }

        mechanical.AddProperty(new IfcPropertySingleValue(db, "ThermalExpansionCoefficient", new IfcThermalExpansionCoefficientMeasure(m.ThermalExpansion)));
        var common = new IfcMaterialProperties("Pset_MaterialCommon", material);
        common.AddProperty(new IfcPropertySingleValue(db, "MassDensity", new IfcMassDensityMeasure(m.MassDensity * Kilo)));

        // O peso específico não tem propriedade padrão no IFC4 (o Reação o guarda à parte da massa).
        var own = new IfcMaterialProperties(IfcNames.MaterialSet, material);
        own.AddProperty(new IfcPropertySingleValue(db, IfcNames.UnitWeight, new IfcReal(m.UnitWeight * Kilo)));
        if (m.Kind != MaterialKind.Unspecified)
            own.AddProperty(new IfcPropertySingleValue(db, IfcNames.Kind, new IfcLabel(m.Kind.ToString())));
        if (m.Fy is { } fy)
            own.AddProperty(new IfcPropertySingleValue(db, IfcNames.Fy, new IfcPressureMeasure(fy * Kilo)));
        if (m.Fu is { } fu)
            own.AddProperty(new IfcPropertySingleValue(db, IfcNames.Fu, new IfcPressureMeasure(fu * Kilo)));
        return material;
    }

    /// <summary>
    /// Placa como <c>IfcStructuralSurfaceMember</c> SHELL: face no plano (origem no 1º canto, z = normal do contorno, x = o
    /// x local da placa ou o 1º lado), contorno como laço externo e cada abertura como laço interno.
    /// </summary>
    private static IfcStructuralSurfaceMember Surface(DatabaseIfc db, IfcStructuralAnalysisModel analysis, Plate p, IfcMaterial material)
    {
        var o = p.Outline[0];
        var z = PlaneGeometry.Normal(p.Outline);
        var x = p.LocalAxisX ?? p.Outline[1] - o;
        x = (x - z * Vector3.Dot(x, z)).Normalized();
        IfcPolyLoop Loop(IReadOnlyList<Vector3> polygon) => new(polygon.Select(v => new IfcCartesianPoint(db, v.X, v.Y, v.Z)));
        var bounds = new List<IfcFaceBound> { new IfcFaceOuterBound(Loop(p.Outline), true) };
        bounds.AddRange((p.Openings ?? []).Select(h => new IfcFaceBound(Loop(h), true)));
        var plane = new IfcPlane(new IfcAxis2Placement3D(new IfcCartesianPoint(db, o.X, o.Y, o.Z), new IfcDirection(db, z.X, z.Y, z.Z), new IfcDirection(db, x.X, x.Y, x.Z)));
        return new IfcStructuralSurfaceMember(analysis, new IfcFaceSurface(bounds, plane, true), material, p.Id, p.Thickness)
        {
            PredefinedType = IfcStructuralSurfaceMemberTypeEnum.SHELL,
            Name = p.Id.ToString(CultureInfo.InvariantCulture),
            Description = p.Name ?? "",
        };
    }

    private static IfcProfileDef Profile(DatabaseIfc db, Section s)
    {
        var profile = new IfcProfileDef(db, s.Name) { ProfileType = IfcProfileTypeEnum.AREA };
        var properties = new IfcProfileProperties(profile) { Name = "Pset_ProfileMechanical" };
        properties.AddProperty(new IfcPropertySingleValue(db, "CrossSectionArea", new IfcAreaMeasure(s.Area)));
        properties.AddProperty(new IfcPropertySingleValue(db, "MomentOfInertiaY", new IfcMomentOfInertiaMeasure(s.InertiaY)));
        properties.AddProperty(new IfcPropertySingleValue(db, "MomentOfInertiaZ", new IfcMomentOfInertiaMeasure(s.InertiaZ)));
        properties.AddProperty(new IfcPropertySingleValue(db, "TorsionalConstantX", new IfcMomentOfInertiaMeasure(s.TorsionConstant)));
        properties.AddProperty(new IfcPropertySingleValue(db, "ShearAreaY", new IfcAreaMeasure(s.ShearAreaY)));
        properties.AddProperty(new IfcPropertySingleValue(db, "ShearAreaZ", new IfcAreaMeasure(s.ShearAreaZ)));
        properties.AddProperty(new IfcPropertySingleValue(db, "WarpingConstant", new IfcWarpingConstantMeasure(s.WarpingConstant)));
        return profile;
    }
}

/// <summary>Nomes do conjunto de propriedades próprio do Reação no IFC.</summary>
internal static class IfcNames
{
    public const string MaterialSet = "Pset_ReacaoMaterial";
    public const string UnitWeight = "UnitWeight";
    public const string Kind = "Kind";
    public const string Fy = "Fy";
    public const string Fu = "Fu";
}
