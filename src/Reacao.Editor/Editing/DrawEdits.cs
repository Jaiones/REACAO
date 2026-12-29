using System.Collections.Immutable;
using Reacao.Core.Meshing;
using Reacao.Core.Model;
using Reacao.Editor.Document;
using Reacao.Editor.Scene;

namespace Reacao.Editor.Editing;

/// <summary>Tipo de apoio aplicado pela ferramenta Apoio.</summary>
public enum SupportType
{
    /// <summary>Tira o apoio.</summary>
    None,
    Fixed,
    Pinned,

    /// <summary>Só a translação vertical impedida.</summary>
    RollerZ,

    /// <summary>Rótula móvel em X: Dy e Dz impedidos.</summary>
    RollerX,

    /// <summary>Rótula móvel em Y: Dx e Dz impedidos.</summary>
    RollerY,

    /// <summary>Engaste que desliza em X (rotações e as outras translações impedidas).</summary>
    FixedSlidingX,

    /// <summary>Engaste que desliza em Y.</summary>
    FixedSlidingY,

    /// <summary>Engaste que desliza em Z.</summary>
    FixedSlidingZ,

    /// <summary>Rótula com a rotação em torno de Z impedida (translações e Rz).</summary>
    PinnedRz,
}

/// <summary>
/// Edições das ferramentas de desenho e de edição (roteiro v0.2, item 5): barras, apoios, cargas, mover, copiar,
/// espelhar e matriz. Cada uma é um único passo do desfazer.
/// </summary>
public static partial class DrawEdits
{
    /// <summary>Distância abaixo da qual dois pontos são o mesmo nó (0,1 mm).</summary>
    public const double MergeTolerance = 1e-4;

    /// <summary>Nó existente no ponto, dentro da tolerância.</summary>
    public static Node? NodeAt(ModelDocument d, Vec3 p, double tolerance = MergeTolerance) =>
        d.Nodes.Values.FirstOrDefault(n => Math.Abs(n.X - p.X) <= tolerance && Math.Abs(n.Y - p.Y) <= tolerance && Math.Abs(n.Z - p.Z) <= tolerance);

    /// <summary>Arredonda ao décimo de milímetro, para não guardar ruído de ponto flutuante do clique.</summary>
    public static double Round(double v)
    {
        var r = Math.Round(v, 4);
        return r == 0 ? 0 : r;
    }

    // Copiar, girar, espelhar e mover partem de pontos já certos: arredondar ao décimo de milímetro tirava do plano o
    // canto de um pano ou de uma laje inclinados, e o modelo não abria mais no cálculo.
    private static double Exact(double v)
    {
        var r = Math.Round(v, 9);
        return r == 0 ? 0 : r;
    }

    internal static (ModelDocument Doc, Node Node) EnsureNode(ModelDocument d, Vec3 p)
    {
        if (NodeAt(d, p) is { } n)
            return (d, n);
        return AddNode(d, Round(p.X), Round(p.Y), Round(p.Z));
    }

    private static (ModelDocument, Node) AddNode(ModelDocument d, double x, double y, double z)
    {
        var node = new Node(d.NextNodeId, x, y, z);
        return (d with { Nodes = d.Nodes.Add(node.Id, node) }, node);
    }

    /// <summary>
    /// Barra entre dois pontos: usa os nós que já existem nos pontos e cria os que faltam. Pontos coincidentes ou barra
    /// repetida (mesmos nós) não mudam nada. Com <paramref name="nodeAtCrossings"/>, onde a barra nova cruza ou toca
    /// outra barra de pórtico fora das pontas nasce um nó e as duas se dividem nele (no mesmo passo do desfazer).
    /// </summary>
    public static EditCommand AddMember(Vec3 a, Vec3 b, Section section, Material material, MemberKind kind = MemberKind.Frame,
        MemberRole role = MemberRole.Generic, bool nodeAtCrossings = false) =>
        new("edit.addMember", d =>
        {
            if ((a - b).Length <= MergeTolerance)
                return d;
            var (d1, na) = EnsureNode(d, a);
            var (d2, nb) = EnsureNode(d1, b);
            if (d2.Members.Values.Any(m => (m.Start.Id == na.Id && m.End.Id == nb.Id) || (m.Start.Id == nb.Id && m.End.Id == na.Id)))
                return d;
            var id = d2.NextMemberId;
            var (behavior, axial) = MemberKinds.Of(kind);
            var design = role == MemberRole.Generic ? null : new MemberDesign { Role = role };
            var d3 = d2 with { Members = d2.Members.Add(id, new Member(id, na, nb, section, material, behavior) { AxialLimit = axial, Design = design }) };
            d3 = ConcreteSettingsEdits.WithDefaultNonlinearity(d, d3, [id], []);
            return nodeAtCrossings ? SplitAtCrossings(d3, d3.Members[id]) : d3;
        });

    /// <summary>Distância máxima entre os eixos para contar como cruzamento (1 mm).</summary>
    public const double CrossingTolerance = 1e-3;

    /// <summary>
    /// Nós nos cruzamentos da barra com as outras barras de pórtico (as de treliça, como as diagonais de um X, não se
    /// dividem e ficam de fora), e as barras divididas nesses nós, com as cargas repartidas e a camada herdada.
    /// </summary>
    /// <remarks>shortcut: a divisão usa a do núcleo, que vale para o modelo inteiro: uma barra de pórtico que já tinha
    /// nó solto sobre o eixo também se divide. Trocar por uma divisão só das barras cruzadas se isso incomodar.</remarks>
    public static ModelDocument SplitAtCrossings(ModelDocument d, Member added)
    {
        if (added.Behavior != MemberBehavior.Frame)
            return d;
        var (a, b) = (P(added.Start), P(added.End));
        var points = d.Members.Values
            .Where(m => m.Id != added.Id && m.Behavior == MemberBehavior.Frame)
            .Select(m => Crossing(a, b, P(m.Start), P(m.End)))
            .OfType<Vec3>().ToList();
        if (points.Count == 0)
            return d;
        foreach (var p in points)
            d = EnsureNode(d, p).Doc;
        return SplitAtNodes(d, CrossingTolerance).Doc; // a ponta que toca a barra pode estar a até 1 mm do eixo dela
    }

    /// <summary>
    /// Divide as barras de pórtico nos nós que caem sobre elas: cargas repartidas, camada herdada e os trechos dentro da
    /// peça a que a barra pertencia. Devolve também os trechos de cada barra dividida.
    /// </summary>
    internal static (ModelDocument Doc, IReadOnlyDictionary<int, IReadOnlyList<Member>> Parts) SplitAtNodes(ModelDocument d, double tolerance)
    {
        var model = ModelBridge.ToModel(d);
        var pieces = PanelMesher.SplitMembersAtNodes(model, tolerance);
        var layers = d.LayerAssignments.ToBuilder();
        foreach (var (id, parts) in pieces)
        {
            if (d.LayerAssignments.TryGetValue((LayerTarget.Member, id), out var layer))
                foreach (var part in parts.Where(x => x.Id != id))
                    layers[(LayerTarget.Member, part.Id)] = layer;
        }

        if (pieces.Count == 0)
            return (d, pieces);

        // O que era da barra inteira vale para cada trecho; o que fica num nó passa ao trecho que chega a ele.
        IReadOnlyList<int> All(IReadOnlyList<int> ids) => ids.SelectMany(id => pieces.TryGetValue(id, out var parts) ? parts.Select(x => x.Id) : [id]).ToList();
        Func<int, int> At(int node) => id => pieces.TryGetValue(id, out var parts) && model.FindNode(node) is { } at
            && parts.FirstOrDefault(x => ModelEdits.Passes(x, at)) is { } part ? part.Id : id;
        IEnumerable<T> Each<T>(T item, int member, Func<int, T> copy) =>
            pieces.TryGetValue(member, out var parts) ? parts.Select(x => x.Id == member ? item : copy(x.Id)) : [item];
        return (d with
        {
            Pieces = d.Pieces.Select(p => p with { Members = All(p.Members) }).ToImmutableList(),
            MemberGroups = d.MemberGroups.Select(g => g with { Members = All(g.Members) }).ToImmutableList(),
            DeflectionGroups = d.DeflectionGroups.Select(g => g with { Members = All(g.Members) }).ToImmutableList(),
            // Pano restrito a algumas barras: os trechos também recebem (senão a carga não acha barra).
            LoadPanels = d.LoadPanels.ToImmutableSortedDictionary(p => p.Key, p => p.Value.Members is { } ms ? p.Value with { Members = All(ms) } : p.Value),
            Reinforcements = d.Reinforcements.SelectMany(r => Each(r, r.Member, id => r with { Member = id })).ToImmutableList(),
            TimberBuiltUps = d.TimberBuiltUps.SelectMany(t => Each(t, t.Member, id => t with { Member = id })).ToImmutableList(),
            Connections = d.Connections.Select(c => c.WithMembers(At(c.Node))).ToImmutableList(),
            TimberJoints = d.TimberJoints.Select(j => j with { Members = j.Members.Select(At(j.Node)).ToList() }).ToImmutableList(),
            Nodes = model.Nodes.ToImmutableSortedDictionary(n => n.Id, n => n),
            Members = model.Members.ToImmutableSortedDictionary(m => m.Id, m => m),
            LoadCases = d.LoadCases.Select((c, i) => c with { Loads = ModelBridge.LoadsOf(model.LoadCases[i]) }).ToImmutableList(),
            LayerAssignments = layers.ToImmutable(),
        }, pieces);
    }

    /// <summary>
    /// Ponto onde os segmentos p1–p2 e q1–q2 se encontram (eixos a menos de <see cref="CrossingTolerance"/>), quando ele
    /// fica fora das pontas de pelo menos um deles; nulo se são paralelos, não se tocam ou só se tocam nas pontas.
    /// </summary>
    public static Vec3? Crossing(Vec3 p1, Vec3 p2, Vec3 q1, Vec3 q2)
    {
        var (u, v, w) = (p2 - p1, q2 - q1, p1 - q1);
        double a = Vec3.Dot(u, u), b = Vec3.Dot(u, v), c = Vec3.Dot(v, v), dd = Vec3.Dot(u, w), e = Vec3.Dot(v, w);
        var den = a * c - b * b;
        if (a < 1e-12 || c < 1e-12 || den <= 1e-9 * a * c)
            return null; // paralelas
        var s = (b * e - c * dd) / den;
        var t = (a * e - b * dd) / den;
        var (lu, lv) = (Math.Sqrt(a), Math.Sqrt(c));
        if (s * lu < -CrossingTolerance || (1 - s) * lu < -CrossingTolerance || t * lv < -CrossingTolerance || (1 - t) * lv < -CrossingTolerance)
            return null;
        var x = p1 + u * Math.Clamp(s, 0, 1);
        if ((x - (q1 + v * Math.Clamp(t, 0, 1))).Length > CrossingTolerance)
            return null;
        bool Inside(double k, double l) => k * l > CrossingTolerance && (1 - k) * l > CrossingTolerance;
        return (Inside(s, lu), Inside(t, lv)) switch
        {
            (true, true) => new Vec3(Round(x.X), Round(x.Y), Round(x.Z)),
            // Encontro na ponta de uma delas: o nó é a própria ponta. Um ponto a 0,1 mm dela criava um toco desse tamanho, e o
            // galpão de uma água com pilaretes saía "mecanismo".
            (false, true) => s < 0.5 ? p1 : p2,
            (true, false) => t < 0.5 ? q1 : q2,
            _ => null,
        };
    }

    private static Vec3 P(Node n) => new(n.X, n.Y, n.Z);

    /// <summary>Põe (ou troca, ou tira) o apoio dos nós.</summary>
    public static EditCommand SetSupports(IReadOnlyCollection<int> nodeIds, SupportType type) =>
        new("edit.setSupports", d =>
        {
            var supports = d.Supports;
            foreach (var id in nodeIds.Where(d.Nodes.ContainsKey))
            {
                var n = d.Nodes[id];
                supports = type == SupportType.None
                    ? supports.Remove(id)
                    : supports.SetItem(id, new Support(n, SupportPresets.Of(type).Fixes) { Axes = d.Supports.GetValueOrDefault(id)?.Axes });
            }

            return supports == d.Supports ? d : d with { Supports = supports };
        }, nodeIds.Count);

    /// <summary>
    /// Apoio com cada grau de liberdade escolhido (Dx, Dy, Dz, Rx, Ry, Rz): livre, fixo ou elástico. Mola positiva
    /// numa direção livre é apoio elástico (kN/m ou kN·m/rad); fixo ignora a mola. Tudo livre e sem mola tira o apoio.
    /// </summary>
    public static EditCommand SetSupportsCustom(IReadOnlyCollection<int> nodeIds, IReadOnlyList<bool> fixes, IReadOnlyList<double> springs) =>
        new("edit.setSupports", d =>
        {
            if (fixes.Count != 6 || springs.Count != 6)
                throw new ArgumentException("Apoio pede seis restrições e seis molas.");
            var k = springs.Select((v, i) => fixes[i] ? 0.0 : Math.Max(0, v)).ToArray();
            var none = fixes.All(f => !f) && k.All(v => v == 0);
            var supports = d.Supports;
            foreach (var id in nodeIds.Where(d.Nodes.ContainsKey))
                supports = none ? supports.Remove(id)
                    : supports.SetItem(id, new Support(d.Nodes[id], fixes.ToArray(), k) { Axes = d.Supports.GetValueOrDefault(id)?.Axes });
            return supports == d.Supports ? d : d with { Supports = supports };
        }, nodeIds.Count);

    /// <summary>
    /// Inclina os apoios no plano XZ (5.4d): x' a <paramref name="degrees"/> do X global, medido de X para Z
    /// (<see cref="Support.AxesInclinedInPlaneXZ"/>); zero volta aos eixos globais. As restrições e as molas ficam.
    /// </summary>
    public static EditCommand SetSupportAngle(IReadOnlyCollection<int> nodeIds, double degrees) =>
        new("edit.setSupportAngle", d =>
        {
            var supports = d.Supports;
            foreach (var id in nodeIds.Where(d.Supports.ContainsKey))
            {
                var s = d.Supports[id];
                supports = supports.SetItem(id, new Support(s.Node, s.Fixes, s.Springs)
                {
                    Axes = degrees == 0 ? null : Support.AxesInclinedInPlaneXZ(degrees * Math.PI / 180),
                });
            }

            return d with { Supports = supports };
        }, nodeIds.Count);

    /// <summary>Ângulo do apoio no plano XZ, em graus (zero nos eixos globais); nulo quando os eixos são outros.</summary>
    public static double? SupportAngle(Support s)
    {
        if (s.Axes is not { } a)
            return 0;
        var angle = Math.Atan2(a[0, 2], a[0, 0]);
        var expected = Support.AxesInclinedInPlaneXZ(angle);
        for (var i = 0; i < 3; i++)
        for (var j = 0; j < 3; j++)
        {
            if (Math.Abs(expected[i, j] - a[i, j]) > 1e-9)
                return null;
        }

        return angle * 180 / Math.PI;
    }

    /// <summary>Acrescenta a carga descrita pela janela visual em cada barra, no caso indicado.</summary>
    public static EditCommand AddMemberLoads(int caseKey, IReadOnlyCollection<int> memberIds, MemberLoadSpec spec) =>
        new("edit.addMemberLoads", d =>
        {
            var loads = memberIds.Where(d.Members.ContainsKey).Select(id => d.Members[id])
                .Where(m => spec.Check(m.Length) is null).Select(spec.Build).ToList();
            return AddLoads(d, caseKey, loads);
        }, memberIds.Count);

    /// <summary>Acrescenta uma carga nodal (kN) em cada nó, no caso indicado.</summary>
    public static EditCommand AddNodalLoads(int caseKey, IReadOnlyCollection<int> nodeIds, double fx, double fy, double fz) =>
        new("edit.addNodalLoads", d =>
        {
            if (fx == 0 && fy == 0 && fz == 0)
                return d;
            var loads = nodeIds.Where(d.Nodes.ContainsKey).Select(id => (object)new NodalLoad(d.Nodes[id], fx, fy, fz)).ToList();
            return AddLoads(d, caseKey, loads);
        }, nodeIds.Count);

    /// <summary>Acrescenta uma carga uniforme (kN/m) em cada barra, no caso indicado.</summary>
    public static EditCommand AddMemberLoads(int caseKey, IReadOnlyCollection<int> memberIds, LoadDirection direction, double value) =>
        new("edit.addMemberLoads", d =>
        {
            if (value == 0)
                return d;
            var loads = memberIds.Where(d.Members.ContainsKey).Select(id => (object)new MemberUniformLoad(d.Members[id], direction, value)).ToList();
            return AddLoads(d, caseKey, loads);
        }, memberIds.Count);

    private static ModelDocument AddLoads(ModelDocument d, int caseKey, IReadOnlyList<object> loads)
    {
        var i = d.LoadCases.FindIndex(c => c.Key == caseKey);
        if (i < 0 || loads.Count == 0)
            return d;
        var c = d.LoadCases[i];
        return d with { LoadCases = d.LoadCases.SetItem(i, c with { Loads = c.Loads.AddRange(loads) }) };
    }

    /// <summary>Nós que a seleção move ou copia: os selecionados, as pontas das barras e os nós das cascas selecionadas.</summary>
    public static ImmutableSortedSet<int> NodesOf(ModelDocument d, SelectionSet selection) =>
        selection.Nodes.Where(d.Nodes.ContainsKey)
            .Concat(selection.Members.Where(d.Members.ContainsKey).SelectMany(id => new[] { d.Members[id].Start.Id, d.Members[id].End.Id }))
            .Concat(selection.Shells.Where(d.Shells.ContainsKey).SelectMany(id => d.Shells[id].Nodes.Select(n => n.Id)))
            .ToImmutableSortedSet();

    /// <summary>
    /// Move a seleção (os nós dela e as pontas das barras) por um vetor. Um nó movido que cai sobre outro que ficou
    /// parado se funde nele (<see cref="MergeMovedNodes"/>).
    /// </summary>
    public static EditCommand Move(SelectionSet selection, Vec3 delta) =>
        new("edit.move", d =>
        {
            var ids = NodesOf(d, selection);
            if ((ids.IsEmpty && !HasSurfaces(d, selection)) || delta.Length == 0)
                return d;
            d = MoveStairs(MoveSurfaces(d, selection, delta), selection, p => p + delta);
            var nodes = d.Nodes;
            foreach (var id in ids)
            {
                var n = d.Nodes[id];
                nodes = nodes.SetItem(id, new Node(id, Exact(n.X + delta.X), Exact(n.Y + delta.Y), Exact(n.Z + delta.Z)));
            }

            return MergeMovedNodes(SurfacesFollowNodes(d, d with { Nodes = nodes }, selection), ids);
        }, selection.Count);

    /// <summary>Copia a seleção uma vez, deslocada pelo vetor.</summary>
    public static EditCommand Copy(SelectionSet selection, Vec3 delta) =>
        new("edit.copy", d => CopyCore(d, selection, 1, (p, k) => p + delta * k), selection.Count);

    /// <summary>Matriz linear: <paramref name="count"/> cópias, cada uma deslocada mais um vetor.</summary>
    public static EditCommand Array(SelectionSet selection, Vec3 delta, int count) =>
        new("edit.array", d => CopyCore(d, selection, Math.Max(count, 0), (p, k) => p + delta * k), count, selection.Count);

    /// <summary>
    /// Espelha a seleção, mantendo o original, em relação ao plano que passa por <paramref name="point"/> com a normal
    /// <paramref name="normal"/>.
    /// </summary>
    public static EditCommand Mirror(SelectionSet selection, Vec3 point, Vec3 normal) =>
        new("edit.mirror", d =>
        {
            var n = normal.Normalized();
            if (n.Length == 0)
                return d;
            return CopyCore(d, selection, 1, (p, _) => p - n * (2 * Vec3.Dot(p - point, n)));
        }, selection.Count);

    /// <summary>
    /// Cópias da seleção pela transformação (índice da cópia de 1 a <paramref name="count"/>). Os nós de destino que
    /// coincidem com nós existentes são reaproveitados. Vêm junto os apoios dos nós copiados (onde o destino ainda não
    /// tem apoio) e, no mesmo caso de carga, as cargas nodais dos nós copiados e as cargas das barras copiadas.
    /// </summary>
    private static ModelDocument CopyCore(ModelDocument d, SelectionSet selection, int count, Func<Vec3, int, Vec3> transform)
    {
        var nodeIds = NodesOf(d, selection);
        var memberIds = selection.Members.Where(d.Members.ContainsKey).ToList();
        if ((nodeIds.IsEmpty && !HasSurfaces(d, selection)) || count == 0)
            return d;

        var result = d;
        for (var k = 1; k <= count; k++)
        {
            var mirror = IsMirror(v => transform(v, k) - transform(Vec3.Zero, k));
            var map = new Dictionary<int, Node>();
            foreach (var id in nodeIds)
            {
                var src = d.Nodes[id];
                var at = transform(new Vec3(src.X, src.Y, src.Z), k);
                var (next, node) = NodeAt(result, at) is { } there ? (result, there) : AddNode(result, Exact(at.X), Exact(at.Y), Exact(at.Z));
                result = next;
                map[id] = node;
                if (d.Supports.TryGetValue(id, out var sup) && !result.Supports.ContainsKey(node.Id))
                    result = result with { Supports = result.Supports.Add(node.Id, Turned(sup.With(node), v => transform(v, k) - transform(Vec3.Zero, k))) };
            }

            // Barras que já ligam os nós de destino e o próximo número: vistos uma vez, e não a cada barra copiada.
            var memberMap = new Dictionary<int, Member>();
            // Pavimento copiado para outro pé-direito: o pilar estica, e as cargas e os furos dele vão na mesma proporção.
            var ratio = new Dictionary<int, double>();
            var members = result.Members.ToBuilder();
            var joined = members.Values.Select(x => Pair(x.Start.Id, x.End.Id)).ToHashSet();
            var nid = result.NextMemberId;
            foreach (var id in memberIds)
            {
                var m = d.Members[id];
                var a = map[m.Start.Id];
                var b = map[m.End.Id];
                if (a.Id == b.Id || !joined.Add(Pair(a.Id, b.Id)))
                    continue;
                var copy = Oriented(m, m.With(start: a, end: b, id: nid), v => transform(v, k) - transform(Vec3.Zero, k));
                var (l0, l1) = ((P(d.Nodes[m.End.Id]) - P(d.Nodes[m.Start.Id])).Length, copy.Length);
                if (l0 > 0 && Math.Abs(l1 - l0) > 1e-9)
                    copy = Stretched(copy, ratio[id] = l1 / l0);
                members.Add(nid++, copy);
                memberMap[id] = copy;
            }

            result = result with { Members = members.ToImmutable() };

            result = result with
            {
                LoadCases = result.LoadCases.Select(c =>
                {
                    var original = d.LoadCases.FirstOrDefault(o => o.Key == c.Key);
                    if (original is null)
                        return c;
                    var extra = original.Loads.Select(l => Retarget(Stretched(l, m => ratio.GetValueOrDefault(m.Id, 1)), map, memberMap, selection, mirror)).Where(l => l is not null).Cast<object>().ToList();
                    return extra.Count == 0 ? c : c with { Loads = c.Loads.AddRange(extra) };
                }).ToImmutableList(),
            };
            // A barra copiada leva a camada, a armadura e a peça composta de madeira (o que é dela, fora do registro da barra).
            var layers = result.LayerAssignments.ToBuilder();
            foreach (var (from, to) in memberMap)
            {
                if (d.LayerAssignments.TryGetValue((LayerTarget.Member, from), out var layer))
                    layers[(LayerTarget.Member, to.Id)] = layer;
            }

            result = result with
            {
                LayerAssignments = layers.ToImmutable(),
                Reinforcements = result.Reinforcements.AddRange(d.Reinforcements
                    .Where(r => memberMap.ContainsKey(r.Member)).Select(r => r with { Member = memberMap[r.Member].Id })),
                TimberBuiltUps = result.TimberBuiltUps.AddRange(d.TimberBuiltUps
                    .Where(t => memberMap.ContainsKey(t.Member)).Select(t => t with { Member = memberMap[t.Member].Id })),
            };
            result = CopyAttached(d, result, map, memberMap, v => transform(v, k) - transform(Vec3.Zero, k));
            result = CopySurfaces(d, result, selection, k, transform, map, memberMap);
            var index = k;
            result = CopyStairs(d, result, selection, p => transform(p, index));
        }

        return result;
    }

    private static (int, int) Pair(int a, int b) => a < b ? (a, b) : (b, a);

    /// <summary>
    /// A carga apontada para a cópia, se for de um nó selecionado ou de uma barra copiada. Carga em eixo global fica como
    /// está (a gravidade, o vento do caso). Na barra espelhada o y local se inverte: a força em y e os momentos em torno
    /// de x e de z trocam de sinal, senão a cópia seria carregada do outro lado.
    /// </summary>
    private static object? Retarget(object load, IReadOnlyDictionary<int, Node> nodes, IReadOnlyDictionary<int, Member> members, SelectionSet selection, bool mirror)
    {
        Member? M(Member m) => members.GetValueOrDefault(m.Id);
        double F(LoadDirection d) => mirror && d == LoadDirection.LocalY ? -1 : 1;
        double T(LoadDirection d) => mirror && d is (LoadDirection.LocalX or LoadDirection.LocalZ) ? -1 : 1;
        return load switch
        {
            NodalLoad l when selection.Nodes.Contains(l.Node.Id) && nodes.TryGetValue(l.Node.Id, out var n) => l with { Node = n },
            MemberUniformLoad l when M(l.Member) is { } m => l with { Member = m, Value = l.Value * F(l.Direction) },
            MemberDistributedLoad l when M(l.Member) is { } m => l with { Member = m, StartValue = l.StartValue * F(l.Direction), EndValue = l.EndValue * F(l.Direction) },
            MemberPointLoad l when M(l.Member) is { } m => l with { Member = m, Value = l.Value * F(l.Direction) },
            MemberPointMoment l when M(l.Member) is { } m => l with { Member = m, Value = l.Value * T(l.Direction) },
            MemberDistributedMoment l when M(l.Member) is { } m => l with { Member = m, StartValue = l.StartValue * T(l.Direction), EndValue = l.EndValue * T(l.Direction) },
            MemberTemperatureLoad l when M(l.Member) is { } m => l with { Member = m, GradientY = mirror ? -l.GradientY : l.GradientY },
            MemberElongation l when M(l.Member) is { } m => l with { Member = m },
            _ => null,
        };
    }
}
