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
    string SectionName, ProfileOutline? Outline);

public sealed record SceneSupport(int NodeId, Vec3 Position, SupportKind Kind);

/// <summary>Casca (3 ou 4 nós) como polígono plano.</summary>
public sealed record SceneShell(int Id, IReadOnlyList<Vec3> Corners);

/// <summary>
/// Geometria do modelo pronta para desenhar, montada a partir do documento. Não depende de câmera nem de tela;
/// a mesma cena serve às vistas na tela e às figuras do memorial (ADR 0020, decisão 2).
/// </summary>
public sealed class SceneModel
{
    private SceneModel(IReadOnlyList<SceneNode> nodes, IReadOnlyList<SceneMember> members, IReadOnlyList<SceneSupport> supports,
        IReadOnlyList<SceneShell> shells)
    {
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

    public SceneNode? Node(int id) => _nodeById.GetValueOrDefault(id);

    public SceneMember? Member(int id) => _memberById.GetValueOrDefault(id);

    public IReadOnlyList<SceneNode> Nodes { get; }

    public IReadOnlyList<SceneMember> Members { get; }

    public IReadOnlyList<SceneSupport> Supports { get; }

    public IReadOnlyList<SceneShell> Shells { get; }

    /// <summary>Caixa envolvente dos nós e barras (vazia sem nada).</summary>
    public Bounds3 Bounds { get; }

    public bool IsEmpty => Nodes.Count == 0;

    /// <summary>Monta a cena; as referências do documento valem pelo número do nó (ver <see cref="ModelDocument"/>).</summary>
    public static SceneModel Build(ModelDocument document, IProfileOutlineSource? outlines = null)
    {
        outlines ??= CatalogOutlineSource.Instance;
        var nodes = document.Nodes.Values.Select(n => new SceneNode(n.Id, new Vec3(n.X, n.Y, n.Z))).ToList();

        var members = new List<SceneMember>(document.Members.Count);
        foreach (var m in document.Members.Values)
        {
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
                m.Section.Name, outlines.Find(m.Section)));
        }

        var supports = new List<SceneSupport>(document.Supports.Count);
        foreach (var (nodeId, s) in document.Supports)
        {
            if (document.Nodes.TryGetValue(nodeId, out var n))
                supports.Add(new SceneSupport(nodeId, new Vec3(n.X, n.Y, n.Z), KindOf(s)));
        }

        var shells = new List<SceneShell>(document.Shells.Count);
        foreach (var sh in document.Shells.Values)
        {
            var corners = sh.Nodes.Select(n => document.Nodes.TryGetValue(n.Id, out var c) ? new Vec3(c.X, c.Y, c.Z) : (Vec3?)null).ToList();
            if (corners.All(c => c is not null))
                shells.Add(new SceneShell(sh.Id, corners.Select(c => c!.Value).ToArray()));
        }

        return new SceneModel(nodes, members, supports, shells);
    }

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
