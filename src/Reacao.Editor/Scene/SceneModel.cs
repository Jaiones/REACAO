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
    Editing.JointKind JointAtStart = Editing.JointKind.Rigid, Editing.JointKind JointAtEnd = Editing.JointKind.Rigid);

public sealed record SceneSupport(int NodeId, Vec3 Position, SupportKind Kind);

/// <summary>Carga nodal do caso mostrado: força resultante em kN (eixos globais).</summary>
public sealed record SceneNodalLoad(int NodeId, Vec3 At, Vec3 Force);

/// <summary>
/// Carga distribuída numa barra do caso mostrado, entre os pontos <see cref="A"/> e <see cref="B"/> do eixo, com
/// direção unitária e valores (kN/m) nas duas pontas, no sentido da direção.
/// </summary>
public sealed record SceneMemberLoad(int MemberId, Vec3 A, Vec3 B, Vec3 Direction, double StartValue, double EndValue);

/// <summary>Força concentrada numa barra do caso mostrado: ponto de aplicação e força (kN, eixos globais).</summary>
public sealed record ScenePointLoad(int MemberId, Vec3 At, Vec3 Force);

/// <summary>Casca (3 ou 4 nós) como polígono plano.</summary>
public sealed record SceneShell(int Id, IReadOnlyList<Vec3> Corners);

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

    public SceneNode? Node(int id) => _nodeById.GetValueOrDefault(id);

    public SceneMember? Member(int id) => _memberById.GetValueOrDefault(id);

    public IReadOnlyList<SceneNode> Nodes { get; }

    public IReadOnlyList<SceneMember> Members { get; }

    public IReadOnlyList<SceneSupport> Supports { get; }

    public IReadOnlyList<SceneShell> Shells { get; }

    /// <summary>Cargas nodais do caso mostrado (vazio se nenhum caso foi pedido).</summary>
    public IReadOnlyList<SceneNodalLoad> NodalLoads { get; }

    /// <summary>Cargas distribuídas em barras do caso mostrado (uniformes e trapezoidais).</summary>
    public IReadOnlyList<SceneMemberLoad> MemberLoads { get; }

    /// <summary>Forças concentradas em barras do caso mostrado.</summary>
    public IReadOnlyList<ScenePointLoad> PointLoads { get; private init; } = [];

    /// <summary>Caixa envolvente dos nós e barras (vazia sem nada).</summary>
    public Bounds3 Bounds { get; }

    public bool IsEmpty => Nodes.Count == 0;

    /// <summary>Monta a cena; as referências do documento valem pelo número do nó (ver <see cref="ModelDocument"/>).</summary>
    public static SceneModel Build(ModelDocument document, IProfileOutlineSource? outlines = null, int? loadCaseKey = null)
    {
        outlines ??= CatalogOutlineSource.Instance;
        // Camadas escondidas: o objeto sai da cena (não aparece, não é apontado e não atrai o cursor).
        bool Hidden(LayerTarget t, int id) => !document.LayerAssignments.IsEmpty && Editing.LayerEdits.IsHidden(document, t, id);
        var nodes = document.Nodes.Values.Where(n => !Hidden(LayerTarget.Node, n.Id))
            .Select(n => new SceneNode(n.Id, new Vec3(n.X, n.Y, n.Z))).ToList();

        var colors = new Dictionary<int, uint>();
        var members = new List<SceneMember>(document.Members.Count);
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
            members.Add(new SceneMember(m.Id, a.Id, b.Id, new Vec3(sp.X, sp.Y, sp.Z), new Vec3(ep.X, ep.Y, ep.Z),
                new Vec3(axes[1, 0], axes[1, 1], axes[1, 2]), new Vec3(axes[2, 0], axes[2, 1], axes[2, 2]),
                m.Section.Name, outlines.Find(m.Section),
                Editing.Classification.Of(m.ConnectionAtStart), Editing.Classification.Of(m.ConnectionAtEnd)));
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
                            nodal.Add(new SceneNodalLoad(n.Id, new Vec3(n.X, n.Y, n.Z), f));
                        break;
                    case MemberUniformLoad l when byId.TryGetValue(l.Member.Id, out var m):
                        distributed.Add(new SceneMemberLoad(m.Id, m.Start, m.End, DirectionOf(m, l.Direction), l.Value, l.Value));
                        break;
                    case MemberDistributedLoad l when byId.TryGetValue(l.Member.Id, out var m):
                        var length = (m.End - m.Start).Length;
                        var axis = (m.End - m.Start).Normalized();
                        var s0 = Math.Clamp(l.StartPosition, 0, length);
                        var s1 = Math.Clamp(l.EndPosition ?? length, 0, length);
                        distributed.Add(new SceneMemberLoad(m.Id, m.Start + axis * s0, m.Start + axis * s1, DirectionOf(m, l.Direction), l.StartValue, l.EndValue));
                        break;
                    case MemberPointLoad l when byId.TryGetValue(l.Member.Id, out var m) && l.Value != 0:
                        var len = (m.End - m.Start).Length;
                        var at = m.Start + (m.End - m.Start).Normalized() * Math.Clamp(l.Position, 0, len);
                        points.Add(new ScenePointLoad(m.Id, at, DirectionOf(m, l.Direction) * l.Value));
                        break;
                }
            }
        }

        return new SceneModel(nodes, members, supports, shells, nodal, distributed) { GridAxes = document.GridAxes, MemberColors = colors, PointLoads = points };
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
