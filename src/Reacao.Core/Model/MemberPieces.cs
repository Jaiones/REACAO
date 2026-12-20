namespace Reacao.Core.Model;

/// <summary>
/// Peça (ADR 00197): barras de pórtico alinhadas em cadeia que o usuário une para verificar como um elemento só
/// (comprimento de flambagem, Lb e vão da flecha pela peça inteira, como as barras alinhadas do CYPE 3D). A peça é
/// sempre definida à mão (decisão do João); aqui ficam a validação e a ordem das barras.
/// </summary>
public static class MemberPieces
{
    /// <summary>Cosseno mínimo entre os eixos para duas barras contarem como alinhadas.</summary>
    public const double AlignedCosine = 0.99999;

    /// <summary>
    /// As barras na ordem da cadeia, com o comprimento total; ou o motivo de não formarem uma peça: barra inexistente
    /// ou que não é de pórtico, menos de duas barras, eixos não alinhados, barras que não se encadeiam ponta com ponta
    /// (sem ramificação) ou rótula num nó interno.
    /// </summary>
    public static (IReadOnlyList<int>? Members, double Length, string? Problem) Chain(StructuralModel model, IReadOnlyCollection<int> memberIds)
    {
        var members = memberIds.Distinct().Select(id => model.Members.FirstOrDefault(m => m.Id == id)).ToList();
        if (members.Any(m => m is null))
            return (null, 0, "Barra inexistente na peça.");
        if (members.Count < 2)
            return (null, 0, "A peça precisa de pelo menos duas barras.");
        if (members.Any(m => m!.Behavior != MemberBehavior.Frame))
            return (null, 0, "Só barras de pórtico formam peça.");
        var dir = Direction(members[0]!);
        if (members.Any(m => Math.Abs(Dot(dir, Direction(m!))) < AlignedCosine))
            return (null, 0, "As barras da peça precisam estar alinhadas.");

        // Nós por uso: as pontas da peça aparecem uma vez; os internos, duas.
        var uses = members.SelectMany(m => new[] { m!.Start.Id, m.End.Id }).GroupBy(id => id).ToDictionary(g => g.Key, g => g.Count());
        var ends = uses.Where(u => u.Value == 1).Select(u => u.Key).ToList();
        if (ends.Count != 2 || uses.Values.Any(c => c > 2))
            return (null, 0, "As barras da peça precisam se encadear ponta com ponta.");

        var ordered = new List<Member>();
        var node = ends[0];
        var left = members.Select(m => m!).ToList();
        while (left.Count > 0)
        {
            var next = left.FirstOrDefault(m => m.Start.Id == node || m.End.Id == node);
            if (next is null)
                return (null, 0, "As barras da peça precisam se encadear ponta com ponta.");
            if (ordered.Count > 0 && (Connection(ordered[^1], node) != EndConnection.Rigid || Connection(next, node) != EndConnection.Rigid))
                return (null, 0, "A peça não pode ter rótula num nó interno.");
            ordered.Add(next);
            left.Remove(next);
            node = next.Start.Id == node ? next.End.Id : next.Start.Id;
        }

        return (ordered.Select(m => m.Id).ToList(), ordered.Sum(m => m.Length), null);
    }

    private static EndConnection Connection(Member m, int node) => m.Start.Id == node ? m.ConnectionAtStart : m.ConnectionAtEnd;

    private static Vector3 Direction(Member m)
    {
        var axes = m.LocalAxes();
        return new Vector3(axes[0, 0], axes[0, 1], axes[0, 2]);
    }

    private static double Dot(Vector3 a, Vector3 b) => a.X * b.X + a.Y * b.Y + a.Z * b.Z;
}
