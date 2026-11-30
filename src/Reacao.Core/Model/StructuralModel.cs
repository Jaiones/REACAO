using Reacao.Core.Validation;

namespace Reacao.Core.Model;

/// <summary>
/// Modelo estrutural plano: nós, barras, apoios e casos de carga.
/// </summary>
public sealed class StructuralModel
{
    private readonly Dictionary<int, Node> _nodes = new();
    private readonly Dictionary<int, Member> _members = new();
    private readonly Dictionary<int, Support> _supports = new();
    private readonly List<LoadCase> _loadCases = new();

    public IReadOnlyCollection<Node> Nodes => _nodes.Values;
    public IReadOnlyCollection<Member> Members => _members.Values;
    public IReadOnlyCollection<Support> Supports => _supports.Values;
    public IReadOnlyList<LoadCase> LoadCases => _loadCases;

    public Node AddNode(int id, double x, double y)
    {
        if (_nodes.ContainsKey(id))
        {
            throw new ArgumentException($"Já existe um nó com id {id}.", nameof(id));
        }

        var node = new Node(id, x, y);
        _nodes.Add(id, node);
        return node;
    }

    public Member AddMember(Member member)
    {
        if (_members.ContainsKey(member.Id))
        {
            throw new ArgumentException($"Já existe uma barra com id {member.Id}.", nameof(member));
        }

        EnsureNodeBelongs(member.Start);
        EnsureNodeBelongs(member.End);
        _members.Add(member.Id, member);
        return member;
    }

    public Support AddSupport(Support support)
    {
        EnsureNodeBelongs(support.Node);
        if (_supports.ContainsKey(support.Node.Id))
        {
            throw new ArgumentException($"O nó {support.Node.Id} já tem apoio.", nameof(support));
        }

        _supports.Add(support.Node.Id, support);
        return support;
    }

    public LoadCase AddLoadCase(LoadCase loadCase)
    {
        _loadCases.Add(loadCase);
        return loadCase;
    }

    public Node GetNode(int id) => _nodes[id];

    public Member GetMember(int id) => _members[id];

    public Support? GetSupport(int nodeId) => _supports.TryGetValue(nodeId, out var s) ? s : null;

    /// <summary>Verifica a consistência do modelo antes do cálculo.</summary>
    public IReadOnlyList<ModelIssue> Validate() => ModelValidator.Validate(this);

    private void EnsureNodeBelongs(Node node)
    {
        if (!_nodes.TryGetValue(node.Id, out var existing) || !ReferenceEquals(existing, node))
        {
            throw new ArgumentException($"O nó {node.Id} não pertence a este modelo.", nameof(node));
        }
    }
}
