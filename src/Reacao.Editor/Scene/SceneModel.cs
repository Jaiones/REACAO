using Reacao.Core.Model;
using Reacao.Editor.Document;

namespace Reacao.Editor.Scene;

/// <summary>Tipo de apoio, para o símbolo na tela.</summary>
public enum SupportKind
{
    /// <summary>Todas as translações e rotações impedidas.</summary>
    Fixed,

    /// <summary>Translações impedidas e rotações livres.</summary>
    Pinned,

    /// <summary>Parte das translações impedida.</summary>
    Roller,

    /// <summary>Só molas, ou só rotações impedidas.</summary>
    Spring,
}

public sealed record SceneNode(int Id, Vec3 Position);

/// <summary>Barra da cena: eixo (com excentricidades) e eixos locais y e z, iguais aos do núcleo.</summary>
public sealed record SceneMember(int Id, int StartNode, int EndNode, Vec3 Start, Vec3 End, Vec3 LocalY, Vec3 LocalZ,
    string SectionName, ProfileOutline? Outline,
    Editing.JointKind JointAtStart = Editing.JointKind.Rigid, Editing.JointKind JointAtEnd = Editing.JointKind.Rigid,
    bool TensionOnly = false, bool Concrete = false)
{
    /// <summary>
    /// Pontas do sólido desenhado, quando diferem do eixo: a disposição da seção (inserção e deslocamentos) desloca o
    /// sólido, e a viga horizontal vai até a face do pilar que está na altura dela. Linha, seleção, cargas e diagramas ficam no eixo.
    /// </summary>
    public Vec3? SolidStart { get; init; }

    /// <inheritdoc cref="SolidStart"/>
    public Vec3? SolidEnd { get; init; }

    /// <summary>Nome na planta (P1, V101) do pilar ou da viga de pórtico; nulo nas outras barras (treliça, inclinada).</summary>
    public string? Label { get; init; }

    /// <summary>
    /// Carga por metro lançada na própria viga (kN/m, positiva para baixo), somada nos casos permanentes e nos variáveis,
    /// como a carga de parede do Eberick: sem o peso próprio e sem a reação da laje. Carga parcial entra pela média no vão.
    /// </summary>
    public (double Permanent, double Variable) LineLoad { get; init; }
}

/// <summary>O que acontece com o pilar num pavimento (forma: "morre" e "nasce").</summary>
public enum ColumnState
{
    Continues,

    /// <summary>Chega de baixo e não segue.</summary>
    Ends,

    /// <summary>Sai para cima sem pilar nem apoio embaixo.</summary>
    Starts,
}

public sealed record SceneSupport(int NodeId, Vec3 Position, SupportKind Kind);

/// <summary>Carga nodal do caso mostrado: força resultante em kN (eixos globais).</summary>
public sealed record SceneNodalLoad(int NodeId, Vec3 At, Vec3 Force, object? Source = null)
{
    /// <summary>Momento nodal: <see cref="Force"/> é o vetor do momento (regra da mão direita), desenhado com seta dupla.</summary>
    public bool IsMoment { get; init; }
}

/// <summary>
/// Carga distribuída numa barra do caso mostrado, entre os pontos <see cref="A"/> e <see cref="B"/> do eixo, com
/// direção unitária e valores (kN/m) nas duas pontas, no sentido da direção. A carga em linha da laje entra aqui com a
/// barra 0.
/// </summary>
public sealed record SceneMemberLoad(int MemberId, Vec3 A, Vec3 B, Vec3 Direction, double StartValue, double EndValue, object? Source = null);

/// <summary>Força concentrada numa barra do caso mostrado: ponto de aplicação e força (kN, eixos globais).</summary>
/// <summary>
/// Ação imposta sem seta (temperatura, alongamento, recalque): um valor com símbolo e unidade fixos (°C, °C/m, mm, rad),
/// escrito no meio da barra ou no nó; <paramref name="Row"/> empilha os valores no mesmo ponto.
/// </summary>
public sealed record SceneImposed(Vec3 At, string Symbol, double Value, string Unit, int Row, int? MemberId, int? NodeId);

public sealed record ScenePointLoad(int MemberId, Vec3 At, Vec3 Force, object? Source = null);

/// <summary>
/// Carga que os panos do caso mostrado mandam para uma barra: valores (kN/m, no sentido de <see cref="Direction"/>)
/// em pontos igualmente espaçados do início ao fim da barra, somados entre os panos.
/// </summary>
public sealed record ScenePanelBeamLoad(int MemberId, Vec3 A, Vec3 B, Vec3 Direction, IReadOnlyList<double> Values);

/// <summary>
/// Pano de carga (formato 7): contorno, a carga dele no caso mostrado (kN/m², 0 sem carga), a direção do vão (nula =
/// duas direções) e as cargas do caso como vetor força por área (kN/m², eixos globais, com o sinal).
/// </summary>
public sealed record ScenePanel(int Id, IReadOnlyList<Vec3> Corners, double Load, Vec3? Span = null, IReadOnlyList<Vec3>? Forces = null);

/// <summary>Laje (placa do formato 7) como um objeto só: contorno, espessura (m) e a carga dela no caso mostrado (kN/m²).</summary>
public sealed record ScenePlate(int Id, IReadOnlyList<Vec3> Corners, double Thickness, double Load)
{
    /// <summary>Aberturas da laje, pelos cantos.</summary>
    public IReadOnlyList<IReadOnlyList<Vec3>> Openings { get; init; } = [];

    /// <summary>Nome da laje, ou "L" e o número.</summary>
    public string Name { get; init; } = "L" + Id.ToString(System.Globalization.CultureInfo.InvariantCulture);

    public SlabType Type { get; init; }

    /// <summary>Desenho pelo tipo (nervuras, cabos, sentido); nulo na parede.</summary>
    public SlabDrawing? Drawing { get; init; }
}

/// <summary>Casca (3 ou 4 nós) como polígono plano.</summary>
public sealed record SceneShell(int Id, IReadOnlyList<Vec3> Corners);

/// <summary>Face externa de um sólido (a que não é dividida com outro sólido), pelos cantos.</summary>
public sealed record SceneSolidFace(int SolidId, IReadOnlyList<Vec3> Corners);

/// <summary>
/// Geometria do modelo pronta para desenhar, montada a partir do documento. Não depende de câmera nem de tela;
/// a mesma cena serve às vistas na tela e às figuras do memorial (ADR 0020, decisão 2).
/// </summary>
public sealed class SceneModel
{
    private SceneModel(IReadOnlyList<SceneNode> nodes, IReadOnlyList<SceneMember> members, IReadOnlyList<SceneSupport> supports,
        IReadOnlyList<SceneShell> shells, IReadOnlyList<SceneNodalLoad>? nodalLoads = null, IReadOnlyList<SceneMemberLoad>? memberLoads = null)
    {
        NodalLoads = nodalLoads ?? [];
        MemberLoads = memberLoads ?? [];
        Nodes = nodes;
        Members = members;
        Supports = supports;
        Shells = shells;
        _nodeById = nodes.ToDictionary(n => n.Id);
        _memberById = members.ToDictionary(m => m.Id);
        var b = Bounds3.Empty;
        foreach (var n in nodes)
            b = b.Include(n.Position);
        foreach (var m in members)
            b = b.Include(m.Start).Include(m.End);
        Bounds = b;
    }

    private readonly Dictionary<int, SceneNode> _nodeById;
    private readonly Dictionary<int, SceneMember> _memberById;

    public static SceneModel Empty { get; } = new([], [], [], []);

    /// <summary>Cor (ARGB) da camada de cada barra que está numa camada; as outras usam a cor do tema.</summary>
    public IReadOnlyDictionary<int, uint> MemberColors { get; private init; } = new Dictionary<int, uint>();

    /// <summary>Eixos estruturais do documento (só desenho).</summary>
    public IReadOnlyList<Reacao.Core.Model.GridAxis> GridAxes { get; private init; } = [];

    /// <summary>Lajes do documento, cada uma como um objeto (a malha só existe no cálculo).</summary>
    public IReadOnlyList<ScenePlate> Plates { get; private init; } = [];

    /// <summary>Pilares que morrem ou nascem, pelo nó (os que seguem ficam de fora).</summary>
    public IReadOnlyDictionary<int, ColumnState> ColumnStates { get; private init; } = new Dictionary<int, ColumnState>();

    /// <summary>Níveis de referência do documento (só desenho).</summary>
    public IReadOnlyList<Reacao.Core.Model.Level> Levels { get; private init; } = [];

    public SceneNode? Node(int id) => _nodeById.GetValueOrDefault(id);

    public SceneMember? Member(int id) => _memberById.GetValueOrDefault(id);

    public IReadOnlyList<SceneNode> Nodes { get; }

    public IReadOnlyList<SceneMember> Members { get; }

    public IReadOnlyList<SceneSupport> Supports { get; }

    public IReadOnlyList<SceneShell> Shells { get; }

    /// <summary>Faces externas dos sólidos (as internas, divididas entre dois sólidos, não se desenham).</summary>
    public IReadOnlyList<SceneSolidFace> SolidFaces { get; private init; } = [];

    /// <summary>Faces das fundações gravadas (formato 24): caixa da sapata ou do bloco, abaixo do nó do pilar, e as estacas.</summary>
    public IReadOnlyList<SceneSolidFace> FoundationFaces { get; private init; } = [];

    /// <summary>Lances de escada do documento que dá para desenhar.</summary>
    public IReadOnlyList<StairRun> Stairs { get; private init; } = [];

    /// <summary>Faces das escadas, com os degraus, para fora.</summary>
    public IReadOnlyList<SceneSolidFace> StairFaces { get; private init; } = [];

    /// <summary>Cargas nodais do caso mostrado (vazio se nenhum caso foi pedido).</summary>
    public IReadOnlyList<SceneNodalLoad> NodalLoads { get; }

    /// <summary>Cargas distribuídas em barras do caso mostrado (uniformes e trapezoidais).</summary>
    public IReadOnlyList<SceneMemberLoad> MemberLoads { get; }

    /// <summary>Cargas que os panos do caso mostrado levam às barras (a mesma distribuição do Calcular).</summary>
    public IReadOnlyList<ScenePanelBeamLoad> PanelBeamLoads { get; private init; } = [];

    /// <summary>Panos de carga, sempre desenhados (contorno tracejado), com a carga do caso mostrado.</summary>
    public IReadOnlyList<ScenePanel> Panels { get; private init; } = [];

    /// <summary>Forças concentradas em barras do caso mostrado.</summary>
    public IReadOnlyList<ScenePointLoad> PointLoads { get; private init; } = [];

    public IReadOnlyList<SceneImposed> Imposed { get; private init; } = [];

    /// <summary>Caixa envolvente dos nós e barras (vazia sem nada).</summary>
    public Bounds3 Bounds { get; }

    public bool IsEmpty => Nodes.Count == 0;

    /// <summary>
    /// A cena sem os tipos que o painel Projeto ocultou ("members", "supports", "plates", "shells", "panels", "solids");
    /// os nós ficam (quem os esconde é a opção do quadro), e as cargas das barras saem com elas.
    /// </summary>
    public SceneModel Without(IReadOnlySet<string> kinds)
    {
        if (kinds.Count == 0)
            return this;
        bool H(string k) => kinds.Contains(k);
        var noMembers = H("members");
        return new SceneModel(Nodes, noMembers ? [] : Members, H("supports") ? [] : Supports, H("shells") ? [] : Shells, NodalLoads,
            MemberLoads.Where(l => l.Source is PlateLineLoad ? !H("plates") : l.Source is StairLoad ? !H("stairs") : !noMembers).ToList())
        {
            MemberColors = MemberColors,
            GridAxes = GridAxes,
            Levels = Levels,
            ColumnStates = ColumnStates,
            Plates = H("plates") ? [] : Plates,
            Panels = H("panels") ? [] : Panels,
            PanelBeamLoads = noMembers ? [] : PanelBeamLoads,
            PointLoads = noMembers ? [] : PointLoads,
            Imposed = noMembers ? Imposed.Where(i => i.MemberId is null).ToList() : Imposed,
            SolidFaces = H("solids") ? [] : SolidFaces,
            FoundationFaces = FoundationFaces,
            Stairs = H("stairs") ? [] : Stairs,
            StairFaces = H("stairs") ? [] : StairFaces,
        };
    }

    /// <summary>
    /// Só parte da cena, para a vista 3D de uma seleção (como no CYPE 3D): nós, barras, lajes e panos que passam no
    /// filtro, com os apoios e as cargas deles. Os nós nas pontas das barras mantidas ficam sempre.
    /// </summary>
    public SceneModel Only(Func<int, bool> node, Func<int, bool> member, Func<int, bool> plate, Func<int, bool> panel)
    {
        var members = Members.Where(m => member(m.Id)).ToList();
        var ends = members.SelectMany(m => new[] { m.StartNode, m.EndNode }).ToHashSet();
        var nodes = Nodes.Where(n => node(n.Id) || ends.Contains(n.Id)).ToList();
        var kept = nodes.Select(n => n.Id).ToHashSet();
        var memberIds = members.Select(m => m.Id).ToHashSet();
        return new SceneModel(nodes, members, Supports.Where(x => kept.Contains(x.NodeId)).ToList(), [],
            NodalLoads.Where(l => kept.Contains(l.NodeId)).ToList(), MemberLoads.Where(l => l.Source is PlateLineLoad p ? plate(p.Plate) : memberIds.Contains(l.MemberId)).ToList())
        {
            MemberColors = MemberColors,
            GridAxes = GridAxes,
            Levels = Levels,
            ColumnStates = ColumnStates,
            Plates = Plates.Where(x => plate(x.Id)).ToList(),
            Panels = Panels.Where(x => panel(x.Id)).ToList(),
            PanelBeamLoads = PanelBeamLoads.Where(l => memberIds.Contains(l.MemberId)).ToList(),
            PointLoads = PointLoads.Where(l => memberIds.Contains(l.MemberId)).ToList(),
            Imposed = Imposed.Where(i => i.MemberId is { } m ? memberIds.Contains(m) : kept.Contains(i.NodeId!.Value)).ToList(),
        };
    }

    /// <summary>Monta a cena; as referências do documento valem pelo número do nó (ver <see cref="ModelDocument"/>).</summary>
    /// <summary>Cargas do pano no caso, como vetores (kN/m²) nos eixos globais.</summary>
    private static IReadOnlyList<Vec3> PanelForces(ModelDocument document, int panelId, int? caseKey) =>
        caseKey is not { } k ? [] : document.LoadCases.FirstOrDefault(c => c.Key == k)?.Loads.OfType<Reacao.Core.Model.PanelLoad>()
            .Where(l => l.Panel == panelId && l.Value != 0)
            .Select(l => l.Direction switch
            {
                Reacao.Core.Model.LoadDirection.GlobalX => new Vec3(l.Value, 0, 0),
                Reacao.Core.Model.LoadDirection.GlobalY => new Vec3(0, l.Value, 0),
                Reacao.Core.Model.LoadDirection.LocalZ when document.LoadPanels.GetValueOrDefault(panelId) is { } p
                    && Reacao.Core.Model.PlaneGeometry.Normal(p.Outline) is var n => new Vec3(n.X, n.Y, n.Z) * l.Value,
                _ => new Vec3(0, 0, l.Value),
            }).ToList() ?? [];

    /// <summary>Lance de pilar que chega a um nó: centro do sólido no nó, eixos da seção e o lado para onde vai.</summary>
    private sealed record ColumnEnd(int Member, Vec3 Center, Vec3 Y, Vec3 Z, SectionBounds Bounds, bool Below);

    /// <summary>Pilares (barras de pórtico quase verticais com medidas externas) que chegam a cada nó.</summary>
    private static Dictionary<int, List<ColumnEnd>> ColumnsAtNodes(ModelDocument document)
    {
        var columns = new Dictionary<int, List<ColumnEnd>>();
        foreach (var m in document.Members.Values)
        {
            if (m.Section.Bounds is not { } bounds || !IsColumn(document, m))
                continue;
            var (a, b) = (document.Nodes[m.Start.Id], document.Nodes[m.End.Id]);
            var c = m.With(start: a, end: b);
            var (start, end) = PlacedAxis(c);
            var r = c.LocalAxes();
            foreach (var (node, at, other) in new[] { (a, start, b), (b, end, a) })
                (columns.TryGetValue(node.Id, out var list) ? list : columns[node.Id] = [])
                    .Add(new(m.Id, at, new(r[1, 0], r[1, 1], r[1, 2]), new(r[2, 0], r[2, 1], r[2, 2]), bounds, other.Z < node.Z));
        }

        return columns;
    }

    /// <summary>Eixo do sólido: o da barra, deslocado pela disposição da seção.</summary>
    private static (Vec3 Start, Vec3 End) PlacedAxis(Member m)
    {
        var (s, e) = (m.StartPoint, m.EndPoint);
        var (os, oe) = m.Placement is { IsNeutral: false } p && (p.Point == InsertionPoint.Centroid || m.Section.Bounds is not null)
            ? p.AxisOffsets(m, m.Section.Bounds) : (Vector3.Zero, Vector3.Zero);
        return (new(s.X + os.X, s.Y + os.Y, s.Z + os.Z), new(e.X + oe.X, e.Y + oe.Y, e.Z + oe.Z));
    }

    /// <summary>
    /// Pontas do sólido: o eixo deslocado pela disposição da seção e, na viga horizontal, levado até a face do pilar em
    /// cada ponta (<see cref="FaceDistance"/>). Nulo quando o sólido coincide com o eixo.
    /// </summary>
    private static (Vec3 Start, Vec3 End)? SolidEnds(Member m, Vec3 start, Vec3 end, Dictionary<int, List<ColumnEnd>> columns)
    {
        var (s, e) = PlacedAxis(m);
        var axis = e - s;
        var length = axis.Length;
        if (length > 0 && Math.Abs(axis.Z) < 0.02 * length)
        {
            var u = axis * (1 / length);
            var (d0, d1) = (FaceDistance(m, s, u, columns.GetValueOrDefault(m.Start.Id)), FaceDistance(m, e, -u, columns.GetValueOrDefault(m.End.Id)));
            if (d0 + d1 < length)
                (s, e) = (s + u * d0, e - u * d1);
        }

        return s == start && e == end ? null : (s, e);
    }

    /// <summary>
    /// Distância da ponta da viga, no sentido <paramref name="into"/> dela, até onde a tampa inteira ainda encosta no pilar:
    /// negativa quando o pilar fica para trás do nó. Conta o lance que está na altura da viga; com lances diferentes acima e
    /// abaixo na altura dela, o que deixa a viga ir mais longe, para não abrir vão. A viga que passa por baixo do pilar que
    /// nasce vai até o nó.
    /// </summary>
    private static double FaceDistance(Member beam, Vec3 at, Vec3 into, List<ColumnEnd>? columns)
    {
        if (columns is null)
            return 0;
        const double tolerance = 1e-3;
        var side = Vec3.Cross(new Vec3(0, 0, 1), into).Normalized();
        var r = beam.LocalAxes();
        var section = Corners(beam.Section.Bounds ?? new(0, 0, 0, 0), new(r[1, 0], r[1, 1], r[1, 2]), new(r[2, 0], r[2, 1], r[2, 2]));
        var (left, right) = (section.Min(q => Vec3.Dot(q, side)), section.Max(q => Vec3.Dot(q, side)));
        var (bottom, top) = (at.Z + section.Min(q => q.Z), at.Z + section.Max(q => q.Z));

        var ends = columns.Select(c =>
        {
            var center = c.Center - at;
            // Parte da largura da viga que encosta no pilar.
            var across = Corners(c.Bounds, c.Y, c.Z).Select(q => Vec3.Dot(q + center, side)).ToArray();
            var (lo, hi) = (Math.Max(left, across.Min()), Math.Min(right, across.Max()));
            return (Column: c, Touches: hi - lo >= Math.Min(tolerance, right - left), Distance: Math.Min(Exit(lo), Exit(hi)));

            // Onde a reta paralela à viga, a q do eixo dela, sai do retângulo do pilar.
            double Exit(double q) => Math.Min(Along(q, c.Y, c.Bounds.YMin, c.Bounds.YMax), Along(q, c.Z, c.Bounds.ZMin, c.Bounds.ZMax));

            double Along(double q, Vec3 a, double min, double max)
            {
                var slope = Vec3.Dot(into, a);
                // Face quase paralela à viga (até 6°) não a corta: a viga da largura do pilar entraria nele por milímetros de sobra.
                return Math.Abs(slope) < 0.1 ? double.PositiveInfinity
                    : ((slope > 0 ? max : min) - Vec3.Dot(side * q - center, a)) / slope;
            }
        }).Where(x => x.Touches).ToList();

        var (below, above) = (ends.Where(x => x.Column.Below).ToList(), ends.Where(x => !x.Column.Below).ToList());
        var node = columns[0].Center.Z;
        var hangs = bottom < node - tolerance;
        var held = (hangs || above.Count == 0 ? below : []).Concat(top > node + tolerance && (below.Count > 0 || !hangs) ? above : []).ToList();
        return held.Count == 0 ? 0 : held.Min(x => x.Distance);
    }

    private static Vec3[] Corners(SectionBounds b, Vec3 y, Vec3 z) =>
        [y * b.YMin + z * b.ZMin, y * b.YMax + z * b.ZMin, y * b.YMax + z * b.ZMax, y * b.YMin + z * b.ZMax];

    /// <summary>Nome de cada barra pela peça ou pelo grupo; o grupo de várias barras só nomeia pilar (os lances do P1).</summary>
    private static Dictionary<int, string> PieceNames(ModelDocument document)
    {
        var names = new Dictionary<int, string>();
        foreach (var g in document.MemberGroups)
            foreach (var id in g.Members)
                if (g.Members.Count == 1 || document.Members.TryGetValue(id, out var m) && IsColumn(document, m))
                    names[id] = g.Name;
        foreach (var p in document.Pieces)
            foreach (var id in p.Members)
                // "P5" dado sozinho a uma viga em pedaços se lê como o pilar P5: ela leva o número do primeiro pedaço.
                names[id] = p.Name.Length > 1 && p.Name[0] == 'P' && p.Name.AsSpan(1).IndexOfAnyExceptInRange('0', '9') < 0
                    && document.Members.TryGetValue(id, out var m) && !IsColumn(document, m) ? "V" + p.Members[0].ToString(System.Globalization.CultureInfo.InvariantCulture) : p.Name;
        return names;
    }

    /// <summary>Pilar (P) e viga (V) de pórtico: o nome dado ou o número da barra, como nas folhas de forma do Revit.</summary>
    private static string? LabelOf(Member m, Dictionary<int, string> names)
    {
        if (m.Behavior != MemberBehavior.Frame)
            return null;
        var rise = Math.Abs(m.End.Z - m.Start.Z) / m.Length;
        var prefix = rise > 0.98 ? "P" : rise < 0.02 ? "V" : null;
        return prefix is null ? null : names.GetValueOrDefault(m.Id) ?? prefix + m.Id.ToString(System.Globalization.CultureInfo.InvariantCulture);
    }

    private static bool IsColumn(ModelDocument document, Member m) =>
        m.Behavior == MemberBehavior.Frame && document.Nodes.TryGetValue(m.Start.Id, out var a) && document.Nodes.TryGetValue(m.End.Id, out var b)
        && Math.Abs(b.Z - a.Z) > 0.98 * Math.Sqrt(Math.Pow(b.X - a.X, 2) + Math.Pow(b.Y - a.Y, 2) + Math.Pow(b.Z - a.Z, 2));

    private static Dictionary<int, ColumnState> ColumnStatesOf(ModelDocument document)
    {
        var (below, above) = (new HashSet<int>(), new HashSet<int>());
        foreach (var m in document.Members.Values.Where(m => IsColumn(document, m)))
        {
            var up = document.Nodes[m.End.Id].Z > document.Nodes[m.Start.Id].Z;
            above.Add(up ? m.Start.Id : m.End.Id);
            below.Add(up ? m.End.Id : m.Start.Id);
        }

        var states = below.Except(above).ToDictionary(n => n, _ => ColumnState.Ends);
        foreach (var n in above.Except(below).Where(n => !document.Supports.ContainsKey(n)))
            states[n] = ColumnState.Starts;
        return states;
    }

    /// <summary>Carga vertical por metro lançada em cada barra (ver <see cref="SceneMember.LineLoad"/>).</summary>
    private static Dictionary<int, (double Permanent, double Variable)> LineLoads(ModelDocument document)
    {
        var sums = new Dictionary<int, (double Permanent, double Variable)>();
        var partial = Editing.CombinationEdits.PartialKeys(document);
        foreach (var c in document.LoadCases.Where(c => c.Nature is LoadNature.Permanent or LoadNature.Variable && !partial.Contains(c.Key)))
        {
            foreach (var load in c.Loads)
            {
                var (id, direction, value) = load switch
                {
                    MemberUniformLoad u => (u.Member.Id, u.Direction, u.Value),
                    MemberDistributedLoad p => (p.Member.Id, p.Direction, (p.StartValue + p.EndValue) / 2),
                    _ => default,
                };
                if (value == 0 || !document.Members.TryGetValue(id, out var m) || !document.Nodes.TryGetValue(m.Start.Id, out var a)
                    || !document.Nodes.TryGetValue(m.End.Id, out var b))
                    continue;
                var current = m.With(start: a, end: b);
                var length = current.Length;
                if (length <= 0)
                    continue;
                if (load is MemberDistributedLoad d)
                    value *= (Math.Clamp(d.EndPosition ?? length, 0, length) - Math.Clamp(d.StartPosition, 0, length)) / length;
                var axes = current.LocalAxes();
                var down = -value * direction switch
                {
                    LoadDirection.GlobalZ => 1,
                    LoadDirection.LocalY => axes[1, 2],
                    LoadDirection.LocalZ => axes[2, 2],
                    _ => 0,
                };
                var s = sums.GetValueOrDefault(id);
                sums[id] = c.Nature == LoadNature.Permanent ? (s.Permanent + down, s.Variable) : (s.Permanent, s.Variable + down);
            }
        }

        return sums;
    }

    public static SceneModel Build(ModelDocument document, IProfileOutlineSource? outlines = null, int? loadCaseKey = null)
    {
        outlines ??= CatalogOutlineSource.Instance;
        // Camadas escondidas: o objeto sai da cena (não aparece, não é apontado e não atrai o cursor).
        bool Hidden(LayerTarget t, int id) => !document.LayerAssignments.IsEmpty && Editing.LayerEdits.IsHidden(document, t, id);
        var nodes = document.Nodes.Values.Where(n => !Hidden(LayerTarget.Node, n.Id))
            .Select(n => new SceneNode(n.Id, new Vec3(n.X, n.Y, n.Z))).ToList();

        var colors = new Dictionary<int, uint>();
        var members = new List<SceneMember>(document.Members.Count);
        var columns = ColumnsAtNodes(document);
        var names = PieceNames(document);
        var lineLoads = LineLoads(document);
        foreach (var m in document.Members.Values)
        {
            if (Hidden(LayerTarget.Member, m.Id))
                continue;
            if (Editing.LayerEdits.Find(document, Editing.LayerEdits.LayerOf(document, LayerTarget.Member, m.Id)) is { } layer)
                colors[m.Id] = Editing.LayerEdits.Argb(layer.Color);
            if (!document.Nodes.TryGetValue(m.Start.Id, out var a) || !document.Nodes.TryGetValue(m.End.Id, out var b))
                continue;
            var current = m.With(start: a, end: b);
            if (current.Length <= 0)
                continue;
            var axes = current.LocalAxes();
            var sp = current.StartPoint;
            var ep = current.EndPoint;
            var solid = SolidEnds(current, new Vec3(sp.X, sp.Y, sp.Z), new Vec3(ep.X, ep.Y, ep.Z), columns);
            members.Add(new SceneMember(m.Id, a.Id, b.Id, new Vec3(sp.X, sp.Y, sp.Z), new Vec3(ep.X, ep.Y, ep.Z),
                new Vec3(axes[1, 0], axes[1, 1], axes[1, 2]), new Vec3(axes[2, 0], axes[2, 1], axes[2, 2]),
                m.Section.Name, outlines.Find(m.Section),
                Editing.Classification.Of(m.ConnectionAtStart), Editing.Classification.Of(m.ConnectionAtEnd),
                m.AxialLimit == AxialLimit.TensionOnly, m.Material.Kind is MaterialKind.CastInPlaceConcrete or MaterialKind.PrecastConcrete)
            {
                SolidStart = solid?.Start,
                SolidEnd = solid?.End,
                Label = LabelOf(current, names),
                LineLoad = lineLoads.GetValueOrDefault(m.Id),
            });
        }

        var supports = new List<SceneSupport>(document.Supports.Count);
        foreach (var (nodeId, s) in document.Supports)
        {
            if (document.Nodes.TryGetValue(nodeId, out var n) && !Hidden(LayerTarget.Support, nodeId))
                supports.Add(new SceneSupport(nodeId, new Vec3(n.X, n.Y, n.Z), KindOf(s)));
        }

        var shells = new List<SceneShell>(document.Shells.Count);
        foreach (var sh in document.Shells.Values)
        {
            if (Hidden(LayerTarget.Shell, sh.Id))
                continue;
            var corners = sh.Nodes.Select(n => document.Nodes.TryGetValue(n.Id, out var c) ? new Vec3(c.X, c.Y, c.Z) : (Vec3?)null).ToList();
            if (corners.All(c => c is not null))
                shells.Add(new SceneShell(sh.Id, corners.Select(c => c!.Value).ToArray()));
        }

        var nodal = new List<SceneNodalLoad>();
        var distributed = new List<SceneMemberLoad>();
        var points = new List<ScenePointLoad>();
        var imposed = new List<SceneImposed>();
        if (loadCaseKey is { } key && document.LoadCases.FirstOrDefault(c => c.Key == key) is { } lc)
        {
            var byId = members.ToDictionary(m => m.Id);
            foreach (var load in lc.Loads)
            {
                switch (load)
                {
                    case NodalLoad l when document.Nodes.TryGetValue(l.Node.Id, out var n) && !Hidden(LayerTarget.Node, n.Id):
                        var f = new Vec3(l.Fx, l.Fy, l.Fz);
                        if (f.Length > 0)
                            nodal.Add(new SceneNodalLoad(n.Id, new Vec3(n.X, n.Y, n.Z), f, load));
                        var moment = new Vec3(l.Mx, l.My, l.Mz);
                        if (moment.Length > 0)
                            nodal.Add(new SceneNodalLoad(n.Id, new Vec3(n.X, n.Y, n.Z), moment, load) { IsMoment = true });
                        break;
                    case MemberUniformLoad l when byId.TryGetValue(l.Member.Id, out var m):
                        distributed.Add(new SceneMemberLoad(m.Id, m.Start, m.End, DirectionOf(m, l.Direction), l.Value, l.Value, load));
                        break;
                    case MemberDistributedLoad l when byId.TryGetValue(l.Member.Id, out var m):
                        var length = (m.End - m.Start).Length;
                        var axis = (m.End - m.Start).Normalized();
                        var s0 = Math.Clamp(l.StartPosition, 0, length);
                        var s1 = Math.Clamp(l.EndPosition ?? length, 0, length);
                        distributed.Add(new SceneMemberLoad(m.Id, m.Start + axis * s0, m.Start + axis * s1, DirectionOf(m, l.Direction), l.StartValue, l.EndValue, load));
                        break;
                    case PlateLineLoad l when document.Plates.ContainsKey(l.Plate):
                        distributed.Add(new SceneMemberLoad(0, new Vec3(l.Start.X, l.Start.Y, l.Start.Z), new Vec3(l.End.X, l.End.Y, l.End.Z),
                            new Vec3(0, 0, 1), l.Value, l.Value, load));
                        break;
                    case StairLoad l when document.Stairs.FirstOrDefault(s => s.Id == l.Stair) is { } stair:
                        var (below, above) = stair.Reactions(l.Dead, l.Live);
                        foreach (var (q, end) in new[] { (stair.OnGround ? 0 : below, false), (above, true) })
                        {
                            var (sa, sb) = stair.SupportLine(end);
                            if (q != 0)
                                distributed.Add(new SceneMemberLoad(0, new Vec3(sa.X, sa.Y, sa.Z), new Vec3(sb.X, sb.Y, sb.Z), new Vec3(0, 0, 1), -q, -q, load));
                        }

                        break;
                    case MemberPointLoad l when byId.TryGetValue(l.Member.Id, out var m) && l.Value != 0:
                        var len = (m.End - m.Start).Length;
                        var at = m.Start + (m.End - m.Start).Normalized() * Math.Clamp(l.Position, 0, len);
                        points.Add(new ScenePointLoad(m.Id, at, DirectionOf(m, l.Direction) * l.Value, load));
                        break;
                    case MemberTemperatureLoad l when byId.TryGetValue(l.Member.Id, out var m):
                        var mid = (m.Start + m.End) * 0.5;
                        Imposed(mid, m.Id, null, ("ΔT", l.Uniform, "°C"), ("ΔT₂", l.UniformAtEnd is { } e && e != l.Uniform ? e : 0, "°C"),
                            ("∇Ty", l.GradientY, "°C/m"), ("∇Tz", l.GradientZ, "°C/m"));
                        break;
                    case MemberElongation l when byId.TryGetValue(l.Member.Id, out var m):
                        Imposed((m.Start + m.End) * 0.5, m.Id, null, ("Δℓ", l.Value * 1000, "mm"));
                        break;
                    case SupportDisplacement l when document.Nodes.TryGetValue(l.Node.Id, out var n) && !Hidden(LayerTarget.Node, n.Id):
                        Imposed(new Vec3(n.X, n.Y, n.Z), null, n.Id, ("δx", l.Ux * 1000, "mm"), ("δy", l.Uy * 1000, "mm"), ("δz", l.Uz * 1000, "mm"),
                            ("θx", l.Rx, "rad"), ("θy", l.Ry, "rad"), ("θz", l.Rz, "rad"));
                        break;
                }
            }
        }

        // Mesmo ponto (barra com temperatura e alongamento, ou várias cargas no caso): as linhas continuam a contagem.
        void Imposed(Vec3 at, int? member, int? node, params (string Symbol, double Value, string Unit)[] parts)
        {
            var row = imposed.Count(i => i.MemberId == member && i.NodeId == node);
            foreach (var (symbol, value, unit) in parts.Where(x => x.Value != 0))
                imposed.Add(new SceneImposed(at, symbol, value, unit, row++, member, node));
        }

        return new SceneModel(nodes, members, supports, shells, nodal, distributed) {
            Plates = document.Plates.Values.Select(p => new ScenePlate(p.Id, p.Outline.Select(v => new Vec3(v.X, v.Y, v.Z)).ToList(), p.Thickness,
                loadCaseKey is { } lk ? document.LoadCases.FirstOrDefault(c => c.Key == lk)?.Loads.OfType<Reacao.Core.Model.PlatePressure>()
                    .Where(l => l.Plate == p.Id).Sum(l => l.At(p.Outline.Min(v => v.Z))) ?? 0 : 0)
            {
                Openings = (p.Openings ?? []).Select(o => (IReadOnlyList<Vec3>)o.Select(v => new Vec3(v.X, v.Y, v.Z)).ToList()).ToList(),
                Name = string.IsNullOrWhiteSpace(p.Name) ? $"L{p.Id}" : p.Name,
                Type = p.System?.Type ?? SlabType.Solid,
                Drawing = SlabDrawing.Of(p),
            }).ToList(),
            ColumnStates = ColumnStatesOf(document),
            GridAxes = document.GridAxes, Levels = document.Levels, MemberColors = colors, PointLoads = points, Imposed = imposed,
            SolidFaces = SolidFacesOf(document),
            FoundationFaces = FoundationFacesOf(document),
            Stairs = document.Stairs.Where(s => s.Validate().Count == 0).ToList(),
            StairFaces = StairFacesOf(document),
            PanelBeamLoads = PanelBeamLoadsOf(document, loadCaseKey, members),
            Panels = document.LoadPanels.Values.Select(p => new ScenePanel(p.Id, p.Outline.Select(v => new Vec3(v.X, v.Y, v.Z)).ToList(),
                loadCaseKey is { } k ? Editing.PanelEdits.LoadIn(document, p.Id, k) : 0,
                p.Distribution == Reacao.Core.Model.PanelDistribution.OneWay && p.SpanDirection is { } sd ? new Vec3(sd.X, sd.Y, sd.Z) : null,
                PanelForces(document, p.Id, loadCaseKey))).ToList(),
        };
    }

    // Face pelos nós de canto (no tetraedro de 10 nós, os três primeiros da face); a chave ordenada acha as internas.
    private static IReadOnlyList<SceneSolidFace> SolidFacesOf(ModelDocument document)
    {
        if (document.Solids.IsEmpty)
            return [];
        var faces = document.Solids.Values
            .SelectMany(e => e.Faces.Select(f => (Id: e.Id, Nodes: (f.Length == 6 ? f[..3] : f).Select(i => e.Nodes[i].Id).ToArray())))
            .ToList();
        var shared = faces.GroupBy(f => string.Join(",", f.Nodes.Order())).Where(g => g.Count() > 1).Select(g => g.Key).ToHashSet();
        var list = new List<SceneSolidFace>();
        foreach (var f in faces)
        {
            if (shared.Contains(string.Join(",", f.Nodes.Order())) || !f.Nodes.All(document.Nodes.ContainsKey))
                continue;
            list.Add(new SceneSolidFace(f.Id, f.Nodes.Select(n => new Vec3(document.Nodes[n].X, document.Nodes[n].Y, document.Nodes[n].Z)).ToArray()));
        }

        return list;
    }

    /// <summary>Comprimento desenhado das estacas (m).</summary>
    // shortcut: o arquivo não guarda o comprimento da estaca; trocar quando o formato tiver a cota da ponta.
    public const double PileStub = 1.5;

    /// <summary>
    /// Fundação como caixa de a × b × h (ou borda h0 e rampa, na piramidal) com o topo na cota do nó do primeiro pilar, centro deslocado de
    /// (OffsetX, OffsetY) em planta e eixo a girado de <see cref="Foundation.Rotation"/>; estacas como prismas de oito
    /// lados de <see cref="PileStub"/> abaixo do bloco. Faces com os cantos no sentido anti-horário visto de fora.
    /// </summary>
    internal static IReadOnlyList<SceneSolidFace> FoundationFacesOf(ModelDocument document)
    {
        var list = new List<SceneSolidFace>();
        // Sapata corrida sob parede do modelo: caixa ao longo da base dela, com número negativo para o clique não a tomar por fundação de pilar.
        foreach (var s in document.StripFootings)
        {
            if (s.Wall is not { } id || !document.Plates.TryGetValue(id, out var wall))
                continue;
            var (from, to) = StripFooting.BaseOf(wall);
            if (!((to - from).Length > 1e-3))
                continue;
            var side = new Vec3(-(to.Y - from.Y), to.X - from.X, 0) * (s.B / 2 / (to - from).Length);
            var shift = side * (-2 * s.Offset / s.B); // com a parede na borda, a sapata vai para dentro
            var (p, q) = (new Vec3(from.X, from.Y, from.Z) + shift, new Vec3(to.X, to.Y, to.Z) + shift);
            Prism(list, -s.Id, [p - side, q - side, q + side, p + side], s.H);
        }

        foreach (var f in document.Foundations)
        {
            if (f.Columns.Count == 0 || !document.Nodes.TryGetValue(f.Columns[0].Node, out var n) || !(f.A > 0 && f.B > 0 && f.H > 0))
                continue;
            var u = new Vec3(Math.Cos(f.Rotation), Math.Sin(f.Rotation), 0);
            var v = new Vec3(-u.Y, u.X, 0);
            var c = new Vec3(n.X + f.OffsetX, n.Y + f.OffsetY, n.Z);
            Vec3[] Rectangle(Vec3 at, double a, double b) => [at + u * (-a / 2) + v * (-b / 2), at + u * (a / 2) + v * (-b / 2), at + u * (a / 2) + v * (b / 2), at + u * (-a / 2) + v * (b / 2)];
            var ramp = f.IsSloped ? f.H - f.EdgeHeight!.Value : 0;
            var edge = Rectangle(c - new Vec3(0, 0, ramp), f.A, f.B);
            Prism(list, f.Id, edge, f.H - ramp);
            if (ramp > 0)
            {
                // Piramidal: a rampa vai da borda até o topo plano, que é o pilar mais a folga.
                var margin = 2 * (f.TopMargin ?? 0.025);
                var top = Rectangle(new Vec3(n.X, n.Y, n.Z), f.Columns[0].Ap + margin, f.Columns[0].Bp + margin);
                list.Add(new SceneSolidFace(f.Id, top));
                for (var i = 0; i < 4; i++)
                    list.Add(new SceneSolidFace(f.Id, [edge[i], edge[(i + 1) % 4], top[(i + 1) % 4], top[i]]));
            }

            if (f.PileDiameter is not > 0)
                continue;
            var r = f.PileDiameter.Value / 2;
            foreach (var p in f.Piles ?? [])
            {
                var pc = c + u * p.X + v * p.Y - new Vec3(0, 0, f.H);
                Prism(list, f.Id, Enumerable.Range(0, 8).Select(i => pc + u * (r * Math.Cos(i * Math.PI / 4)) + v * (r * Math.Sin(i * Math.PI / 4))).ToArray(), PileStub);
            }
        }

        return list;
    }

    /// <summary>Lance e patamares por fatias de um degrau, todas convexas: topo, fundo, lados e o espelho.</summary>
    private static IReadOnlyList<SceneSolidFace> StairFacesOf(ModelDocument document)
    {
        var list = new List<SceneSolidFace>();
        foreach (var s in document.Stairs.Where(s => s.Validate().Count == 0))
        {
            var u = new Vec3((s.End.X - s.Start.X) / s.Span, (s.End.Y - s.Start.Y) / s.Span, 0);
            var v = new Vec3(-u.Y, u.X, 0) * (s.Width / 2);
            var (z0, z1) = (s.Start.Z, s.End.Z);
            var drop = s.Thickness * double.Hypot(1, s.Riser / s.Tread);
            double Soffit(double x) => z0 + (x - s.StartLanding) / s.Tread * s.Riser - drop;
            double? previous = null, below = null; // piso e fundo da fatia anterior; a frente da primeira desce até o fundo dela
            if (s.StartLanding > 0)
                Slice(0, s.StartLanding, z0 - s.Thickness, z0 - s.Thickness, z0);
            for (var i = 0; i < s.Risers - 1; i++)
            {
                var (a, b) = (s.StartLanding + i * s.Tread, s.StartLanding + (i + 1) * s.Tread);
                Slice(a, b, Soffit(a), Soffit(b), z0 + (i + 1) * s.Riser);
            }

            if (s.EndLanding > 0)
                Slice(s.Span - s.EndLanding, s.Span, z1 - s.Thickness, z1 - s.Thickness, z1);
            else
                Front(s.Span, previous!.Value, z1);

            Vec3 At(double x, double z, int side) => new Vec3(s.Start.X, s.Start.Y, z) + u * x + v * side;

            void Slice(double a, double b, double bottomA, double bottomB, double top)
            {
                Front(a, previous ?? bottomA, top);
                if (below is { } under)
                {
                    Front(a, bottomA, under);
                    if (bottomA - under > 1e-6) // degrau por baixo, onde o lance chega ao patamar de cima
                        Face(At(a, under, -1), At(a, under, 1), At(a, bottomA, 1), At(a, bottomA, -1));
                }

                Face(At(a, top, -1), At(b, top, -1), At(b, top, 1), At(a, top, 1));
                Face(At(a, bottomA, 1), At(b, bottomB, 1), At(b, bottomB, -1), At(a, bottomA, -1));
                Face(At(a, bottomA, -1), At(b, bottomB, -1), At(b, top, -1), At(a, top, -1));
                Face(At(b, bottomB, 1), At(a, bottomA, 1), At(a, top, 1), At(b, top, 1));
                (previous, below) = (top, bottomB);
                if (b > s.Span - 1e-9)
                    Face(At(b, bottomB, -1), At(b, bottomB, 1), At(b, top, 1), At(b, top, -1));
            }

            // Espelho: do piso anterior ao seguinte, virado para quem sobe.
            void Front(double x, double low, double top)
            {
                if (top - low > 1e-6)
                    Face(At(x, low, 1), At(x, low, -1), At(x, top, -1), At(x, top, 1));
            }

            void Face(params Vec3[] corners) => list.Add(new SceneSolidFace(s.Id, corners));
        }

        return list;
    }

    // Prisma vertical de altura h abaixo do polígono do topo (anti-horário visto de cima).
    private static void Prism(List<SceneSolidFace> list, int id, Vec3[] top, double h)
    {
        var down = new Vec3(0, 0, -h);
        var bottom = top.Select(p => p + down).ToArray();
        list.Add(new SceneSolidFace(id, top));
        list.Add(new SceneSolidFace(id, bottom.Reverse().ToArray()));
        for (var i = 0; i < top.Length; i++)
        {
            var j = (i + 1) % top.Length;
            list.Add(new SceneSolidFace(id, [bottom[i], bottom[j], top[j], top[i]]));
        }
    }

    /// <summary>Pontos por barra no perfil da carga dos panos.</summary>
    public const int PanelProfilePoints = 25;

    /// <summary>
    /// Distribui as cargas de pano do caso pelas barras com a rotina do núcleo (<see cref="Reacao.Core.Preprocessing.PanelLoadDistribution"/>),
    /// a mesma do modelo de análise, e junta por barra num perfil de valores.
    /// </summary>
    private static IReadOnlyList<ScenePanelBeamLoad> PanelBeamLoadsOf(ModelDocument document, int? loadCaseKey, IReadOnlyList<SceneMember> members)
    {
        if (loadCaseKey is not { } key || document.LoadCases.FirstOrDefault(c => c.Key == key) is not { } lc
            || !lc.Loads.OfType<PanelLoad>().Any())
            return [];
        StructuralModel model;
        try
        {
            model = ModelBridge.ToModel(document);
        }
        catch (Exception e) when (e is InvalidOperationException or ArgumentException)
        {
            return [];
        }

        var byId = members.ToDictionary(m => m.Id);
        var profiles = new Dictionary<(int Member, LoadDirection Direction), double[]>();
        foreach (var load in lc.Loads.OfType<PanelLoad>())
        {
            if (!document.LoadPanels.TryGetValue(load.Panel, out var panel) || panel.Validate().Count > 0)
                continue;
            foreach (var l in Reacao.Core.Preprocessing.PanelLoadDistribution.Distribute(model, panel, load).Loads)
            {
                if (!byId.TryGetValue(l.Member.Id, out var m))
                    continue;
                var length = (m.End - m.Start).Length;
                var end = l.EndPosition ?? length;
                if (!profiles.TryGetValue((m.Id, l.Direction), out var values))
                    profiles[(m.Id, l.Direction)] = values = new double[PanelProfilePoints];
                for (var i = 0; i < PanelProfilePoints; i++)
                {
                    // Trecho semiaberto [início, fim): um ponto na emenda de dois trechos conta uma vez só.
                    var x = (i + 0.5) / PanelProfilePoints * length;
                    if (x >= l.StartPosition - 1e-12 && x < end - 1e-12 && end > l.StartPosition)
                        values[i] += l.StartValue + (l.EndValue - l.StartValue) * (x - l.StartPosition) / (end - l.StartPosition);
                }
            }
        }

        return profiles.Select(kv => new ScenePanelBeamLoad(kv.Key.Member, byId[kv.Key.Member].Start, byId[kv.Key.Member].End,
            DirectionOf(byId[kv.Key.Member], kv.Key.Direction), kv.Value)).ToList();
    }

    /// <summary>Direção unitária de uma carga de barra (eixos globais ou locais da barra).</summary>
    public static Vec3 DirectionOf(SceneMember m, LoadDirection direction) => direction switch
    {
        LoadDirection.LocalX => (m.End - m.Start).Normalized(),
        LoadDirection.LocalY => m.LocalY,
        LoadDirection.LocalZ => m.LocalZ,
        LoadDirection.GlobalX => Vec3.UnitX,
        LoadDirection.GlobalY => Vec3.UnitY,
        _ => Vec3.UnitZ,
    };

    /// <summary>Classifica o apoio pelas restrições e molas.</summary>
    public static SupportKind KindOf(Support s)
    {
        var f = s.Fixes;
        var translations = f.Take(3).Count(x => x);
        var rotations = f.Skip(3).Count(x => x);
        if (translations == 3 && rotations == 3)
            return SupportKind.Fixed;
        if (translations == 3)
            return SupportKind.Pinned;
        if (translations > 0)
            return SupportKind.Roller;
        return SupportKind.Spring;
    }
}
