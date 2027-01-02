using System.Globalization;
using GeometryGym.Ifc;
using Reacao.Core.IO;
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
        var settings = IfcModelSettings.Write(model);
        var modelSet = new List<IfcProperty> { new IfcPropertySingleValue(db, IfcNames.Settings, new IfcText(settings)) };
        // Em pedaços: a GeometryGym grava e lê texto longo em tempo quadrático (95 kB levavam 2 s na ida e 5 s na volta).
        if (IfcModelSettings.Elements(model, settings) is { } elements)
            modelSet.AddRange(IfcNames.Chunks(elements).Select((c, i) => new IfcPropertySingleValue(db, $"{IfcNames.Elements}.{i + 1}", new IfcText(c))));
        _ = new IfcPropertySet(analysis, IfcNames.ModelSet, modelSet);

        // Só os nós das barras: o IFC exige que o nó analítico ligue ao menos uma barra (os de cascas e sólidos não vão).
        var used = model.Members.SelectMany(m => new[] { m.Start.Id, m.End.Id }).ToHashSet();
        var nodes = new Dictionary<int, IfcStructuralPointConnection>();
        foreach (var n in model.Nodes.Where(n => used.Contains(n.Id)).OrderBy(n => n.Id))
        {
            nodes[n.Id] = new IfcStructuralPointConnection(analysis, new IfcVertexPoint(new IfcCartesianPoint(db, n.X, n.Y, n.Z)))
            {
                Name = n.Id.ToString(CultureInfo.InvariantCulture),
            };
        }

        if (model.Supports.Count(s => !nodes.ContainsKey(s.Node.Id)) is > 0 and var loose)
            warnings.Add($"{loose} apoio(s) em nó sem barra não vão (o IFC analítico só leva os nós das barras).");
        foreach (var s in model.Supports.Where(s => nodes.ContainsKey(s.Node.Id)))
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
            // Dados de projeto do Reação (tipo da barra, flambagem, flechas) e furos na alma, para a volta: outros programas ignoram.
            var ownMember = new List<IfcProperty>();
            if (m.Design is { IsDefault: false } design)
                ownMember.Add(new IfcPropertySingleValue(db, IfcNames.Design, new IfcText(IfcNames.Json(design))));
            if (m.WebOpenings.Count > 0)
                ownMember.Add(new IfcPropertySingleValue(db, IfcNames.WebOpenings, new IfcText(IfcNames.Json(m.WebOpenings))));
            if (m.Modifiers is { } modifiers)
                ownMember.Add(new IfcPropertySingleValue(db, IfcNames.Modifiers, new IfcText(IfcNames.Json(modifiers))));
            if (m.Criterion is { } criterion)
                ownMember.Add(new IfcPropertySingleValue(db, IfcNames.Criterion, new IfcText(IfcNames.Json(criterion))));
            if (!m.OffsetAtStart.IsZero || !m.OffsetAtEnd.IsZero)
                ownMember.Add(new IfcPropertySingleValue(db, IfcNames.Offsets, new IfcText(IfcNames.Json(new[] { m.OffsetAtStart, m.OffsetAtEnd }))));
            if (m.Foundation is { IsActive: true } foundation)
                ownMember.Add(new IfcPropertySingleValue(db, IfcNames.Foundation, new IfcText(IfcNames.Json(foundation))));
            if (m.Placement is { } placement)
                ownMember.Add(new IfcPropertySingleValue(db, IfcNames.Placement, new IfcText(IfcNames.Json(placement))));
            if (ownMember.Count > 0)
                _ = new IfcPropertySet(member, IfcNames.MemberSet, ownMember);
        }

        var ordered = model.Members.OrderBy(m => m.Id).ToList();
        Warn(ordered, m => !m.IsPrismatic, "seção variável exportada com a seção inicial.", warnings);
        Warn(ordered, m => !m.OffsetAtStart.IsZero || !m.OffsetAtEnd.IsZero, "trecho rígido só no conjunto Reacao_Member, que outros programas não leem (a barra vai de nó a nó).", warnings);
        Warn(ordered, m => m.Foundation is { IsActive: true }, "base elástica só no conjunto Reacao_Member, que outros programas não leem.", warnings);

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
            var own = new List<IfcProperty>();
            if (p.System is not null) { lost.Add("tipo de laje (nervuras, vigotas, alveolar)"); own.Add(new IfcPropertySingleValue(db, IfcNames.SlabSystem, new IfcText(IfcNames.Json(p.System)))); }
            if (p.Regions is { Count: > 0 }) { lost.Add("regiões (maciça, capitel, rebaixo)"); own.Add(new IfcPropertySingleValue(db, IfcNames.Regions, new IfcText(IfcNames.Json(p.Regions)))); }
            if (p.Tendons is { Count: > 0 }) { lost.Add("cabos de protensão"); own.Add(new IfcPropertySingleValue(db, IfcNames.Tendons, new IfcText(IfcNames.Json(p.Tendons)))); }
            if (p.StiffnessFactor != 1) { lost.Add("fator de rigidez"); own.Add(new IfcPropertySingleValue(db, IfcNames.Stiffness, new IfcReal(p.StiffnessFactor))); }
            if (p.TwistFactor != 1) { lost.Add("fator de torção"); own.Add(new IfcPropertySingleValue(db, IfcNames.Twist, new IfcReal(p.TwistFactor))); }
            if (p.Hinged) { lost.Add("apoio sem continuidade"); own.Add(new IfcPropertySingleValue(db, IfcNames.Hinged, new IfcBoolean(true))); }
            if (p.FoundationModulus is { } soil) { lost.Add("base elástica de solo"); own.Add(new IfcPropertySingleValue(db, IfcNames.FoundationModulus, new IfcReal(soil))); }
            if (p.SoilPressure is { } allowable) { lost.Add("tensão admissível do solo"); own.Add(new IfcPropertySingleValue(db, IfcNames.SoilPressure, new IfcReal(allowable))); }
            // Sem perda para os outros programas (desenho e malha), mas o Reação quer de volta.
            if (p.Alignment != PlateAlignment.Middle) own.Add(new IfcPropertySingleValue(db, IfcNames.Alignment, new IfcLabel(p.Alignment.ToString())));
            own.Add(new IfcPropertySingleValue(db, IfcNames.MeshSize, new IfcReal(p.MeshSize)));
            // O Reação lê de volta pelo conjunto próprio; os outros programas veem a superfície maciça.
            _ = new IfcPropertySet(plates[p.Id], IfcNames.PlateSet, own);
            if (lost.Count > 0)
                solid.Add((p.Id, string.Join(", ", lost)));
        }

        // Um aviso por tipo de perda: a barra de mensagens mostra só os primeiros, e um por laje esconderia os outros.
        warnings.AddRange(solid.GroupBy(x => x.Lost).Select(g => (g.Count() == 1 ? $"Placa {g.First().Plate}: exportada como superfície maciça"
            : $"Placas {string.Join(", ", g.Take(10).Select(x => x.Plate))}{(g.Count() > 10 ? $" e mais {g.Count() - 10}" : "")}: exportadas como superfície maciça")
            + $"; {g.Key} vão só no conjunto Reacao_Plate, que outros programas não leem."));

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

        // O IFC leva o pórtico de barras com placas, apoios, cargas e combinações; o resto é avisado, para não sumir em silêncio.
        if (ExchangeLosses.Warning(model, ExchangeParts.Supports | ExchangeParts.Loads | ExchangeParts.Combinations | ExchangeParts.Plates | ExchangeParts.Settings | ExchangeParts.Elements) is { } left)
        {
            warnings.Insert(0, left); // primeiro: a barra de mensagens mostra só os três primeiros avisos
        }

        if (ExchangeLosses.OnlyForReacao(model) is { } reacaoOnly)
            warnings.Insert(warnings.Count > 0 && warnings[0].StartsWith("Não exportados", StringComparison.Ordinal) ? 1 : 0, reacaoOnly);

        return new IfcExportResult(db.ToString(FormatIfcSerialization.STEP), warnings);
    }

    /// <summary>Um aviso por tipo, com as barras: um por barra encheria a barra de mensagens.</summary>
    private static void Warn(IEnumerable<Member> members, Func<Member, bool> has, string what, List<string> warnings)
    {
        var ids = members.Where(has).Select(m => m.Id).ToList();
        if (ids.Count > 0)
            warnings.Add($"{(ids.Count == 1 ? "Barra" : "Barras")} {string.Join(", ", ids.Take(10))}{(ids.Count > 10 ? $" e mais {ids.Count - 10}" : "")}: {what}");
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
            Description = c.Description,
        };
        if (IfcNames.CaseData.From(c) is { } data)
            _ = new IfcPropertySet(lc, IfcNames.CaseSet, new IfcPropertySingleValue(db, IfcNames.Case, new IfcText(IfcNames.Json(data))));
        if (c.IncludeSelfWeight)
        {
            lc.SelfWeightCoefficients = Tuple.Create(0.0, 0.0, -c.SelfWeightFactor);
        }

        if (c.NodalLoads.Count(l => !nodes.ContainsKey(l.Node.Id)) is > 0 and var loose)
            warnings.Add($"Caso {c.Name}: {loose} carga(s) em nó sem barra não vão (o IFC analítico só leva os nós das barras).");
        foreach (var l in c.NodalLoads.Where(l => nodes.ContainsKey(l.Node.Id)))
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
            var panel = model.FindLoadPanel(l.Panel);
            var share = panel is null ? null : PanelLoadDistribution.Distribute(model, panel, l);
            fromPanels.AddRange(Merged(share?.Loads ?? []));
            var unassigned = share?.Unassigned ?? 0;
            if (panel is not null && share is { Loads.Count: 0 } && Math.Abs(unassigned) > 1e-9)
            {
                // Pano sem barra nenhuma: vai como pressão nas placas do mesmo plano que ficam dentro dele, como no cálculo.
                var covered = 0.0;
                foreach (var (plate, sign) in PlatesUnder(model, panel).Where(x => plates.ContainsKey(x.Plate.Id)))
                {
                    var force = new IfcStructuralLoadPlanarForce(db);
                    var v = l.Value * Kilo;
                    switch (l.Direction)
                    {
                        case LoadDirection.GlobalX: force.PlanarForceX = v; break;
                        case LoadDirection.GlobalY: force.PlanarForceY = v; break;
                        case LoadDirection.GlobalZ: force.PlanarForceZ = v; break;
                        default: force.PlanarForceZ = sign * v; break;
                    }

                    _ = new IfcStructuralPlanarAction(lc, plates[plate.Id], force, l.Direction is LoadDirection.GlobalX or LoadDirection.GlobalY or LoadDirection.GlobalZ, false) { Name = IfcNames.PanelTag };
                    covered += PlaneGeometry.Area(plate.Outline);
                }

                unassigned = Math.Abs(l.Value) * Math.Max(0, PlaneGeometry.Area(panel.Outline) - covered);
            }

            if (panel is null || Math.Abs(unassigned) > 1e-6 * Math.Max(1, Math.Abs(l.Value) * PlaneGeometry.Area(panel.Outline)))
            {
                warnings.Add($"Caso \"{c.Name}\", pano {l.Panel}: {(panel is null ? "o pano não existe e a carga ficou" : FormattableString.Invariant($"{Math.Abs(unassigned):0.###} kN sem barra nem placa perto ficaram"))} fora do arquivo.");
            }
        }

        var panelShare = fromPanels.ToHashSet(ReferenceEqualityComparer.Instance);
        foreach (var l in c.DistributedLoads.Concat(fromPanels))
        {
            var (a, b) = (Vector(l.Direction, l.StartValue * Kilo), Vector(l.Direction, l.EndValue * Kilo));
            var configuration = new IfcStructuralLoadConfiguration(
                new IfcStructuralLoadLinearForce(db, a.V[0], a.V[1], a.V[2], 0, 0, 0),
                l.StartPosition,
                new IfcStructuralLoadLinearForce(db, b.V[0], b.V[1], b.V[2], 0, 0, 0),
                l.EndPosition ?? l.Member.Length);
            var action = new IfcStructuralCurveAction(lc, members[l.Member.Id], configuration, a.Global, l.Projected, IfcStructuralCurveActivityTypeEnum.POLYGONAL);
            // A parte de um pano leva a marca: o Reação a troca de volta pelo pano quando o conjunto Reacao_Model traz os panos.
            if (panelShare.Contains(l))
                action.Name = IfcNames.PanelTag;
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
        foreach (var l in c.PlatePressures.Where(l => l.Gradient is null && plates.ContainsKey(l.Plate)))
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
            + c.PlatePressures.Count - platePressures + c.PlateLineLoads.Count + c.StairLoads.Count;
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
        if (m.Fck is { } fck)
            own.AddProperty(new IfcPropertySingleValue(db, IfcNames.Fck, new IfcPressureMeasure(fck * Kilo)));
        if (m.Grade is { } grade)
            own.AddProperty(new IfcPropertySingleValue(db, IfcNames.Grade, new IfcLabel(grade)));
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
        if (s.Profile is not null || s.AxisOnLocalY is not null || s.Bounds is not null)
        {
            // Perfil de catálogo e posição (em pé ou deitado), para a verificação pela norma na volta.
            var own = new IfcProfileProperties(profile) { Name = IfcNames.ProfileSet };
            if (s.Profile is { } catalog)
                own.AddProperty(new IfcPropertySingleValue(db, IfcNames.Catalog, new IfcText(IfcNames.Json(catalog))));
            if (s.AxisOnLocalY is { } axis)
                own.AddProperty(new IfcPropertySingleValue(db, IfcNames.Axis, new IfcLabel(axis.ToString())));
            if (s.Bounds is { } bounds)
                own.AddProperty(new IfcPropertySingleValue(db, IfcNames.Bounds, new IfcText(IfcNames.Json(bounds))));
        }

        return profile;
    }

    /// <summary>Placas no plano do pano com o contorno todo dentro dele, e o sinal da normal da placa em relação à do pano.</summary>
    private static IEnumerable<(Plate Plate, double Sign)> PlatesUnder(StructuralModel model, LoadPanel panel)
    {
        var normal = PlaneGeometry.Normal(panel.Outline);
        var origin = panel.Outline[0];
        var u = (panel.Outline[1] - origin).Normalized();
        var w = Vector3.Cross(normal, u);
        (double X, double Y) To2D(Vector3 q) => (Vector3.Dot(q - origin, u), Vector3.Dot(q - origin, w));
        var polygon = panel.Outline.Select(To2D).ToArray();
        foreach (var plate in model.Plates)
        {
            var own = PlaneGeometry.Normal(plate.Outline);
            if (Math.Abs(Vector3.Dot(own, normal)) < 1 - 1e-6 || plate.Outline.Any(q => Math.Abs(Vector3.Dot(q - origin, normal)) > 1e-3))
                continue;

            // Cada vértice um milímetro para dentro da placa: contorno da placa sobre o do pano conta como dentro.
            var center = plate.Outline.Aggregate((a, b) => a + b) * (1.0 / plate.Outline.Count);
            if (plate.Outline.All(q => Inside(polygon, To2D(q + (center - q).Normalized() * 1e-3))))
                yield return (plate, Math.Sign(Vector3.Dot(own, normal)));
        }
    }

    private static bool Inside((double X, double Y)[] polygon, (double X, double Y) p)
    {
        var inside = false;
        for (int i = 0, j = polygon.Length - 1; i < polygon.Length; j = i++)
        {
            var (a, b) = (polygon[i], polygon[j]);
            if ((a.Y > p.Y) != (b.Y > p.Y) && p.X < (b.X - a.X) * (p.Y - a.Y) / (b.Y - a.Y) + a.X)
                inside = !inside;
        }

        return inside;
    }
}

internal static class IfcNames
{
    public const string MaterialSet = "Reacao_Material";
    public const string UnitWeight = "UnitWeight";
    public const string Kind = "Kind";
    public const string Fy = "Fy";
    public const string Fu = "Fu";
    public const string Fck = "Fck";
    public const string Grade = "Grade";
    public const string ProfileSet = "Reacao_Profile";
    public const string Catalog = "Catalog";
    public const string Axis = "AxisOnLocalY";
    public const string MemberSet = "Reacao_Member";
    public const string Design = "Design";
    public const string WebOpenings = "WebOpenings";
    public const string PlateSet = "Reacao_Plate";
    public const string ReinforcementSet = "Reacao_Reinforcement";

    /// <summary>
    /// Conjunto do Reação com este nome, também no nome antigo "Pset_Reacao..." (até 25/12/2026): o prefixo "Pset_" é
    /// reservado aos conjuntos da buildingSMART (regra PSE001 do validador).
    /// </summary>
    public static bool Is(string? actual, string set) => actual == set || actual == "Pset_" + set.Replace("_", "", StringComparison.Ordinal);
    public const string SlabSystem = "System";
    public const string Regions = "Regions";
    public const string Tendons = "Tendons";
    public const string Stiffness = "StiffnessFactor";
    public const string Twist = "TwistFactor";
    public const string Hinged = "Hinged";
    public const string FoundationModulus = "FoundationModulus";
    public const string SoilPressure = "SoilPressure";
    public const string Alignment = "Alignment";
    public const string MeshSize = "MeshSize";
    public const string Modifiers = "Modifiers";
    public const string Criterion = "Criterion";
    public const string Placement = "Placement";
    public const string Bounds = "Bounds";
    public const string Offsets = "Offsets";
    public const string Foundation = "Foundation";
    public const string CaseSet = "Reacao_LoadCase";
    public const string Case = "Case";
    public const string ModelSet = "Reacao_Model";
    public const string Settings = "Settings";
    public const string Elements = "Elements";
    public const string PanelTag = "Reacao:pano";

    /// <summary>Texto em pedaços de até 4 000 caracteres, na ordem.</summary>
    public static IEnumerable<string> Chunks(string text)
    {
        for (var i = 0; i < text.Length; i += 4000)
            yield return text.Substring(i, Math.Min(4000, text.Length - i));
    }

    /// <summary>O que o caso tem além das cargas; a imperfeição aponta o caso de origem pelo nome.</summary>
    internal sealed record CaseData(
        LoadOccurrence Occurrence, string? GammaClass, string? PsiClass, string? Color, WindCaseOrigin? WindOrigin,
        string? ImperfectionSource, LoadDirection? ImperfectionDirection, double? ImperfectionAngle)
    {
        public static CaseData? From(LoadCase c) =>
            c.Occurrence == default && c.GammaClass is null && c.PsiClass is null && c.Color is null && c.WindOrigin is null && c.Imperfection is null
                ? null
                : new(c.Occurrence, c.GammaClass, c.PsiClass, c.Color, c.WindOrigin, c.Imperfection?.Source.Name, c.Imperfection?.Direction, c.Imperfection?.Angle);
    }

    private static readonly System.Text.Json.JsonSerializerOptions Options = new()
    {
        PropertyNamingPolicy = System.Text.Json.JsonNamingPolicy.CamelCase,
        DefaultIgnoreCondition = System.Text.Json.Serialization.JsonIgnoreCondition.WhenWritingNull,
        Converters = { new System.Text.Json.Serialization.JsonStringEnumConverter() },
    };

    public static string Json<T>(T value) => System.Text.Json.JsonSerializer.Serialize(value, Options);

    public static T? FromJson<T>(string? text) where T : class
    {
        if (string.IsNullOrWhiteSpace(text))
            return null;
        try { return System.Text.Json.JsonSerializer.Deserialize<T>(text, Options); }
        catch (System.Text.Json.JsonException) { return null; }
    }

}
