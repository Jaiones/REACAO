using System.Globalization;
using GeometryGym.Ifc;
using Reacao.Core.Model;

namespace Reacao.Interop.Ifc;

/// <summary>
/// Fatores do arquivo para o núcleo: comprimento (m), força (kN), massa (kg) e as derivadas já em kN e m: tensão e
/// módulos (kN/m²), massa específica (t/m³), força por comprimento (kN/m) e por área (kN/m²).
/// </summary>
internal sealed record IfcUnits(double Length, double Force, double Mass, double Stress, double Density, double LinearForce, double PlanarForce);

/// <summary>Resultado de uma importação IFC: o modelo e o que não pôde ser lido.</summary>
/// <param name="NodesOnMembers">
/// Nós ligados a uma barra que caem no meio dela sem dividi-la (como a grelha do IfcOpenShell grava as vigas): a tela
/// pergunta se divide, com <c>PanelMesher.SplitMembersAtNodes</c>.
/// </param>
public sealed record IfcImportResult(StructuralModel Model, IReadOnlyList<string> Warnings, int NodesOnMembers = 0);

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
        // Objetivos e métricas (restrições de projeto) não entram no modelo analítico, e a GeometryGym recusa o arquivo
        // quando eles vêm sem data ("$"), como o BlenderBIM grava: saem antes da leitura, linha a linha.
        var body = text[data..];
        if (body.Contains("IFCOBJECTIVE(", StringComparison.Ordinal) || body.Contains("IFCMETRIC(", StringComparison.Ordinal))
            body = System.Text.RegularExpressions.Regex.Replace(body, @"(?m)^\s*#\d+\s*=\s*IFC(OBJECTIVE|METRIC|RELASSOCIATESCONSTRAINT)\(.*\);\s*$\n?", "");
        return header + body;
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
        // A GeometryGym fica em laço quando a última instrução não termina em ";" (arquivo cortado): recusa antes. Sem o fecho do
        // ISO 10303-21, o corte caiu entre duas instruções, e a importação traria só parte do modelo sem avisar.
        if (!text.TrimEnd().EndsWith(';') || !text.Contains("END-ISO-10303-21", StringComparison.OrdinalIgnoreCase))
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
                ? $"O IFC tem {n} elemento(s) físico(s) (vigas, pilares, lajes, paredes), mas não tem modelo analítico (IfcStructuralAnalysisModel). O Reação lê só o modelo analítico: exporte-o do programa de origem, ou abra o IFC como máscara de fundo (painel Máscaras > Importar), para lançar a estrutura por cima."
                : "O arquivo IFC não tem modelo analítico (IfcStructuralAnalysisModel).");
        if (db.OfType<IfcStructuralAnalysisModel>().Count() > 1)
        {
            warnings.Add("O arquivo tem mais de um modelo analítico; só o primeiro foi lido.");
        }

        var units = Units(db, warnings);
        var (length, force) = (units.Length, units.Force);
        var model = new StructuralModel(analysis.PredefinedType == IfcAnalysisModelTypeEnum.IN_PLANE_LOADING_2D ? ModelSpace.PlaneXZ : ModelSpace.Space);
        var items = analysis.IsGroupedBy.SelectMany(r => r.RelatedObjects).ToList();
        // Elemento sem posicionamento próprio usa o do modelo analítico (SharedPlacement), como o RFEM grava as lajes.
        var shared = analysis.SharedPlacement;

        // Nós. Cada tipo numera à parte: o nó que aparece só na ponta de uma barra recebe o próximo número livre de nó.
        var nodes = new Dictionary<IfcStructuralPointConnection, Node>();
        var nodeId = Ids();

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
            var p = Placement(c.ObjectPlacement, shared)(Point(c.Vertex) ?? throw new InvalidDataException($"Nó \"{c.Name}\" sem coordenadas."));
            var node = model.AddNode(nodeId(c.Name), p[0] * length, p[1] * length, p[2] * length);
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

        // Ponta da barra fora do nó a que ela está ligada (IfcRelConnectsStructuralMember): o nó mais perto entre os ligados,
        // com a diferença como excentricidade (trecho rígido), como o IfcOpenShell grava a grelha com vigas apoiadas.
        var eccentric = 0;
        (Node Node, Vector3 Offset) EndAt(IfcVertex? vertex, Func<double[], double[]> place, IReadOnlyList<Node> connected, Node? other)
        {
            var p = place(Point(vertex) ?? throw new InvalidDataException("Ponta de barra sem coordenadas."));
            var (x, y, z) = (p[0] * length, p[1] * length, p[2] * length);
            var near = connected.Where(n => n != other).OrderBy(n => (n.X - x) * (n.X - x) + (n.Y - y) * (n.Y - y) + (n.Z - z) * (n.Z - z)).FirstOrDefault();
            var node = Existing(vertex, x, y, z);
            if (node is not null || near is null)
                return (node ?? NodeAt(vertex, place), Vector3.Zero);
            eccentric++;
            return (near, new Vector3(x - near.X, y - near.Y, z - near.Z));
        }

        Node? Existing(IfcVertex? vertex, double x, double y, double z)
        {
            if (vertex is not null && byVertex.TryGetValue(vertex, out var hit))
                return hit;
            var (cx, cy, cz) = Cell(x, y, z);
            for (var i = -1; i <= 1; i++)
                for (var j = -1; j <= 1; j++)
                    for (var k = -1; k <= 1; k++)
                        if (byCell.TryGetValue((cx + i, cy + j, cz + k), out var near)
                            && near.FirstOrDefault(n => Math.Abs(n.X - x) + Math.Abs(n.Y - y) + Math.Abs(n.Z - z) < 1e-6) is { } same)
                            return same;
            return null;
        }

        Node NodeAt(IfcVertex? vertex, Func<double[], double[]> place)
        {

            var p = place(Point(vertex) ?? throw new InvalidDataException("Ponta de barra sem coordenadas."));
            var (x, y, z) = (p[0] * length, p[1] * length, p[2] * length);
            if (Existing(vertex, x, y, z) is { } same)
                return same;
            var added = model.AddNode(nodeId(null), x, y, z);
            Index(added);
            return added;
        }

        // Barras.
        var memberId = Ids();
        var members = new Dictionary<IfcStructuralCurveMember, Member>();
        var sections = new Dictionary<IfcProfileDef, Section>();
        var materials = new Dictionary<IfcMaterial, Material>();
        foreach (var c in items.OfType<IfcStructuralCurveMember>())
        {
            var edge = c.Representation?.Representations.SelectMany(r => r.Items).OfType<IfcEdge>().FirstOrDefault()
                ?? throw new InvalidDataException($"Barra \"{c.Name}\" sem aresta (IfcEdge).");
            var place = Placement(c.ObjectPlacement, shared);
            var connected = c.ConnectedBy.Select(r => r.RelatedStructuralConnection).OfType<IfcStructuralPointConnection>()
                .Where(nodes.ContainsKey).Select(x => nodes[x]).ToList();
            var (start, offsetAtStart) = EndAt(edge.EdgeStart, place, connected, null);
            var (end, offsetAtEnd) = EndAt(edge.EdgeEnd, place, connected, start);
            var (section, material) = SectionAndMaterial(c, sections, materials, length, units, warnings);
            var id = memberId(c.Name);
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
            // Trecho rígido gravado pelo Reação (a barra do arquivo vai de nó a nó); a ponta fora do nó, de outro programa, vale antes.
            var own = IfcNames.FromJson<Vector3[]>(Text(OwnSets(c), IfcNames.MemberSet, IfcNames.Offsets)) is { Length: 2 } o
                && o.All(v => double.IsFinite(v.X) && double.IsFinite(v.Y) && double.IsFinite(v.Z)) ? o : null;
            // Ponto de inserção sem as dimensões da seção não se posiciona: fica o centroide com os deslocamentos, avisado.
            SectionPlacement? PlacementOf(int number)
            {
                if (IfcNames.FromJson<SectionPlacement>(Text(OwnSets(c), IfcNames.MemberSet, IfcNames.Placement)) is not { } placement)
                    return null;
                if (placement.Point == InsertionPoint.Centroid || section.Bounds is not null)
                    return placement;
                warnings.Add($"Barra {number}: ponto de inserção {(int)placement.Point} sem as dimensões da seção; ficou no centroide, com os deslocamentos.");
                return placement with { Point = InsertionPoint.Centroid };
            }


            members[c] = model.AddMember(new Member(id, start, end, section, material, behavior)
            {
                RollAngle = roll,
                OffsetAtStart = own is { Length: 2 } && offsetAtStart.IsZero && offsetAtEnd.IsZero ? own[0] : offsetAtStart,
                OffsetAtEnd = own is { Length: 2 } && offsetAtStart.IsZero && offsetAtEnd.IsZero ? own[1] : offsetAtEnd,
                Foundation = IfcNames.FromJson<ElasticFoundation>(Text(OwnSets(c), IfcNames.MemberSet, IfcNames.Foundation)) is { IsActive: true } bed ? bed : null,
                AxialLimit = limit,
                ConnectionAtStart = Connection(start),
                ConnectionAtEnd = Connection(end),
                Design = IfcNames.FromJson<MemberDesign>(Text(OwnSets(c), IfcNames.MemberSet, IfcNames.Design)),
                WebOpenings = IfcNames.FromJson<List<MemberWebOpening>>(Text(OwnSets(c), IfcNames.MemberSet, IfcNames.WebOpenings)) is { } holes
                    && holes.All(o => o is not null && o.Problem(double.PositiveInfinity, null) is null) ? holes : [],
                Modifiers = IfcNames.FromJson<StiffnessModifiers>(Text(OwnSets(c), IfcNames.MemberSet, IfcNames.Modifiers)) is { } k
                    && k.Values.All(v => v > 0 && double.IsFinite(v)) ? k : null,
                Criterion = IfcNames.FromJson<CriterionLink>(Text(OwnSets(c), IfcNames.MemberSet, IfcNames.Criterion)) is { Name.Length: > 0 } link ? link : null,
                Placement = PlacementOf(id),
            });
        }

        static IEnumerable<(string?, IEnumerable<IfcProperty>)> OwnSets(IfcStructuralCurveMember c) =>
            c.IsDefinedBy.SelectMany(r => r.RelatingPropertyDefinition).OfType<IfcPropertySet>().Select(x => ((string?)x.Name, (IEnumerable<IfcProperty>)x.HasProperties.Values));

        // Nós ligados à barra que caem no meio dela: a barra não passa por eles no cálculo enquanto não for dividida.
        var onMembers = new HashSet<Node>();
        foreach (var (c, m) in members)
        {
            var a = new Vector3(m.Start.X, m.Start.Y, m.Start.Z);
            var axis = new Vector3(m.End.X, m.End.Y, m.End.Z) - a;
            var l2 = Vector3.Dot(axis, axis);
            foreach (var joint in c.ConnectedBy.Select(r => r.RelatedStructuralConnection).OfType<IfcStructuralPointConnection>().Where(nodes.ContainsKey).Select(x => nodes[x]))
            {
                var d = new Vector3(joint.X, joint.Y, joint.Z) - a;
                var t = l2 > 0 ? Vector3.Dot(d, axis) / l2 : 0;
                if (t > 1e-6 && t < 1 - 1e-6 && (d - axis * t).Length <= OnAxis)
                    onMembers.Add(joint);
            }
        }

        if (onMembers.Count > 0)
        {
            warnings.Add($"{onMembers.Count} nó(s) ligado(s) a barras caem no meio delas sem dividi-las: a barra não passa por eles no cálculo até ser dividida nesses nós.");
        }

        if (eccentric > 0)
        {
            warnings.Add($"{eccentric} ponta(s) de barra fora do nó a que estão ligadas: lidas como excentricidade (trecho rígido) até o nó.");
        }

        // Lajes e paredes: superfície plana com contorno, aberturas, espessura e material.
        var plateId = Ids();
        var plates = new Dictionary<IfcStructuralSurfaceMember, Plate>();
        foreach (var s in items.OfType<IfcStructuralSurfaceMember>())
        {
            var plate = Surface(s, plateId, materials, length, units, shared, warnings);
            if (plate is not null)
            {
                plates[s] = model.SetPlate(plate);
            }
        }

        // Casos: grupo do tipo LOAD_CASE (a IfcStructuralLoadCase ou um IfcStructuralLoadGroup, como o RFEM grava), e
        // grupo de cargas solto (LOAD_GROUP fora de caso e de combinação), que vira um caso com o nome dele.
        var groups = db.OfType<IfcStructuralLoadGroup>().ToList();
        static IEnumerable<IfcObjectDefinition> Members(IfcStructuralLoadGroup g) => g.IsGroupedBy.SelectMany(r => r.RelatedObjects);
        var nested = groups.SelectMany(g => Members(g).OfType<IfcStructuralLoadGroup>()).ToHashSet();
        var cases = new Dictionary<IfcStructuralLoadGroup, LoadCase>(ReferenceEqualityComparer.Instance);
        var panelShares = new Dictionary<string, List<(string List, int Index)>>(StringComparer.Ordinal);
        foreach (var lc in groups.Where(g => g.PredefinedType == IfcLoadGroupTypeEnum.LOAD_CASE
            || (g.PredefinedType != IfcLoadGroupTypeEnum.LOAD_COMBINATION && !nested.Contains(g) && Members(g).OfType<IfcStructuralAction>().Any())))
        {
            cases[lc] = ImportCase(model, lc, nodes, members, plates, length, force, units, shared, warnings, panelShares);
        }

        // Descrição e o que o Reação grava do caso além das cargas (vento gerado, imperfeição, classes de γ e ψ, cor).
        foreach (var (lc, c) in cases)
        {
            if (!string.IsNullOrEmpty(lc.Description))
                c.Description = lc.Description;
            var own = lc.IsDefinedBy.SelectMany(r => r.RelatingPropertyDefinition).OfType<IfcPropertySet>()
                .Select(x => ((string?)x.Name, (IEnumerable<IfcProperty>)x.HasProperties.Values));
            if (IfcNames.FromJson<IfcNames.CaseData>(Text(own, IfcNames.CaseSet, IfcNames.Case)) is not { } data)
                continue;
            c.Occurrence = data.Occurrence;
            c.GammaClass = data.GammaClass;
            c.PsiClass = data.PsiClass;
            c.Color = data.Color;
            c.WindOrigin = data.WindOrigin;
            if (data.ImperfectionSource is { } source && data.ImperfectionDirection is { } direction && data.ImperfectionAngle is { } angle)
            {
                if (cases.Values.FirstOrDefault(x => x.Name == source && !ReferenceEquals(x, c)) is { } origin)
                    c.Imperfection = new ImperfectionLink(origin, direction, angle);
                else
                    warnings.Add($"Caso \"{c.Name}\": imperfeição do caso \"{source}\", que não está no arquivo; lido como caso comum.");
            }
        }

        var skipped = 0;
        foreach (var group in groups.Where(g => g.PredefinedType == IfcLoadGroupTypeEnum.LOAD_COMBINATION))
        {
            // Termos: o caso ligado com fator (IfcRelAssignsToGroupByFactor) ou sem (fator 1), ou um grupo com coeficiente
            // que contém o caso (como o RFEM grava).
            var terms = new List<(LoadCase Case, double Factor)>();
            var unread = false;
            foreach (var r in group.IsGroupedBy.OrderBy(r => r.StepId))
            {
                var factor = r is IfcRelAssignsToGroupByFactor f ? f.Factor : 1.0;
                foreach (var o in r.RelatedObjects)
                {
                    if (o is IfcStructuralLoadGroup g && cases.TryGetValue(g, out var lc))
                        terms.Add((lc, factor));
                    else if (o is IfcStructuralLoadGroup holder && Members(holder).OfType<IfcStructuralLoadGroup>().ToList() is { Count: > 0 } inner
                        && inner.All(cases.ContainsKey))
                        terms.AddRange(inner.Select(x => (cases[x], factor * (double.IsNaN(holder.Coefficient) ? 1 : holder.Coefficient))));
                    else
                        unread = true;
                }
            }

            if (terms.Count == 0 || unread)
            {
                skipped++;
                continue;
            }

            model.AddCombination(new LoadCombination(group.Name ?? "combinação", terms)
            {
                Kind = Enum.TryParse<CombinationKind>(group.Purpose, out var kind) ? kind : CombinationKind.User,
                Description = string.IsNullOrEmpty(group.Description) ? null : group.Description,
            });
        }

        if (skipped > 0)
        {
            warnings.Add($"{skipped} combinação(ões) com termo que não é caso de carga: não lida(s).");
        }

        // Dados do projeto gravados pelo Reação (análise, vento, critérios, níveis, eixos, dados da obra).
        var settings = analysis.IsDefinedBy.SelectMany(r => r.RelatingPropertyDefinition).OfType<IfcPropertySet>()
            .Select(x => ((string?)x.Name, (IEnumerable<IfcProperty>)x.HasProperties.Values));
        if (Text(settings, IfcNames.ModelSet, IfcNames.Settings) is { } json)
            IfcModelSettings.Apply(json, model, warnings);
        var pieces = new List<string>();
        for (var i = 1; Text(settings, IfcNames.ModelSet, $"{IfcNames.Elements}.{i}") is { } piece; i++)
            pieces.Add(piece);
        if (pieces.Count > 0)
            model = IfcModelSettings.Merge(string.Concat(pieces), model, warnings, panelShares);

        return new IfcImportResult(model, warnings, onMembers.Count);
    }

    /// <summary>Numeração pelos nomes do arquivo quando são inteiros livres; os demais recebem o próximo livre.</summary>
    private static Func<string?, int> Ids()
    {
        var used = new HashSet<int>();
        var next = 1;
        return name =>
        {
            if (int.TryParse(name, NumberStyles.Integer, CultureInfo.InvariantCulture, out var id) && id > 0 && used.Add(id))
                return id;
            while (!used.Add(next))
                next++;
            return next;
        };
    }

    private static LoadCase ImportCase(
        StructuralModel model,
        IfcStructuralLoadGroup lc,
        Dictionary<IfcStructuralPointConnection, Node> nodes,
        Dictionary<IfcStructuralCurveMember, Member> members,
        Dictionary<IfcStructuralSurfaceMember, Plate> plates,
        double length,
        double force,
        IfcUnits units,
        IfcObjectPlacement? shared,
        List<string> warnings,
        Dictionary<string, List<(string List, int Index)>> panelShares)
    {
        var weight = (lc as IfcStructuralLoadCase)?.SelfWeightCoefficients;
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

        // As ações do caso e as dos grupos de carga dentro dele (como o ETABS grava).
        static IEnumerable<IfcStructuralAction> Actions(IfcStructuralLoadGroup g) => g.IsGroupedBy.SelectMany(r => r.RelatedObjects)
            .SelectMany(o => o switch
            {
                IfcStructuralAction a => [a],
                IfcStructuralLoadGroup { PredefinedType: IfcLoadGroupTypeEnum.LOAD_GROUP } inner => Actions(inner),
                _ => [],
            });
        // Ação no sistema global quer dizer no do modelo analítico (SharedPlacement): o RFEM grava com Z para baixo.
        var axes = Placement(shared);
        var o = axes([0, 0, 0]);
        double[] Turn(double x, double y, double z) => axes([Moment(x), Moment(y), Moment(z)]).Zip(o, (a, b) => a - b).ToArray();
        foreach (var action in Actions(lc).Distinct())
        {
            if (action.Name == IfcNames.PanelTag)
            {
                // Lembra onde a parte do pano caiu, para trocá-la de volta pelo pano (IfcModelSettings.Merge).
                var (d, u, p) = (c.DistributedLoads.Count, c.UniformLoads.Count, c.PlatePressures.Count);
                ReadAction(action);
                var shares = panelShares.TryGetValue(c.Name, out var list) ? list : panelShares[c.Name] = [];
                shares.AddRange(Enumerable.Range(d, c.DistributedLoads.Count - d).Select(i => ("distributedLoads", i)));
                shares.AddRange(Enumerable.Range(u, c.UniformLoads.Count - u).Select(i => ("uniformLoads", i)));
                shares.AddRange(Enumerable.Range(p, c.PlatePressures.Count - p).Select(i => ("platePressures", i)));
                continue;
            }

            ReadAction(action);
        }

        void ReadAction(IfcStructuralAction action)
        {
            var target = action.AssignedToStructuralItem?.RelatingElement;
            var global = action.GlobalOrLocal != IfcGlobalOrLocalEnum.LOCAL_COORDS;
            if (target is IfcStructuralPointConnection point && nodes.TryGetValue(point, out var node) && action.AppliedLoad is IfcStructuralLoadSingleForce f)
            {
                var (fv, mv) = (Turn(f.ForceX, f.ForceY, f.ForceZ), Turn(f.MomentX, f.MomentY, f.MomentZ));
                c.Add(new NodalLoad(node, fv[0] * force, fv[1] * force, fv[2] * force, mv[0] * force * length, mv[1] * force * length, mv[2] * force * length));
            }
            else if (target is IfcStructuralCurveMember curve && members.TryGetValue(curve, out var member) && action is IfcStructuralCurveAction ca)
            {
                CurveLoad(c, member, ca, global ? Turn : null, length, force, units, warnings);
            }
            else if (target is IfcStructuralCurveMember bar && members.TryGetValue(bar, out var onBar) && action is IfcStructuralPointAction
                && action.AppliedLoad is IfcStructuralLoadSingleForce sf)
            {
                // Força num ponto da barra (como o ETABS grava): a posição sai do vértice da ação, projetado no eixo.
                var at = action.Representation?.Representations.SelectMany(r => r.Items).OfType<IfcVertexPoint>().FirstOrDefault() is { } v && Point(v) is { } local
                    ? Placement(action.ObjectPlacement, shared)(local).Select(x => x * length).ToArray()
                    : null;
                var (s0, s1) = (onBar.Start, onBar.End);
                var axis = new[] { s1.X - s0.X, s1.Y - s0.Y, s1.Z - s0.Z };
                var x = at is null ? double.NaN : ((at[0] - s0.X) * axis[0] + (at[1] - s0.Y) * axis[1] + (at[2] - s0.Z) * axis[2]) / onBar.Length;
                if (double.IsNaN(x) || x < -1e-6 * onBar.Length || x > onBar.Length * (1 + 1e-6))
                {
                    warnings.Add($"Caso \"{c.Name}\", barra {onBar.Id}: força pontual sem posição na barra; não lida.");
                }
                else
                {
                    x = Math.Clamp(x, 0, onBar.Length);
                    foreach (var (d, value) in Components(global ? Turn : null, sf.ForceX, sf.ForceY, sf.ForceZ))
                        c.Add(new MemberPointLoad(onBar, d, value * force, x));
                    foreach (var (d, value) in Components(global ? Turn : null, sf.MomentX, sf.MomentY, sf.MomentZ))
                        c.Add(new MemberPointMoment(onBar, d, value * force * length, x));
                }
            }
            else if (target is IfcStructuralSurfaceMember surface && plates.TryGetValue(surface, out var plate) && action is IfcStructuralPlanarAction
                && (action.AppliedLoad as IfcStructuralLoadPlanarForce
                    ?? ((action.AppliedLoad as IfcStructuralLoadConfiguration)?.Values is [IfcStructuralLoadPlanarForce one] ? one : null)) is { } pf)
            {
                // Uma componente por carga: o z local fora do global; no global, a componente que vier.
                var area = units.PlanarForce;
                var g = Turn(pf.PlanarForceX, pf.PlanarForceY, pf.PlanarForceZ).Select(v => Math.Abs(v) < 1e-9 * (Math.Abs(Moment(pf.PlanarForceX)) + Math.Abs(Moment(pf.PlanarForceY)) + Math.Abs(Moment(pf.PlanarForceZ))) ? 0 : v).ToArray();
                var (value, direction) = !global ? (pf.PlanarForceZ, ShellLoadDirection.LocalZ)
                    : Math.Abs(g[0]) > 0 ? (g[0], ShellLoadDirection.GlobalX)
                    : Math.Abs(g[1]) > 0 ? (g[1], ShellLoadDirection.GlobalY)
                    : (g[2], ShellLoadDirection.GlobalZ);
                if (global && g.Count(v => Math.Abs(v) > 0) > 1)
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

        // Carga fora de qualquer escala de projeto: quase sempre a unidade declarada no arquivo. Fica como está, com o
        // fator que a traria à escala usual, para o usuário conferir (o programa não corrige sozinho).
        var linearLoads = c.UniformLoads.Select(l => Math.Abs(l.Value))
            .Concat(c.DistributedLoads.SelectMany(l => new[] { Math.Abs(l.StartValue), Math.Abs(l.EndValue) })).Where(v => v > 1e4).ToList();
        if (linearLoads.Count > 0)
            warnings.Add($"Caso \"{c.Name}\": {linearLoads.Count} carga(s) de barra de até {linearLoads.Max():0.#} kN/m, fora da escala de projeto; {ScaleHint(linearLoads.Max(), 10, "força por comprimento")}");
        var areaLoads = c.PlatePressures.Select(l => Math.Abs(l.Value)).Where(v => v > 1e3).ToList();
        if (areaLoads.Count > 0)
            warnings.Add($"Caso \"{c.Name}\": {areaLoads.Count} carga(s) de placa de até {areaLoads.Max():0.#} kN/m², fora da escala de projeto; {ScaleHint(areaLoads.Max(), 10, "força por área")}");

        return c;
    }

    /// <summary>
    /// Texto do aviso de escala: o fator, potência de 1000, que leva <paramref name="value"/> para perto de
    /// <paramref name="usual"/>, e a unidade a conferir. Só sugere: nada é multiplicado.
    /// </summary>
    internal static string ScaleHint(double value, double usual, string unit)
    {
        var k = (int)Math.Round(Math.Log10(value / usual) / 3);
        var factor = Math.Pow(1000, -k);
        return $"multiplicada por {factor.ToString("0.#########", CultureInfo.GetCultureInfo("pt-BR"))} ficaria na escala usual: confira a unidade de {unit} declarada no arquivo. Lida como está.";
    }

    private static void CurveLoad(LoadCase c, Member member, IfcStructuralCurveAction action, Func<double, double, double, double[]>? turn, double length, double force, IfcUnits units, List<string> warnings)
    {
        var projected = action.ProjectedOrTrue == IfcProjectedOrTrueLengthEnum.PROJECTED_LENGTH;
        var linear = units.LinearForce;
        switch (action.AppliedLoad)
        {
            // A IfcStructuralLinearAction é constante por definição (o SAP2000 grava o tipo como derivado, "*").
            case IfcStructuralLoadLinearForce q when action.PredefinedType == IfcStructuralCurveActivityTypeEnum.CONST || action is IfcStructuralLinearAction:
                foreach (var (d, v) in Components(turn, q.LinearForceX, q.LinearForceY, q.LinearForceZ))
                {
                    c.Add(new MemberUniformLoad(member, d, v * linear, projected && turn is not null));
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
                // O arredondamento do arquivo pode pôr a ponta do trecho um fio fora da barra.
                (x0, x1) = (Math.Clamp(x0, 0, member.Length), Math.Clamp(x1, 0, member.Length));
                if (x1 - x0 <= 1e-9 * member.Length)
                {
                    warnings.Add($"Caso \"{c.Name}\", barra {member.Id}: trecho carregado de comprimento nulo, ignorado.");
                    break;
                }

                var start = Components(turn, a.LinearForceX, a.LinearForceY, a.LinearForceZ).ToDictionary(p => p.Direction, p => p.Value);
                var end = Components(turn, b.LinearForceX, b.LinearForceY, b.LinearForceZ).ToDictionary(p => p.Direction, p => p.Value);
                foreach (var d in start.Keys.Union(end.Keys))
                {
                    c.Add(new MemberDistributedLoad(member, d, start.GetValueOrDefault(d) * linear, end.GetValueOrDefault(d) * linear, x0, x1, projected && turn is not null));
                }

                break;
            case IfcStructuralLoadConfiguration { Values.Count: 1 } cfg
                when action.PredefinedType == IfcStructuralCurveActivityTypeEnum.DISCRETE && cfg.Values[0] is IfcStructuralLoadSingleForce p && cfg.Locations.Count == 1:
                var x = cfg.Locations[0][0] * length;
                foreach (var (d, v) in Components(turn, p.ForceX, p.ForceY, p.ForceZ))
                {
                    c.Add(new MemberPointLoad(member, d, v * force, x));
                }

                foreach (var (d, v) in Components(turn, Moment(p.MomentX), Moment(p.MomentY), Moment(p.MomentZ)))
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

    /// <summary>Distância ao eixo (m) até a qual um nó ligado conta como sobre a barra.</summary>
    public const double OnAxis = 1e-4;

    /// <summary>A GeometryGym devolve NaN para atributo opcional ausente.</summary>
    private static double Moment(double v) => double.IsNaN(v) ? 0 : v;

    /// <summary>Componentes não nulas; com <paramref name="turn"/> (ação global), no sistema do projeto.</summary>
    private static IEnumerable<(LoadDirection Direction, double Value)> Components(Func<double, double, double, double[]>? turn, double x, double y, double z)
    {
        var values = turn is null ? new[] { Moment(x), Moment(y), Moment(z) } : turn(x, y, z);
        var scale = 1e-9 * values.Sum(Math.Abs);
        values = values.Select(v => Math.Abs(v) <= scale ? 0 : v).ToArray();
        var directions = turn is not null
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
                // −π e π são o mesmo giro: o Reação grava π.
                // O eixo vem com os dígitos do arquivo: giro a menos de 1e-7 rad de um múltiplo de 90° é o próprio.
                var quarter = Math.Round(roll / (Math.PI / 2));
                return Math.Abs(roll - quarter * Math.PI / 2) < 1e-7 ? (quarter == -2 ? 2 : quarter) * Math.PI / 2 : roll;
            }
        }

        return 0;
    }

    private static (Section, Material) SectionAndMaterial(
        IfcStructuralCurveMember c,
        Dictionary<IfcProfileDef, Section> sections,
        Dictionary<IfcMaterial, Material> materials,
        double length,
        IfcUnits units,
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
            // O que o Pset_ProfileMechanical não traz sai da forma do perfil (retângulo, círculo, tubo, I), quando há.
            var shape = ProfileGeometry.Of(mp.Profile);
            var filled = new List<string>();
            foreach (var (name, value) in shape)
            {
                if (!p.ContainsKey(name))
                {
                    p[name] = value;
                    filled.Add(name);
                }
            }

            double L(string name, int power) => p.GetValueOrDefault(name) * Math.Pow(length, power);
            var label = mp.Profile.ProfileName ?? mp.Name ?? "perfil";
            if (filled.Count > 0)
            {
                warnings.Add($"Perfil \"{label}\": {string.Join(", ", filled.Select(ProfileGeometry.Label))} calculado(s) pela forma ({mp.Profile.GetType().Name[3..]}), sem cantos arredondados.");
            }

            if (!p.ContainsKey("CrossSectionArea"))
            {
                warnings.Add($"Perfil \"{label}\" ({mp.Profile.GetType().Name[3..]}) sem Pset_ProfileMechanical e de forma que o Reação não calcula: área e inércias nulas, a preencher antes de calcular.");
            }
            else if (!p.ContainsKey("TorsionalConstantX"))
            {
                warnings.Add($"Perfil \"{label}\" sem constante de torção (TorsionalConstantX): J nula, a preencher antes de calcular pórtico.");
            }

            sections[mp.Profile] = section = new Section(
                mp.Profile.ProfileName ?? mp.Name ?? "perfil",
                L("CrossSectionArea", 2),
                L("MomentOfInertiaY", 4),
                L("MomentOfInertiaZ", 4),
                L("TorsionalConstantX", 4),
                L("ShearAreaY", 2),
                L("ShearAreaZ", 2),
                L("WarpingConstant", 6))
            {
                Profile = IfcNames.FromJson<CatalogReference>(Text(Sets(mp.Profile), IfcNames.ProfileSet, IfcNames.Catalog)),
                AxisOnLocalY = Enum.TryParse<SectionAxis>(Text(Sets(mp.Profile), IfcNames.ProfileSet, IfcNames.Axis), out var axis) ? axis : null,
                Bounds = IfcNames.FromJson<SectionBounds>(Text(Sets(mp.Profile), IfcNames.ProfileSet, IfcNames.Bounds)) is { } b
                    && b.YMin < b.YMax && b.ZMin < b.ZMax ? b : null,
            };
        }

        return (section, MaterialOf(mp.Material, materials, units, warnings));
    }

    private static Plate? Surface(
        IfcStructuralSurfaceMember s,
        Func<string?, int> id,
        Dictionary<IfcMaterial, Material> materials,
        double length,
        IfcUnits units,
        IfcObjectPlacement? shared,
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
        var place = Placement(s.ObjectPlacement, shared);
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
                IfcEdgeLoop e => Chain(e),
                _ => null,
            };
            return points is null || points.Any(c => c is null) ? null
                : points.Select(c => place([c!.CoordinateX, c.CoordinateY, double.IsNaN(c.CoordinateZ) ? 0 : c.CoordinateZ])).Select(v => new Vector3(v[0] * length, v[1] * length, v[2] * length)).ToList();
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
            var (o, d) = (place([0, 0, 0]), place([r.DirectionRatioX, r.DirectionRatioY, double.IsNaN(r.DirectionRatioZ) ? 0 : r.DirectionRatioZ]));
            var x = new Vector3(d[0] - o[0], d[1] - o[1], d[2] - o[2]);
            var first = outline[1] - outline[0];
            if (x.Length > 0 && first.Length > 0 && Vector3.Dot(x.Normalized(), first.Normalized()) < 1 - 1e-9)
                axisX = x.Normalized();
        }

        var plate = new Plate(id(s.Name), outline, thickness, MaterialOf(material, materials, units, warnings), Math.Min(0.5, Math.Sqrt(PlaneGeometry.Area(outline)) / 4))
        {
            Name = string.IsNullOrEmpty(s.Description) ? null : s.Description,
            Openings = openings.Where(o => o is { Count: >= 3 }).Cast<IReadOnlyList<Vector3>>().ToList() is { Count: > 0 } holes ? holes : null,
            Kind = Plate.IsVertical(outline) ? PlateKind.Wall : PlateKind.Slab,
            LocalAxisX = axisX,
        };
        var own = s.IsDefinedBy.SelectMany(r => r.RelatingPropertyDefinition).OfType<IfcPropertySet>().Select(x => ((string?)x.Name, (IEnumerable<IfcProperty>)x.HasProperties.Values)).ToList();
        if (own.Any(x => IfcNames.Is(x.Item1, IfcNames.PlateSet)))
        {
            plate = plate with
            {
                System = IfcNames.FromJson<SlabSystem>(Text(own, IfcNames.PlateSet, IfcNames.SlabSystem)),
                Regions = IfcNames.FromJson<List<SlabRegion>>(Text(own, IfcNames.PlateSet, IfcNames.Regions)),
                Tendons = IfcNames.FromJson<List<SlabTendon>>(Text(own, IfcNames.PlateSet, IfcNames.Tendons)),
                StiffnessFactor = Factor(IfcNames.Stiffness),
                TwistFactor = Factor(IfcNames.Twist),
                FoundationModulus = Positive(IfcNames.FoundationModulus),
                SoilPressure = Positive(IfcNames.SoilPressure),
                Hinged = own.Where(x => IfcNames.Is(x.Item1, IfcNames.PlateSet)).SelectMany(x => x.Item2).OfType<IfcPropertySingleValue>()
                    .Any(p => p.Name == IfcNames.Hinged && p.NominalValue?.Value is true),
                Alignment = Enum.TryParse<PlateAlignment>(Text(own, IfcNames.PlateSet, IfcNames.Alignment), out var alignment) ? alignment : PlateAlignment.Middle,
            };
            if (own.Where(x => IfcNames.Is(x.Item1, IfcNames.PlateSet)).SelectMany(x => x.Item2).OfType<IfcPropertySingleValue>()
                .FirstOrDefault(p => p.Name == IfcNames.MeshSize)?.NominalValue?.Value is double mesh && mesh > 0 && double.IsFinite(mesh))
                plate = plate with { MeshSize = mesh }; // em m, como o Reação grava
            double? Positive(string name) => own.Where(x => IfcNames.Is(x.Item1, IfcNames.PlateSet)).SelectMany(x => x.Item2).OfType<IfcPropertySingleValue>()
                .FirstOrDefault(p => p.Name == name)?.NominalValue?.Value is double v && v > 0 && double.IsFinite(v) ? v : null;
            double Factor(string name) => own.Where(x => IfcNames.Is(x.Item1, IfcNames.PlateSet)).SelectMany(x => x.Item2).OfType<IfcPropertySingleValue>()
                .FirstOrDefault(p => p.Name == name)?.NominalValue?.Value is double f && f is > 0 and <= 1 ? f : 1;
        }

        return plate;
    }

    private static Material MaterialOf(IfcMaterial ifc, Dictionary<IfcMaterial, Material> materials, IfcUnits units, List<string> warnings)
    {
        if (!materials.TryGetValue(ifc, out var material))
        {
            var p = Properties(ifc.HasProperties.SelectMany(x => x.Properties.Values));
            var (stress, length, force) = (units.Stress, units.Length, units.Force);
            // Nomes do Pset_MaterialMechanical e os que outros programas usam (o RFEM grava "Young modulus", "Density").
            double? Get(params string[] names) => names.Select(n => p.TryGetValue(n, out var v) ? v : (double?)null).FirstOrDefault(v => v is not null);
            var e = (Get("YoungModulus", "ModulusOfElasticity", "ElasticModulus") ?? 0) * stress;
            var nu = Get("PoissonRatio");
            var g = Get("ShearModulus") is { } shear ? shear * stress : nu is > -1 and < 0.5 ? e / (2 * (1 + nu.Value)) : 0;
            // 15 algarismos: o fator 10⁻³ da conversão deixaria 7,85 como 7,8500000000000005.
            var rho = double.Parse(((Get("MassDensity", "Density") ?? 0) * units.Density).ToString("G15", CultureInfo.InvariantCulture), CultureInfo.InvariantCulture);
            // Sem peso específico no arquivo (só o do Reação o grava), o peso sai da massa específica: γ = ρ·g.
            var gamma = Get(IfcNames.UnitWeight) is { } w ? w * force / Math.Pow(length, 3) : rho * StandardGravity;
            if (rho > 0 && rho < 0.1 && Get(IfcNames.UnitWeight) is null)
            {
                warnings.Add($"Material \"{ifc.Name}\": massa específica de {rho * IfcExporter.Kilo:0.###} kg/m³, fora da escala de um material de estrutura; {ScaleHint(rho, 5, "massa (o peso próprio sai dela)")}");
            }

            materials[ifc] = material = new Material(ifc.Name ?? "material", e, gamma, g, Get("ThermalExpansionCoefficient") ?? 0, rho)
            {
                Kind = ifc.HasProperties.SelectMany(x => x.Properties.Values).OfType<IfcPropertySingleValue>()
                    .FirstOrDefault(x => x.Name == IfcNames.Kind)?.NominalValue?.Value is string k && Enum.TryParse<MaterialKind>(k, out var kind) ? kind : MaterialKind.Unspecified,
                Fy = p.TryGetValue(IfcNames.Fy, out var fy) ? fy * stress : null,
                Fu = p.TryGetValue(IfcNames.Fu, out var fu) ? fu * stress : null,
                Fck = p.TryGetValue(IfcNames.Fck, out var fck) ? fck * stress : null,
                Grade = ifc.HasProperties.SelectMany(x => x.Properties.Values).OfType<IfcPropertySingleValue>()
                    .FirstOrDefault(x => x.Name == IfcNames.Grade)?.NominalValue?.Value as string,
            };
        }

        return material;
    }

    /// <summary>Texto de uma propriedade do conjunto com o nome dado.</summary>
    private static string? Text(IEnumerable<(string? Set, IEnumerable<IfcProperty> Properties)> sets, string set, string name) =>
        sets.Where(x => IfcNames.Is(x.Set, set)).SelectMany(x => x.Properties).OfType<IfcPropertySingleValue>()
            .FirstOrDefault(p => p.Name == name)?.NominalValue?.Value as string;

    private static IEnumerable<(string?, IEnumerable<IfcProperty>)> Sets(IfcProfileDef p) => p.HasProperties.Select(x => ((string?)x.Name, (IEnumerable<IfcProperty>)x.Properties.Values));

    /// <summary>
    /// Vértices do laço de arestas na ordem em que as arestas se encadeiam, pelas pontas que coincidem (o RFEM grava
    /// arestas com o sentido trocado, e o sentido da aresta orientada não basta).
    /// </summary>
    private static List<IfcCartesianPoint?>? Chain(IfcEdgeLoop loop)
    {
        static IfcCartesianPoint? P(IfcVertex v) => v is IfcVertexPoint { VertexGeometry: IfcCartesianPoint c } ? c : null;
        static bool Same(IfcCartesianPoint a, IfcCartesianPoint b) =>
            Math.Abs(a.CoordinateX - b.CoordinateX) + Math.Abs(a.CoordinateY - b.CoordinateY) + Math.Abs((double.IsNaN(a.CoordinateZ) ? 0 : a.CoordinateZ) - (double.IsNaN(b.CoordinateZ) ? 0 : b.CoordinateZ)) < 1e-9;
        var edges = loop.EdgeList.Select(o => (A: P(o.EdgeElement.EdgeStart), B: P(o.EdgeElement.EdgeEnd))).ToList();
        if (edges.Count < 3 || edges.Any(e => e.A is null || e.B is null))
            return null;
        var (first, second) = (edges[0], edges[1]);
        var start = Same(first.A!, second.A!) || Same(first.A!, second.B!) ? first.B! : first.A!;
        var points = new List<IfcCartesianPoint?> { start };
        var last = Same(start, first.A!) ? first.B! : first.A!;
        foreach (var (a, b) in edges.Skip(1))
        {
            points.Add(last);
            last = Same(a!, last) ? b! : a!;
        }

        return points;
    }

    /// <summary>Aceleração da gravidade padrão (m/s²), para o peso específico pela massa específica.</summary>
    private const double StandardGravity = 9.80665;

    /// <summary>Valores numéricos pelo nome, sem diferenciar maiúsculas nem espaços ("Young modulus" = "YoungModulus").</summary>
    private static Dictionary<string, double> Properties(IEnumerable<IfcProperty> properties)
    {
        var values = new Dictionary<string, double>(ByName);
        foreach (var p in properties.OfType<IfcPropertySingleValue>())
        {
            if (p.NominalValue?.Value is IConvertible v and not string and not bool)
            {
                values[p.Name] = v.ToDouble(CultureInfo.InvariantCulture);
            }
        }

        return values;
    }

    private static readonly IEqualityComparer<string> ByName = new NameComparer();

    private sealed class NameComparer : IEqualityComparer<string>
    {
        private static string Key(string s) => string.Concat(s.Where(char.IsLetterOrDigit)).ToUpperInvariant();
        public bool Equals(string? x, string? y) => x is not null && y is not null && Key(x) == Key(y);
        public int GetHashCode(string s) => Key(s).GetHashCode(StringComparison.Ordinal);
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
    /// Leva o ponto do sistema local do elemento (<c>ObjectPlacement</c>, em cadeia até o global) ao sistema do projeto,
    /// nas unidades do arquivo. Sem posicionamento, o ponto já é global.
    /// </summary>
    /// <summary>
    /// O posicionamento do elemento; se ele não leva o ponto a lugar nenhum (a GeometryGym cria um vazio quando o
    /// arquivo não traz), o do modelo analítico (<c>SharedPlacement</c>), como o RFEM grava as lajes.
    /// </summary>
    internal static Func<double[], double[]> Placement(IfcObjectPlacement? own, IfcObjectPlacement? shared)
    {
        var place = Placement(own);
        double[][] probe = [[0, 0, 0], [1, 0, 0], [0, 1, 0], [0, 0, 1]];
        return shared is not null && probe.All(p => place(p).SequenceEqual(p)) ? Placement(shared) : place;
    }

    internal static Func<double[], double[]> Placement(IfcObjectPlacement? placement)
    {
        if (placement is not IfcLocalPlacement local)
            return p => p;
        var parent = Placement(local.PlacementRelTo);
        if (local.RelativePlacement is not IfcAxis2Placement3D a)
            return parent;
        static double[] Unit(IfcDirection? d, double[] fallback)
        {
            if (d is null)
                return fallback;
            var v = new[] { d.DirectionRatioX, d.DirectionRatioY, double.IsNaN(d.DirectionRatioZ) ? 0 : d.DirectionRatioZ };
            var n = Math.Sqrt(v.Sum(x => x * x));
            return n > 0 ? v.Select(x => x / n).ToArray() : fallback;
        }

        var o = a.Location is { } l ? new[] { l.CoordinateX, l.CoordinateY, double.IsNaN(l.CoordinateZ) ? 0 : l.CoordinateZ } : new double[3];
        var z = Unit(a.Axis, [0, 0, 1]);
        var x = Unit(a.RefDirection, Math.Abs(z[0]) < 0.9 ? [1, 0, 0] : [0, 1, 0]);
        var dot = x[0] * z[0] + x[1] * z[1] + x[2] * z[2];
        x = [x[0] - dot * z[0], x[1] - dot * z[1], x[2] - dot * z[2]];
        var nx = Math.Sqrt(x.Sum(v => v * v));
        x = x.Select(v => v / nx).ToArray();
        var y = new[] { z[1] * x[2] - z[2] * x[1], z[2] * x[0] - z[0] * x[2], z[0] * x[1] - z[1] * x[0] };
        if (o.All(v => v == 0) && x[0] == 1 && y[1] == 1 && z[2] == 1)
            return parent;
        return p => parent([o[0] + x[0] * p[0] + y[0] * p[1] + z[0] * p[2], o[1] + x[1] * p[0] + y[1] * p[1] + z[1] * p[2], o[2] + x[2] * p[0] + y[2] * p[1] + z[2] * p[2]]);
    }

    /// <summary>
    /// Fatores do arquivo para m, kN e kg, pelas unidades de comprimento, força e massa do projeto: SI com prefixo ou
    /// convertidas (polegada, libra-força...). As unidades derivadas (pressão, inércia...) saem dessas três.
    /// </summary>
    internal static IfcUnits Units(DatabaseIfc db, List<string> warnings)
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
        var (length, force) = (Scale(IfcUnitEnum.LENGTHUNIT, "comprimento"), Scale(IfcUnitEnum.FORCEUNIT, "força") / IfcExporter.Kilo);

        // Unidade derivada declarada (o Bonsai grava kN e m, mas o módulo em N/mm²): o fator SI dela, levado a kN e m;
        // sem ela, a derivada das unidades de base.
        var derived = db.Project?.UnitsInContext?.Units.OfType<IfcDerivedUnit>().ToList() ?? [];
        double Si(IfcDerivedUnitEnum type, double fromBase, double toCore)
        {
            var unit = derived.FirstOrDefault(u => u.UnitType == type);
            var factor = unit is null ? double.NaN : Factor(unit);
            return double.IsNaN(factor) ? fromBase : factor * toCore;
        }

        var pressure = units.FirstOrDefault(u => u.UnitType == IfcUnitEnum.PRESSUREUNIT) is { } pu && !double.IsNaN(Factor(pu)) ? Factor(pu) / IfcExporter.Kilo : force / (length * length);
        return new IfcUnits(length, force, mass,
            Si(IfcDerivedUnitEnum.MODULUSOFELASTICITYUNIT, pressure, 1 / IfcExporter.Kilo),
            Si(IfcDerivedUnitEnum.MASSDENSITYUNIT, mass / IfcExporter.Kilo / Math.Pow(length, 3), 1e-6), // a unidade SI de massa é o grama
            Si(IfcDerivedUnitEnum.LINEARFORCEUNIT, force / length, 1 / IfcExporter.Kilo),
            Si(IfcDerivedUnitEnum.PLANARFORCEUNIT, force / (length * length), 1 / IfcExporter.Kilo));
    }

    /// <summary>Quantas unidades SI sem prefixo cabem na unidade, ou NaN se não der para saber.</summary>
    private static double Factor(IfcUnit? unit) => unit switch
    {
        IfcSIUnit si => si.Prefix switch
        {
            IfcSIPrefix.GIGA => 1e9,
            IfcSIPrefix.MEGA => 1e6,
            IfcSIPrefix.KILO => 1e3,
            IfcSIPrefix.DECI => 1e-1,
            IfcSIPrefix.CENTI => 1e-2,
            IfcSIPrefix.MILLI => 1e-3,
            IfcSIPrefix.MICRO => 1e-6,
            IfcSIPrefix.NANO => 1e-9,
            _ => 1,
        },
        IfcConversionBasedUnit { ConversionFactor: { ValueComponent.Value: IConvertible v } f } =>
            v.ToDouble(CultureInfo.InvariantCulture) * Factor(f.UnitComponent),
        IfcDerivedUnit d when d.Elements.Count > 0 => d.Elements.Aggregate(1.0, (acc, e) => acc * Math.Pow(Factor(e.Unit), e.Exponent)),
        _ => double.NaN,
    };
}
