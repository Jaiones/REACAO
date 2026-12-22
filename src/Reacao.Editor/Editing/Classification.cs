using Reacao.Core.Model;
using Reacao.Editor.Document;

namespace Reacao.Editor.Editing;

/// <summary>Como a extremidade de uma barra se liga ao nó, olhando só a flexão (My e Mz).</summary>
public enum JointKind
{
    /// <summary>Transmite os momentos fletores (engastada no nó).</summary>
    Rigid,

    /// <summary>Libera os momentos fletores (rótula).</summary>
    Pinned,

    /// <summary>Mola à rotação (rigidez finita e positiva), ou uma direção livre e a outra rígida.</summary>
    SemiRigid,
}

/// <summary>Grupo de nós no painel Projeto e na seleção.</summary>
public enum NodeGroup
{
    /// <summary>Todas as barras do nó engastadas nele.</summary>
    Rigid,

    /// <summary>Pelo menos uma barra rotulada no nó (e nenhuma semirrígida).</summary>
    Pinned,

    /// <summary>Pelo menos uma barra com ligação semirrígida no nó.</summary>
    SemiRigid,

    /// <summary>Nó com apoio.</summary>
    Supported,

    /// <summary>Nó sem barra nem casca.</summary>
    Free,
}

/// <summary>
/// Classificação do modelo para o painel Projeto, o desenho das ligações e a seleção por grupo: tipo de ligação de
/// cada ponta de barra, grupos de nós, tipos de apoio e o que está sobre um eixo ou um nível.
/// </summary>
public static class Classification
{
    /// <summary>Tolerância de posição para eixo e nível (1 mm).</summary>
    public const double Tolerance = 1e-3;

    public static JointKind Of(EndConnection c)
    {
        if (double.IsPositiveInfinity(c.My) && double.IsPositiveInfinity(c.Mz))
            return JointKind.Rigid;
        if (c.My == 0 && c.Mz == 0)
            return JointKind.Pinned;
        return JointKind.SemiRigid;
    }

    /// <summary>Ligação da ponta da barra que toca o nó (início ou fim).</summary>
    public static JointKind AtNode(Member m, int nodeId) => Of(m.Start.Id == nodeId ? m.ConnectionAtStart : m.ConnectionAtEnd);

    /// <summary>
    /// Grupo de ligação do nó pelas barras que chegam nele: semirrígido vence rotulado, que vence engastado. Nó sem
    /// barras nem cascas é solto. (O apoio é um grupo à parte: um nó com apoio aparece nos dois.)
    /// </summary>
    public static NodeGroup JointGroup(ModelDocument d, int nodeId) => JointGroups(d).GetValueOrDefault(nodeId, NodeGroup.Free);

    /// <summary>
    /// Grupo de ligação de todos os nós numa passada pelas barras e cascas (o painel Projeto conta os grupos a cada
    /// edição: nó a nó, olhando todas as barras, levava segundos num prédio de milhares de barras).
    /// </summary>
    public static IReadOnlyDictionary<int, NodeGroup> JointGroups(ModelDocument d)
    {
        var groups = new Dictionary<int, NodeGroup>(d.Nodes.Count);
        void Add(int node, JointKind kind)
        {
            var g = kind switch { JointKind.SemiRigid => NodeGroup.SemiRigid, JointKind.Pinned => NodeGroup.Pinned, _ => NodeGroup.Rigid };
            // Semirrígido vence rotulado, que vence engastado (a ordem do enum não serve: Rigid é o primeiro).
            static int Rank(NodeGroup x) => x switch { NodeGroup.SemiRigid => 2, NodeGroup.Pinned => 1, _ => 0 };
            groups[node] = groups.TryGetValue(node, out var old) && Rank(old) >= Rank(g) ? old : g;
        }

        foreach (var m in d.Members.Values)
        {
            Add(m.Start.Id, Of(m.ConnectionAtStart));
            Add(m.End.Id, Of(m.ConnectionAtEnd));
        }

        foreach (var s in d.Shells.Values)
            foreach (var n in s.Nodes)
                groups.TryAdd(n.Id, NodeGroup.Rigid);
        foreach (var id in d.Nodes.Keys)
            groups.TryAdd(id, NodeGroup.Free);
        return groups;
    }

    /// <summary>Nós de um grupo.</summary>
    public static IReadOnlyList<int> Nodes(ModelDocument d, NodeGroup group)
    {
        if (group == NodeGroup.Supported)
            return d.Supports.Keys.ToList();
        var groups = JointGroups(d);
        return d.Nodes.Keys.Where(id => groups[id] == group).ToList();
    }

    /// <summary>
    /// Tipo de apoio pelas restrições, na lista das ferramentas; nulo para molas ou combinações fora da lista (o painel
    /// mostra como "outros").
    /// </summary>
    public static SupportType? SupportKind(Support s)
    {
        var f = s.Fixes;
        if (s.Springs.Any(k => k != 0) || s.Axes is not null)
            return null;
        foreach (var t in SupportPresets.All)
        {
            if (t.Fixes.SequenceEqual(f))
                return t.Type;
        }

        return null;
    }

    /// <summary>Nós e barras sobre o eixo (em planta, reta infinita; barras com as duas pontas nele).</summary>
    public static SelectionSet OnAxis(ModelDocument d, GridAxis axis)
    {
        double dx = axis.EndX - axis.StartX, dy = axis.EndY - axis.StartY;
        var len = Math.Sqrt(dx * dx + dy * dy);
        if (len < Tolerance)
            return SelectionSet.Empty;
        bool On(Node n) => Math.Abs((n.X - axis.StartX) * dy - (n.Y - axis.StartY) * dx) / len <= Tolerance;
        return Pick(d, On);
    }

    /// <summary>Nós e barras na cota do nível (barras com as duas pontas nela).</summary>
    public static SelectionSet OnLevel(ModelDocument d, Level level) => Pick(d, n => Math.Abs(n.Z - level.Elevation) <= Tolerance);

    private static SelectionSet Pick(ModelDocument d, Func<Node, bool> on)
    {
        var nodes = d.Nodes.Values.Where(on).Select(n => n.Id).ToHashSet();
        var members = d.Members.Values.Where(m => nodes.Contains(m.Start.Id) && nodes.Contains(m.End.Id)).Select(m => m.Id);
        return SelectionSet.Of(nodes: nodes, members: members);
    }
}

/// <summary>Apoio pronto da lista visual: tipo, restrições (Dx, Dy, Dz, Rx, Ry, Rz) e o ícone.</summary>
public sealed record SupportPreset(SupportType Type, bool[] Fixes, string Icon);

/// <summary>Apoios prontos, na ordem dos botões da janela de apoio (como a lista do CYPE 3D).</summary>
public static class SupportPresets
{
    public static IReadOnlyList<SupportPreset> All { get; } =
    [
        new(SupportType.Fixed, [true, true, true, true, true, true], "supFixed"),
        new(SupportType.Pinned, [true, true, true, false, false, false], "supPinned"),
        new(SupportType.RollerZ, [false, false, true, false, false, false], "supRollerZ"),
        new(SupportType.RollerX, [false, true, true, false, false, false], "supRollerX"),
        new(SupportType.RollerY, [true, false, true, false, false, false], "supRollerY"),
        new(SupportType.FixedSlidingX, [false, true, true, true, true, true], "supSlideX"),
        new(SupportType.FixedSlidingY, [true, false, true, true, true, true], "supSlideY"),
        new(SupportType.FixedSlidingZ, [true, true, false, true, true, true], "supSlideZ"),
        new(SupportType.PinnedRz, [true, true, true, false, false, true], "supPinnedRz"),
    ];

    public static SupportPreset Of(SupportType t) => All.First(p => p.Type == t);
}
