using Reacao.Codes.Nbr;
using Reacao.Core.Model;
using Reacao.Solver;
using Xunit;

namespace Reacao.Editor.Tests;

/// <summary>
/// Pontes rolantes sorteadas sobre vigas de rolamento biapoiadas: a envoltória das posições geradas, calculada pelo programa,
/// contra a varredura da ponte de 1 em 1 cm feita por fora com a estática da viga biapoiada (momento, cortante junto ao apoio
/// e reação do apoio).
/// </summary>
public sealed class CranePropertyTests
{
    private static readonly int Seeds = int.TryParse(Environment.GetEnvironmentVariable("REACAO_SEMENTES"), out var n) ? n : 40;

    private static double Between(Random r, double a, double b) => Math.Round(a + (b - a) * r.NextDouble(), 2);

    [Fact]
    public void Posicoes_criticas_cobrem_a_varredura()
    {
        var errors = Enumerable.Range(1, Seeds).AsParallel().AsOrdered().SelectMany(seed => Run(new Random(seed)).Select(e => $"{seed}: {e}")).ToList();
        Assert.True(errors.Count == 0, $"{errors.Count} erros em {Seeds} casos:\n{string.Join("\n", errors.Take(20))}");
    }

    private static IEnumerable<string> Run(Random r)
    {
        var spans = Enumerable.Repeat(Between(r, 4, 9), r.Next(1, 5)).Select(l => r.Next(4) == 0 ? Between(r, 4, 9) : l).ToArray();
        var length = spans.Sum();
        var offsets = new List<double> { 0 };
        for (var count = r.Next(1, 5); offsets.Count < count;)
            offsets.Add(Math.Round(offsets[^1] + Between(r, 0.8, 4.5), 2));
        while (offsets[^1] > 0.9 * length)
            offsets.RemoveAt(offsets.Count - 1);
        var (wheel, light, impact) = (Between(r, 30, 200), Between(r, 5, 30), 0.25);

        var steel = new Material("aço", 200e6, 0, 77e6);
        var section = new Section("VR", 1e-2, 1e-4, 1e-4, 1e-6);
        var m = new StructuralModel();
        var paths = new List<Member>[2];
        for (var side = 0; side < 2; side++)
        {
            var x = 0.0;
            var nodes = new List<Node> { m.AddNode(100 * side + 1, 0, 10 * side, 0) };
            foreach (var l in spans)
                nodes.Add(m.AddNode(100 * side + nodes.Count + 1, x += l, 10 * side, 0));
            foreach (var n in nodes)
                m.AddSupport(Support.Fixed(n));
            paths[side] = nodes.Zip(nodes.Skip(1)).Select((p, i) => m.AddMember(new Member(100 * side + i + 1, p.First, p.Second, section, steel).WithConnections(EndConnection.Pinned, EndConnection.Pinned))).ToList();
        }

        var group = Nbr6120Crane.AddCriticalPositions(m, paths[0], paths[1], new CraneWheels(offsets, wheel, light, impact));
        var tag = $"vãos {string.Join(" + ", spans)}, rodas {string.Join("; ", offsets)}";

        // O que o programa acha em cada viga do lado A: cortante nas pontas, momento e reação dos apoios.
        var (moment, left, right) = (new double[spans.Length], new double[spans.Length], new double[spans.Length]);
        var reaction = new double[spans.Length + 1];
        foreach (var lc in group.Cases)
        {
            var result = LinearStaticAnalysis.Run(m, lc);
            for (var i = 0; i < spans.Length; i++)
            {
                var at = lc.PointLoads.Where(l => l.Member.Id == i + 1).Select(l => l.Position);
                moment[i] = at.Select(x => Math.Abs(result.InternalForcesAt(i + 1, x).My)).Append(moment[i]).Max();
                left[i] = Math.Max(left[i], Math.Abs(result.InternalForcesAt(i + 1, 0).Vz));
                right[i] = Math.Max(right[i], Math.Abs(result.InternalForcesAt(i + 1, spans[i]).Vz));
            }

            for (var i = 0; i <= spans.Length; i++)
                reaction[i] = Math.Max(reaction[i], result.Reactions.Single(x => x.NodeId == i + 1).Fz);
        }

        // Varredura por fora: cada roda, em cada posição, na viga em que está.
        var (moment0, left0, right0) = (new double[spans.Length], new double[spans.Length], new double[spans.Length]);
        var reaction0 = new double[spans.Length + 1];
        var p = wheel * (1 + impact);
        for (var s = 0.005; s <= length - offsets[^1]; s += 0.01)
        {
            var (start, ra) = (0.0, new double[spans.Length + 1]);
            for (var i = 0; i < spans.Length; i++)
            {
                var l = spans[i];
                var on = offsets.Select(o => s + o - start).Where(x => x > 0 && x < l).ToList();
                var (a, b) = (on.Sum(x => p * (l - x) / l), on.Sum(x => p * x / l));
                left0[i] = Math.Max(left0[i], a);
                right0[i] = Math.Max(right0[i], b);
                foreach (var x in on)
                    moment0[i] = Math.Max(moment0[i], a * x - on.Where(y => y < x).Sum(y => p * (x - y)));
                (ra[i], ra[i + 1]) = (ra[i] + a, ra[i + 1] + b);
                start += l;
            }

            for (var i = 0; i <= spans.Length; i++)
                reaction0[i] = Math.Max(reaction0[i], ra[i]);
        }

        for (var i = 0; i < spans.Length; i++)
        {
            if (moment[i] < 0.99 * moment0[i])
                yield return $"{tag}: momento do vão {i + 1} {moment[i]:0.#}, na varredura {moment0[i]:0.#}";
            if (left[i] < 0.99 * left0[i] || right[i] < 0.99 * right0[i])
                yield return $"{tag}: cortante do vão {i + 1} {left[i]:0.#} e {right[i]:0.#}, na varredura {left0[i]:0.#} e {right0[i]:0.#}";
        }

        for (var i = 0; i <= spans.Length; i++)
            if (reaction[i] < 0.99 * reaction0[i])
                yield return $"{tag}: reação do apoio {i + 1} {reaction[i]:0.#}, na varredura {reaction0[i]:0.#}";
    }
}
