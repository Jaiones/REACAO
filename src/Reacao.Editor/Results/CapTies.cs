using System.Globalization;
using Reacao.Codes.Concrete;
using Reacao.Codes.Concrete.Foundations;
using Reacao.Codes.Design;
using Reacao.Codes;
using Reacao.Core.Model;

namespace Reacao.Editor.Results;

/// <summary>
/// Bloco de uma estaca ou de estacas em linha travado por vigas baldrame do modelo: fora da linha das estacas o bloco não resiste a momento. Com a rotação do apoio
/// liberada nessa direção, o cálculo já leva o momento do pilar à viga, e sobra H·h, da horizontal no topo do bloco até a cabeça das estacas. Ele também vai para a viga
/// (equilíbrio do nó), e a pendência TRAVAMENTO_BALDRAME diz quanto.
/// </summary>
internal static class CapTies
{
    // A mesma folga de PileCap.Reactions: excentricidade que se despreza, m.
    private const double Tolerance = 1e-3;

    /// <summary>Os esforços sem o H·h que vai às vigas, e a pendência com ele; os mesmos esforços quando não há o que levar ou viga que leve.</summary>
    public static (Func<int, IReadOnlyList<FoundationLoad>> Loads, CriteriaIssue? Note) Carry(StructuralModel model, Foundation f, Func<int, IReadOnlyList<FoundationLoad>> loads)
    {
        // shortcut: sob pilar de aço com pilarete a horizontal entra no topo dele; esses blocos ficam como estavam.
        if (f.Kind != FoundationKind.PileCap || f.Columns.Count != 1 || f.Piles is not { Count: > 0 } piles || f.Pedestal(model).Height > 0)
            return (loads, null);
        var free = Across(piles).Select(n => (N: n, Beam: BeamAlong(model, f, n))).ToList();
        if (free.Count == 0 || free.Any(x => x.Beam is null))
            return (loads, null);
        var node = f.Columns[0].Node;
        var all = loads(node);
        // Momento do próprio cálculo fora da linha (apoio engastado): o bloco reprova, e o aviso dele diz o que fazer.
        if (all.Any(l => free.Any(x => Math.Abs(l.Ma * x.N.A + l.Mb * x.N.B) > Tolerance * Math.Abs(l.N))))
            return (loads, null);
        // Quem já cabia na folga fica como estava, sem pendência.
        double Lever(FoundationLoad l, (double A, double B) n) => (l.Ha * n.A + l.Hb * n.B) * f.H;
        if (all.All(l => free.All(x => Math.Abs(l.Ma * x.N.A + l.Mb * x.N.B + Lever(l, x.N)) <= Tolerance * Math.Abs(l.N))))
            return (loads, null);
        var carried = all.Select(l => free.Aggregate(l, (r, x) => (l.Ma * x.N.A + l.Mb * x.N.B + Lever(l, x.N)) is var m ? r with { Ma = r.Ma - m * x.N.A, Mb = r.Mb - m * x.N.B } : r)).ToList();
        var br = CultureInfo.GetCultureInfo("pt-BR");
        var text = string.Join(" ", free.Select(x =>
        {
            var worst = all.Where(l => l.Ultimate).DefaultIfEmpty(all[0]).MaxBy(l => Math.Abs(Lever(l, x.N)))!;
            return string.Create(br, $"Some {Math.Abs(Lever(worst, x.N)):0.0} kN·m, nos dois sentidos, ao momento de cálculo da viga {x.Beam!.Id} na ponta que chega no bloco ({worst.Combination}).");
        }));
        return (n => n == node ? carried : loads(n), new CriteriaIssue(CriteriaIssueKind.Note, "TRAVAMENTO_BALDRAME",
            $"Fora da linha das estacas, quem equilibra a força horizontal vezes a altura do bloco é a viga baldrame, e essa parcela não está no diagrama dela. {text}", new NormReference("ABNT NBR 6118", "2023", "22.7")));
    }

    // Direções (nos eixos a e b) em que as estacas não têm braço: a normal à linha delas; com uma estaca, as duas; nenhuma fora desses casos.
    private static IReadOnlyList<(double A, double B)> Across(IReadOnlyList<FoundationPile> piles)
    {
        if (piles.Count == 1)
            return [(1, 0), (0, 1)];
        var (o, far) = (piles[0], piles.MaxBy(p => Math.Pow(p.X - piles[0].X, 2) + Math.Pow(p.Y - piles[0].Y, 2))!);
        var (dx, dy) = (far.X - o.X, far.Y - o.Y);
        var length = Math.Sqrt(dx * dx + dy * dy);
        return length > 1e-6 && piles.All(p => Math.Abs((p.X - o.X) * dy - (p.Y - o.Y) * dx) / length < 1e-3) ? [(-dy / length, dx / length)] : [];
    }

    // Viga de concreto horizontal, a até 20° da direção, sem rótula no nó do pilar e com a outra ponta em outra peça ou num apoio.
    private static Member? BeamAlong(StructuralModel model, Foundation f, (double A, double B) n)
    {
        var (cos, sin) = (Math.Cos(f.Rotation), Math.Sin(f.Rotation));
        var (x, y) = (n.A * cos - n.B * sin, n.A * sin + n.B * cos);
        return model.Members.Where(m => ConcreteMemberDesigner.IsConcrete(m.Material) && (m.Start.Id == f.Columns[0].Node || m.End.Id == f.Columns[0].Node)
                && Math.Abs(m.End.Z - m.Start.Z) < 0.1 * m.Length && Math.Abs((m.End.X - m.Start.X) * x + (m.End.Y - m.Start.Y) * y) > 0.94 * m.Length && (m.Start.Id == f.Columns[0].Node ? m.ConnectionAtStart : m.ConnectionAtEnd).My > 0
                && (m.Start.Id == f.Columns[0].Node ? m.End.Id : m.Start.Id) is var other && (model.Supports.Any(s => s.Node.Id == other) || model.Members.Any(k => k.Id != m.Id && (k.Start.Id == other || k.End.Id == other))))
            .MaxBy(m => m.Section.InertiaY);
    }
}
