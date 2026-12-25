using System.Globalization;
using GeometryGym.Ifc;
using Reacao.Core.Model;

namespace Reacao.Interop.Ifc;

/// <summary>Resultado de uma importação IFC: o modelo e o que não pôde ser lido.</summary>
public sealed record IfcImportResult(StructuralModel Model, IReadOnlyList<string> Warnings);

/// <summary>
/// Lê o modelo analítico de um arquivo IFC (ADR 0150), o inverso do <see cref="IfcExporter"/>: o primeiro
/// <c>IfcStructuralAnalysisModel</c> do arquivo, com nós, barras, apoios, ligações das pontas e casos de carga.
/// Converte as unidades declaradas no arquivo (SI com prefixo ou convertidas, como polegada e libra-força) para kN e m.
/// </summary>
public static class IfcImporter
{
    private static int Physical(DatabaseIfc db) =>
        db.OfType<IfcBeam>().Count() + db.OfType<IfcColumn>().Count() + db.OfType<IfcSlab>().Count() + db.OfType<IfcWall>().Count()
        + db.OfType<IfcMember>().Count() + db.OfType<IfcFooting>().Count();

    /// <summary>
    /// O STEP aceita comentários e espaço entre a palavra do cabeçalho e o parêntese (<c>FILE_SCHEMA ((...))</c>); a
    /// GeometryGym recusa os dois com "Unrecognized format". Arquivos da buildingSMART vêm assim.
    /// </summary>
    internal static string Normalized(string text)
    {
        if (text.Contains("/*", StringComparison.Ordinal))
            text = WithoutComments(text);
        var data = text.IndexOf("DATA;", StringComparison.Ordinal);
        if (data <= 0)
            return text;
        var header = System.Text.RegularExpressions.Regex.Replace(text[..data], @"\b(FILE_\w+)\s+\(", "$1(");
        return header + text[data..];
    }

    /// <summary>
    /// Tira os comentários <c>/* ... */</c> do STEP (válidos na ISO 10303-21, mas a GeometryGym recusa o arquivo com
    /// "Unrecognized format"); o que está entre apóstrofos é texto e fica.
    /// </summary>
    internal static string WithoutComments(string text)
    {
        var sb = new System.Text.StringBuilder(text.Length);
        var quoted = false;
        for (var i = 0; i < text.Length; i++)
        {
            var c = text[i];
            if (!quoted && c == '/' && i + 1 < text.Length && text[i + 1] == '*')
            {
                var end = text.IndexOf("*/", i + 2, StringComparison.Ordinal);
                i = end < 0 ? text.Length : end + 1;
                continue;
            }

            if (c == '\'')
                quoted = !quoted; // '' dentro do texto vira e desvira: continua dentro
            sb.Append(c);
        }

        return sb.ToString();
    }

    public static IfcImportResult Import(string text)
    {
        ArgumentNullException.ThrowIfNull(text);
        // A GeometryGym fica em laço quando a última instrução não termina em ";" (arquivo cortado): recusa antes.
        if (!text.TrimEnd().EndsWith(';'))
            throw new InvalidDataException("O arquivo IFC está vazio ou incompleto: o texto termina no meio. Ele pode ter sido cortado numa cópia.");
        DatabaseIfc db;
        try
        {
            using var reader = new StringReader(Normalized(text));
            db = new DatabaseIfc(reader);
        }
        catch (Exception e) when (e is not OutOfMemoryException)
        {
            var inner = e is AggregateException a ? a.Flatten().InnerExceptions[0] : e;
            throw new InvalidDataException($"O arquivo IFC não pôde ser lido ({inner.Message}).", e);
        }

        var warnings = new List<string>();
        var analysis = db.OfType<IfcStructuralAnalysisModel>().FirstOrDefault()
            ?? throw new InvalidDataException(Physical(db) is > 0 and var n
                ? $"O IFC tem {n} elemento(s) físico(s) (vigas, pilares, lajes, paredes), mas não tem modelo analítico (IfcStructuralAnalysisModel). O Reação lê só o modelo analítico: exporte-o do programa de origem, ou use o IFC como referência."
                : "O arquivo IFC não tem modelo analítico (IfcStructuralAnalysisModel).");
        if (db.OfType<IfcStructuralAnalysisModel>().Count() > 1)
        {
            warnings.Add("O arquivo tem mais de um modelo analítico; só o primeiro foi lido.");
        }

        var (length, force, mass) = Units(db, warnings);
        var model = new StructuralModel(analysis.PredefinedType == IfcAnalysisModelTypeEnum.IN_PLANE_LOADING_2D ? ModelSpace.PlaneXZ : ModelSpace.Space);
        var items = analysis.IsGroupedBy.SelectMany(r => r.RelatedObjects).ToList();

        // Nós.
        var nodes = new Dictionary<IfcStructuralPointConnection, Node>();
        var used = new HashSet<int>();
        var next = 1;
        int Id(string? name)
        {
            if (int.TryParse(name, NumberStyles.Integer, CultureInfo.InvariantCulture, out var id) && id > 0 && used.Add(id))
            {
                return id;
            }

            while (!used.Add(next))
            {
                next++;
            }

            return next;
        }

        // Busca do nó pelo vértice e, sem ele, pela posição (células de 1e-6 m): os dicionários evitam a busca em lista,
        // que tornava a leitura quadrática (47 mil barras levavam minutos).
        var byVertex = new Dictionary<IfcVertex, Node>(ReferenceEqualityComparer.Instance);
        var byCell = new Dictionary<(long, long, long), List<Node>>();
        static (long, long, long) Cell(double x, double y, double z) => ((long)Math.Floor(x * 1e6), (long)Math.Floor(y * 1e6), (long)Math.Floor(z * 1e6));
        void Index(Node n)
        {
            var key = Cell(n.X, n.Y, n.Z);
            if (!byCell.TryGetValue(key, out var list))
                byCell[key] = list = [];
            list.Add(n);
        }

        foreach (var c in items.OfType<IfcStructuralPointConnection>())
        {
            var p = Point(c.Vertex) ?? throw new InvalidDataException($"Nó \"{c.Name}\" sem coordenadas.");
            var node = model.AddNode(Id(c.Name), p[0] * length, p[1] * length, p[2] * length);
            nodes[c] = node;
            if (c.Vertex is { } vertex)
                byVertex.TryAdd(vertex, node);
            Index(node);
            if (c.AppliedCondition is IfcBoundaryNodeCondition condition)
            {
                var k = Stiffnesses(condition, force, length);
                var fixes = k.Select(double.IsPositiveInfinity).ToArray();
                model.AddSupport(new Support(node, fixes, k.Select(v => double.IsPositiveInfinity(v) ? 0 : v).ToArray()));
            }
            else if (c.AppliedCondition is not null)
            {
                warnings.Add($"Nó {node.Id}: condição de apoio de tipo {c.AppliedCondition.GetType().Name} não lida.");
            }
        }

        Node NodeAt(IfcVertex? vertex)
        {
            if (vertex is not null && byVertex.TryGetValue(vertex, out var hit))
            {
                return hit;
            }

            var p = Point(vertex) ?? throw new InvalidDataException("Ponta de barra sem coordenadas.");
            var (x, y, z) = (p[0] * length, p[1] * length, p[2] * length);
            var (cx, cy, cz) = Cell(x, y, z);
            for (var i = -1; i <= 1; i++)
                for (var j = -1; j <= 1; j++)
                    for (var k = -1; k <= 1; k++)
                        if (byCell.TryGetValue((cx + i, cy + j, cz + k), out var near)
                            && near.FirstOrDefault(n => Math.Abs(n.X - x) + Math.Abs(n.Y - y) + Math.Abs(n.Z - z) < 1e-6) is { } same)
                            return same;
            var added = model.AddNode(Id(null), x, y, z);
            Index(added);
            return added;
        }

        // Barras.
        used.Clear();
        next = 1;
        var members = new Dictionary<IfcStructuralCurveMember, Member>();
        var sections = new Dictionary<IfcProfileDef, Section>();
        var materials = new Dictionary<IfcMaterial, Material>();
        foreach (var c in items.OfType<IfcStructuralCurveMember>())
        {
            var edge = c.Representation?.Representations.SelectMany(r => r.Items).OfType<IfcEdge>().FirstOrDefault()
                ?? throw new InvalidDataException($"Barra \"{c.Name}\" sem aresta (IfcEdge).");
            var start = NodeAt(edge.EdgeStart);
            var end = NodeAt(edge.EdgeEnd);
            var (section, material) = SectionAndMaterial(c, sections, materials, length, force, mass, warnings);
            var id = Id(c.Name);
            var behavior = c.PredefinedType is IfcStructuralCurveMemberTypeEnum.PIN_JOINED_MEMBER or IfcStructuralCurveMemberTypeEnum.TENSION_MEMBER
                or IfcStructuralCurveMemberTypeEnum.COMPRESSION_MEMBER or IfcStructuralCurveMemberTypeEnum.CABLE
                ? MemberBehavior.Truss
                : MemberBehavior.Frame;
            var limit = c.PredefinedType switch
            {
                IfcStructuralCurveMemberTypeEnum.TENSION_MEMBER or IfcStructuralCurveMemberTypeEnum.CABLE => AxialLimit.TensionOnly,
                IfcStructuralCurveMemberTypeEnum.COMPRESSION_MEMBER => AxialLimit.CompressionOnly,
                _ => AxialLimit.None,
            };
            EndConnection Connection(Node node)
            {
                var rel = c.ConnectedBy.FirstOrDefault(r => r.RelatedStructuralConnection is IfcStructuralPointConnection p && nodes.TryGetValue(p, out var n) && ReferenceEquals(n, node));
                if (rel?.AppliedCondition is not IfcBoundaryNodeCondition condition)
                {
                    return EndConnection.Rigid;
                }

                var k = Stiffnesses(condition, force, length);
                return new EndConnection(k[0], k[1], k[2], k[3], k[4], k[5]);
            }

            var roll = model.Space == ModelSpace.PlaneXZ || c.Axis is null ? 0.0 : Roll(start, end, section, material, c.Axis);
            members[c] = model.AddMember(new Member(id, start, end, section, material, behavior)
            {
                RollAngle = roll,
                AxialLimit = limit,
                ConnectionAtStart = Connection(start),
                ConnectionAtEnd = Connection(end),
            });
        }

        // Lajes e paredes: superfície plana com contorno, aberturas, espessura e material.
        used.Clear();
        next = 1;
        var plates = new Dictionary<IfcStructuralSurfaceMember, Plate>();
        foreach (var s in items.OfType<IfcStructuralSurfaceMember>())
        {
            var plate = Surface(s, Id, materials, length, force, mass, warnings);
            if (plate is not null)
            {
                plates[s] = model.SetPlate(plate);
            }
        }

        var cases = new Dictionary<IfcStructuralLoadCase, LoadCase>(ReferenceEqualityComparer.Instance);
        foreach (var lc in analysis.LoadedBy.OfType<IfcStructuralLoadCase>())
        {
            cases[lc] = ImportCase(model, lc, nodes, members, plates, length, force, warnings);
        }

        var skipped = 0;
        foreach (var group in analysis.LoadedBy.Where(g => g is not IfcStructuralLoadCase))
        {
            // Combinação: casos ligados com fator (IfcRelAssignsToGroupByFactor) ou sem (fator 1).
            var terms = group.PredefinedType == IfcLoadGroupTypeEnum.LOAD_COMBINATION
                ? group.IsGroupedBy.OrderBy(r => r.StepId).SelectMany(r => r.RelatedObjects.Select(o => (Object: o, Factor: r is IfcRelAssignsToGroupByFactor f ? f.Factor : 1.0))).ToList()
                : [];
            if (terms.Count == 0 || terms.Any(t => t.Object is not IfcStructuralLoadCase lc || !cases.ContainsKey(lc)))
            {
                skipped++;
                continue;
            }

            model.AddCombination(new LoadCombination(group.Name ?? "combinação", terms.Select(t => (cases[(IfcStructuralLoadCase)t.Object], t.Factor)).ToList())
            {
                Kind = Enum.TryParse<CombinationKind>(group.Purpose, out var kind) ? kind : CombinationKind.User,
                Description = string.IsNullOrEmpty(group.Description) ? null : group.Description,
            });
        }

        if (skipped > 0)
        {
            warnings.Add($"{skipped} grupo(s) de carga que não são casos nem combinações de casos: não lidos.");
        }

        return new IfcImportResult(model, warnings);
    }

    private static LoadCase ImportCase(
        StructuralModel model,
        IfcStructuralLoadCase lc,
        Dictionary<IfcStructuralPointConnection, Node> nodes,
        Dictionary<IfcStructuralCurveMember, Member> members,
        Dictionary<IfcStructuralSurfaceMember, Plate> plates,
        double length,
        double force,
        List<string> warnings)
    {
        var weight = lc.SelfWeightCoefficients;
        var selfWeight = weight is not null && (weight.Item1 != 0 || weight.Item2 != 0 || weight.Item3 != 0);
        if (selfWeight && (weight!.Item1 != 0 || weight.Item2 != 0 || weight.Item3 > 0))
        {
            warnings.Add($"Caso \"{lc.Name}\": peso próprio fora da vertical para baixo; lido só o componente vertical.");
        }

        var c = new LoadCase(lc.Name ?? "caso", selfWeight) { SelfWeightFactor = selfWeight ? -weight!.Item3 : 1.0 };
        c.Nature = Enum.TryParse<LoadNature>(lc.Purpose, out var nature) ? nature : lc.ActionType switch
        {
            IfcActionTypeEnum.PERMANENT_G => LoadNature.Permanent,
            IfcActionTypeEnum.VARIABLE_Q => LoadNature.Variable,
            IfcActionTypeEnum.EXTRAORDINARY_A => LoadNature.Exceptional,
            _ => LoadNature.Unspecified,
        };
        model.AddLoadCase(c);

        foreach (var action in lc.IsGroupedBy.SelectMany(r => r.RelatedObjects).OfType<IfcStructuralAction>())
        {
            var target = action.AssignedToStructuralItem?.RelatingElement;
            var global = action.GlobalOrLocal != IfcGlobalOrLocalEnum.LOCAL_COORDS;
            if (target is IfcStructuralPointConnection point && nodes.TryGetValue(point, out var node) && action.AppliedLoad is IfcStructuralLoadSingleForce f)
            {
                c.Add(new NodalLoad(node, f.ForceX * force, f.ForceY * force, f.ForceZ * force, Moment(f.MomentX) * force * length, Moment(f.MomentY) * force * length, Moment(f.MomentZ) * force * length));
            }
            else if (target is IfcStructuralCurveMember curve && members.TryGetValue(curve, out var member) && action is IfcStructuralCurveAction ca)
            {
                CurveLoad(c, member, ca, global, length, force, warnings);
            }
            else if (target is IfcStructuralSurfaceMember surface && plates.TryGetValue(surface, out var plate)
                && action is IfcStructuralPlanarAction && action.AppliedLoad is IfcStructuralLoadPlanarForce pf)
            {
                // Uma componente por carga: o z local fora do global; no global, a componente que vier.
                var area = force / (length * length);
                var (value, direction) = !global ? (pf.PlanarForceZ, ShellLoadDirection.LocalZ)
                    : Math.Abs(pf.PlanarForceX) > 0 ? (pf.PlanarForceX, ShellLoadDirection.GlobalX)
                    : Math.Abs(pf.PlanarForceY) > 0 ? (pf.PlanarForceY, ShellLoadDirection.GlobalY)
                    : (pf.PlanarForceZ, ShellLoadDirection.GlobalZ);
                if (global && new[] { pf.PlanarForceX, pf.PlanarForceY, pf.PlanarForceZ }.Count(v => Math.Abs(Moment(v)) > 0) > 1)
                {
                    warnings.Add($"Caso \"{c.Name}\", placa {plate.Id}: força por área inclinada; lida só uma componente.");
                }

                c.Add(new PlatePressure(plate.Id, Moment(value) * area, direction));
            }
            else
            {
                warnings.Add($"Caso \"{c.Name}\": ação {action.GetType().Name} com carga {action.AppliedLoad?.GetType().Name} não lida.");
            }
        }

        return c;
    }

    private static void CurveLoad(LoadCase c, Member member, IfcStructuralCurveAction action, bool global, double length, double force, List<string> warnings)
    {
        var projected = action.ProjectedOrTrue == IfcProjectedOrTrueLengthEnum.PROJECTED_LENGTH;
        var linear = force / length;
        switch (action.AppliedLoad)
        {
            case IfcStructuralLoadLinearForce q when action.PredefinedType == IfcStructuralCurveActivityTypeEnum.CONST:
                foreach (var (d, v) in Components(global, q.LinearForceX, q.LinearForceY, q.LinearForceZ))
                {
                    c.Add(new MemberUniformLoad(member, d, v * linear, projected && global));
                }

                Unread(q.LinearMomentX, q.LinearMomentY, q.LinearMomentZ, "momento distribuído", c, member, warnings);
                break;
            case IfcStructuralLoadTemperature t:
                c.Add(new MemberTemperatureLoad(member, t.DeltaT_Constant));
                Unread(t.DeltaT_Y, t.DeltaT_Z, 0, "diferença de temperatura entre faces", c, member, warnings);
                break;
            case IfcStructuralLoadConfiguration { Values.Count: 2 } cfg
                when action.PredefinedType is IfcStructuralCurveActivityTypeEnum.POLYGONAL or IfcStructuralCurveActivityTypeEnum.LINEAR
                    && cfg.Values[0] is IfcStructuralLoadLinearForce a && cfg.Values[1] is IfcStructuralLoadLinearForce b:
                var (x0, x1) = cfg.Locations.Count == 2 ? (cfg.Locations[0][0] * length, cfg.Locations[1][0] * length) : (0.0, member.Length);
                var start = Components(global, a.LinearForceX, a.LinearForceY, a.LinearForceZ).ToDictionary(p => p.Direction, p => p.Value);
                var end = Components(global, b.LinearForceX, b.LinearForceY, b.LinearForceZ).ToDictionary(p => p.Direction, p => p.Value);
                foreach (var d in start.Keys.Union(end.Keys))
                {
                    c.Add(new MemberDistributedLoad(member, d, start.GetValueOrDefault(d) * linear, end.GetValueOrDefault(d) * linear, x0, x1, projected && global));
                }

                break;
            case IfcStructuralLoadConfiguration { Values.Count: 1 } cfg
                when action.PredefinedType == IfcStructuralCurveActivityTypeEnum.DISCRETE && cfg.Values[0] is IfcStructuralLoadSingleForce p && cfg.Locations.Count == 1:
                var x = cfg.Locations[0][0] * length;
                foreach (var (d, v) in Components(global, p.ForceX, p.ForceY, p.ForceZ))
                {
                    c.Add(new MemberPointLoad(member, d, v * force, x));
                }

                foreach (var (d, v) in Components(global, Moment(p.MomentX), Moment(p.MomentY), Moment(p.MomentZ)))
                {
                    c.Add(new MemberPointMoment(member, d, v * force * length, x));
                }

                break;
            default:
                warnings.Add($"Caso \"{c.Name}\", barra {member.Id}: carga {action.AppliedLoad?.GetType().Name} ({action.PredefinedType}) não lida.");
                break;
        }
    }

    private static void Unread(double a, double b, double d, string what, LoadCase c, Member member, List<string> warnings)
    {
        if (Moment(a) != 0 || Moment(b) != 0 || Moment(d) != 0)
        {
            warnings.Add($"Caso \"{c.Name}\", barra {member.Id}: {what} não lido.");
        }
    }

    /// <summary>A GeometryGym devolve NaN para atributo opcional ausente.</summary>
    private static double Moment(double v) => double.IsNaN(v) ? 0 : v;

    private static IEnumerable<(LoadDirection Direction, double Value)> Components(bool global, double x, double y, double z)
    {
        var values = new[] { Moment(x), Moment(y), Moment(z) };
        var directions = global
            ? new[] { LoadDirection.GlobalX, LoadDirection.GlobalY, LoadDirection.GlobalZ }
            : new[] { LoadDirection.LocalX, LoadDirection.LocalY, LoadDirection.LocalZ };
        for (var i = 0; i < 3; i++)
        {
            if (values[i] != 0)
            {
                yield return (directions[i], values[i]);
            }
        }
    }

    /// <summary>Ângulo de giro do Reação que leva o z local da barra ao <c>Axis</c> do arquivo.</summary>
    private static double Roll(Node start, Node end, Section section, Material material, IfcDirection axis)
    {
        var a = new[] { axis.DirectionRatioX, axis.DirectionRatioY, Moment(axis.DirectionRatioZ) };
        var plain = new Member(0, start, end, section, material).LocalAxes();
        double Dot(int row) => plain[row, 0] * a[0] + plain[row, 1] * a[1] + plain[row, 2] * a[2];
        foreach (var sign in new[] { 1.0, -1.0 })
        {
            var roll = sign * Math.Atan2(Dot(1), Dot(2));
            var z = new Member(0, start, end, section, material) { RollAngle = roll }.LocalAxes();
            var norm = Math.Sqrt(a.Sum(v => v * v));
            if (Math.Abs(z[2, 0] * a[0] + z[2, 1] * a[1] + z[2, 2] * a[2] - norm) < 1e-9 * Math.Max(1, norm))
            {
                return Math.Abs(roll) < 1e-15 ? 0 : roll;
            }
        }

        return 0;
    }

    private static (Section, Material) SectionAndMaterial(
        IfcStructuralCurveMember c,
        Dictionary<IfcProfileDef, Section> sections,
        Dictionary<IfcMaterial, Material> materials,
        double length,
        double force,
        double mass,
        List<string> warnings)
    {
        var mp = c.MaterialSelect switch
        {
            IfcMaterialProfileSetUsage u => u.ForProfileSet.MaterialProfiles.FirstOrDefault(),
            IfcMaterialProfileSet s => s.MaterialProfiles.FirstOrDefault(),
            IfcMaterialProfile p => p,
            _ => null,
        };
        if (mp?.Profile is null || mp.Material is null)
        {
            throw new InvalidDataException($"Barra \"{c.Name}\" sem perfil e material (IfcMaterialProfile).");
        }

        if (!sections.TryGetValue(mp.Profile, out var section))
        {
            var p = Properties(mp.Profile.HasProperties.SelectMany(x => x.Properties.Values));
            double L(string name, int power) => p.GetValueOrDefault(name) * Math.Pow(length, power);
            if (!p.ContainsKey("CrossSectionArea"))
            {
                warnings.Add($"Perfil \"{mp.Profile.ProfileName}\" sem Pset_ProfileMechanical: área e inércias nulas.");
            }
            else if (!p.ContainsKey("TorsionalConstantX"))
            {
                warnings.Add($"Perfil \"{mp.Profile.ProfileName}\" sem constante de torção (TorsionalConstantX): J nula, a preencher antes de calcular pórtico.");
            }

            sections[mp.Profile] = section = new Section(
                mp.Profile.ProfileName ?? mp.Name ?? "perfil",
                L("CrossSectionArea", 2),
                L("MomentOfInertiaY", 4),
                L("MomentOfInertiaZ", 4),
                L("TorsionalConstantX", 4),
                L("ShearAreaY", 2),
                L("ShearAreaZ", 2),
                L("WarpingConstant", 6));
        }

        return (section, MaterialOf(mp.Material, materials, length, force, mass));
    }

    private static Plate? Surface(
        IfcStructuralSurfaceMember s,
        Func<string?, int> id,
        Dictionary<IfcMaterial, Material> materials,
        double length,
        double force,
        double mass,
        List<string> warnings)
    {
        var face = s.Representation?.Representations.SelectMany(r => r.Items).OfType<IfcFaceSurface>().FirstOrDefault();
        var material = s.MaterialSelect switch
        {
            IfcMaterial m => m,
            IfcMaterialLayerSetUsage u => u.ForLayerSet.MaterialLayers.FirstOrDefault()?.Material,
            IfcMaterialLayerSet ls => ls.MaterialLayers.FirstOrDefault()?.Material,
            IfcMaterialLayer l => l.Material,
            _ => null,
        };
        var thickness = s.Thickness * length;
        if (face is null || material is null || !(thickness > 0))
        {
            warnings.Add($"Superfície \"{s.Name}\": sem face plana, material ou espessura; não lida.");
            return null;
        }

        List<Vector3>? Loop(IfcLoop? loop)
        {
            var points = loop switch
            {
                IfcPolyLoop p => p.Polygon.Select(c => (IfcCartesianPoint?)c).ToList(),
                IfcEdgeLoop e => e.EdgeList.Select(o => (o.Orientation ? o.EdgeElement.EdgeStart : o.EdgeElement.EdgeEnd) is IfcVertexPoint { VertexGeometry: IfcCartesianPoint c } ? c : null).ToList(),
                _ => null,
            };
            return points is null || points.Any(c => c is null) ? null
                : points.Select(c => new Vector3(c!.CoordinateX * length, c.CoordinateY * length, (double.IsNaN(c.CoordinateZ) ? 0 : c.CoordinateZ) * length)).ToList();
        }

        var outerBound = face.Bounds.OfType<IfcFaceOuterBound>().FirstOrDefault() ?? face.Bounds.FirstOrDefault();
        var outline = Loop(outerBound?.Bound);
        if (outline is not { Count: >= 3 })
        {
            warnings.Add($"Superfície \"{s.Name}\": contorno que não é polígono; não lida.");
            return null;
        }

        var openings = face.Bounds.Where(b => !ReferenceEquals(b, outerBound)).Select(b => Loop(b.Bound)).ToList();
        if (openings.Any(o => o is null))
        {
            warnings.Add($"Superfície \"{s.Name}\": abertura que não é polígono; ficou de fora.");
        }

        // x local: a direção de referência do plano, quando não é o 1º lado (que já é o padrão).
        Vector3? axisX = null;
        if (face.FaceSurface is IfcPlane { Position.RefDirection: { } r })
        {
            var x = new Vector3(r.DirectionRatioX, r.DirectionRatioY, double.IsNaN(r.DirectionRatioZ) ? 0 : r.DirectionRatioZ);
            var first = outline[1] - outline[0];
            if (x.Length > 0 && first.Length > 0 && Vector3.Dot(x.Normalized(), first.Normalized()) < 1 - 1e-9)
                axisX = x.Normalized();
        }

        var plate = new Plate(id(s.Name), outline, thickness, MaterialOf(material, materials, length, force, mass), Math.Min(0.5, Math.Sqrt(PlaneGeometry.Area(outline)) / 4))
        {
            Name = string.IsNullOrEmpty(s.Description) ? null : s.Description,
            Openings = openings.Where(o => o is { Count: >= 3 }).Cast<IReadOnlyList<Vector3>>().ToList() is { Count: > 0 } holes ? holes : null,
            Kind = Plate.IsVertical(outline) ? PlateKind.Wall : PlateKind.Slab,
            LocalAxisX = axisX,
        };
        return plate;
    }

    private static Material MaterialOf(IfcMaterial ifc, Dictionary<IfcMaterial, Material> materials, double length, double force, double mass)
    {
        if (!materials.TryGetValue(ifc, out var material))
        {
            var p = Properties(ifc.HasProperties.SelectMany(x => x.Properties.Values));
            var stress = force / (length * length);
            materials[ifc] = material = new Material(
                ifc.Name ?? "material",
                p.GetValueOrDefault("YoungModulus") * stress,
                p.GetValueOrDefault(IfcNames.UnitWeight) * force / Math.Pow(length, 3),
                p.GetValueOrDefault("ShearModulus") * stress,
                p.GetValueOrDefault("ThermalExpansionCoefficient"),
                p.GetValueOrDefault("MassDensity") * mass / IfcExporter.Kilo / Math.Pow(length, 3))
            {
                Kind = ifc.HasProperties.SelectMany(x => x.Properties.Values).OfType<IfcPropertySingleValue>()
                    .FirstOrDefault(x => x.Name == IfcNames.Kind)?.NominalValue?.Value is string k && Enum.TryParse<MaterialKind>(k, out var kind) ? kind : MaterialKind.Unspecified,
                Fy = p.TryGetValue(IfcNames.Fy, out var fy) ? fy * stress : null,
                Fu = p.TryGetValue(IfcNames.Fu, out var fu) ? fu * stress : null,
            };
        }

        return material;
    }

    private static Dictionary<string, double> Properties(IEnumerable<IfcProperty> properties)
    {
        var values = new Dictionary<string, double>();
        foreach (var p in properties.OfType<IfcPropertySingleValue>())
        {
            if (p.NominalValue?.Value is IConvertible v and not string)
            {
                values[p.Name] = v.ToDouble(CultureInfo.InvariantCulture);
            }
        }

        return values;
    }

    /// <summary>Rigidezes (kN/m, kN·m/rad): travado = infinito, livre = 0.</summary>
    private static double[] Stiffnesses(IfcBoundaryNodeCondition c, double force, double length)
    {
        double T(IfcTranslationalStiffnessSelect? s) => s is null ? 0 : s.Rigid ? double.PositiveInfinity : (s.Stiffness?.Measure ?? 0) * force / length;
        double R(IfcRotationalStiffnessSelect? s) => s is null ? 0 : s.Rigid ? double.PositiveInfinity : (s.Stiffness?.Measure ?? 0) * force * length;
        return new[] { T(c.TranslationalStiffnessX), T(c.TranslationalStiffnessY), T(c.TranslationalStiffnessZ), R(c.RotationalStiffnessX), R(c.RotationalStiffnessY), R(c.RotationalStiffnessZ) };
    }

    private static double[]? Point(IfcVertex? vertex) =>
        vertex is IfcVertexPoint { VertexGeometry: IfcCartesianPoint p } ? new[] { p.CoordinateX, p.CoordinateY, double.IsNaN(p.CoordinateZ) ? 0 : p.CoordinateZ } : null;

    /// <summary>
    /// Fatores do arquivo para m, kN e kg, pelas unidades de comprimento, força e massa do projeto: SI com prefixo ou
    /// convertidas (polegada, libra-força...). As unidades derivadas (pressão, inércia...) saem dessas três.
    /// </summary>
    private static (double Length, double Force, double Mass) Units(DatabaseIfc db, List<string> warnings)
    {
        var units = db.Project?.UnitsInContext?.Units.OfType<IfcNamedUnit>().ToList() ?? new List<IfcNamedUnit>();
        double Scale(IfcUnitEnum type, string name)
        {
            var unit = units.FirstOrDefault(u => u.UnitType == type);
            var factor = unit is null ? 1 : Factor(unit);
            if (double.IsNaN(factor))
            {
                warnings.Add($"Unidade de {name} não reconhecida ({unit!.GetType().Name}): lida como SI.");
                return 1;
            }

            return factor;
        }

        // A unidade SI de massa é o grama com prefixo KILO.
        var mass = units.Any(u => u.UnitType == IfcUnitEnum.MASSUNIT) ? Scale(IfcUnitEnum.MASSUNIT, "massa") / IfcExporter.Kilo : 1;
        return (Scale(IfcUnitEnum.LENGTHUNIT, "comprimento"), Scale(IfcUnitEnum.FORCEUNIT, "força") / IfcExporter.Kilo, mass);
    }

    /// <summary>Quantas unidades SI sem prefixo cabem na unidade, ou NaN se não der para saber.</summary>
    private static double Factor(IfcUnit? unit) => unit switch
    {
        IfcSIUnit si => si.Prefix switch
        {
            IfcSIPrefix.MEGA => 1e6,
            IfcSIPrefix.KILO => 1e3,
            IfcSIPrefix.DECI => 1e-1,
            IfcSIPrefix.CENTI => 1e-2,
            IfcSIPrefix.MILLI => 1e-3,
            _ => 1,
        },
        IfcConversionBasedUnit { ConversionFactor: { ValueComponent.Value: IConvertible v } f } =>
            v.ToDouble(CultureInfo.InvariantCulture) * Factor(f.UnitComponent),
        _ => double.NaN,
    };
}
