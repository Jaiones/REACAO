using Reacao.Codes.Concrete;
using Reacao.Core.Model;
using Reacao.Editor.Results;
using Xunit;

namespace Reacao.Editor.Tests;

/// <summary>
/// Vibração do piso (NBR 6118:2023, 23.3). Laje quadrada de 6 m apoiada nas quatro bordas, C25 com E = 28 GPa e massa de
/// 1 + 0,6·5 = 4 kN/m² além do peso próprio: frequências da Tabela 5, p. 9, de Cordeiro e Alva, "Análise de vibrações em pisos"
/// (UFU, repositorio.ufu.br/handle/123456789/41495), por elementos finitos. A solução fechada, (π/a²)·√(D·g/q), dá 8,23 Hz com 14 cm.
/// </summary>
public sealed class SlabVibrationTests
{
    private const double A = 6;

    private static StructuralModel Floor(double h, int panels, double critical, bool frequent = true)
    {
        var m = new StructuralModel();
        var c25 = new Material("C25", 28e6, 25, 28e6 / 2.4) { Kind = MaterialKind.CastInPlaceConcrete };
        m.SetDesignCriterion(new DesignCriterion("Concreto", MaterialKind.CastInPlaceConcrete, new MemberDesign { Role = MemberRole.Beam })
        { Options = new Dictionary<string, string> { [ConcreteCriteriaKeys.FloorFrequency] = critical.ToString(System.Globalization.CultureInfo.InvariantCulture) } });
        var (g, q) = (new LoadCase("G"), new LoadCase("Q"));
        var id = 1;
        var nodes = new Dictionary<(double, double), Node>();
        for (var p = 0; p < panels; p++)
        {
            var x0 = p * A;
            m.SetPlate(new Plate(p + 1, [new(x0, 0, 0), new(x0 + A, 0, 0), new(x0 + A, A, 0), new(x0, A, 0)], h, c25, 0.5) { Name = $"L{p + 1}", LocalAxisX = new Vector3(1, 0, 0) });
            g.Add(new PlatePressure(p + 1, -(25 * h + 1)));
            q.Add(new PlatePressure(p + 1, -5));
            for (var i = 0; i <= 12; i++)
                foreach (var (x, y) in new[] { (x0 + i * 0.5, 0.0), (x0 + i * 0.5, A), (x0, i * 0.5), (x0 + A, i * 0.5) })
                    if (!nodes.ContainsKey((x, y)))
                    {
                        nodes[(x, y)] = m.AddNode(id++, x, y, 0);
                        m.AddSupport(new Support(nodes[(x, y)], [true, true, true, false, false, false]));
                    }
        }

        var post = m.AddNode(1000, 0, 0, -1); // o cálculo recusa modelo sem barras
        m.AddSupport(new Support(post, [true, true, true, false, false, false]));
        m.AddMember(new Member(1000, post, nodes[(0, 0)], new Section("fio", 1e-4, 1e-10, 1e-10, 1e-10), c25));
        m.AddLoadCase(g);
        m.AddLoadCase(q);
        m.AddCombination("ELU", (g, 1.4), (q, 1.4));
        m.AddCombination(new LoadCombination("QP", [(g, 1), (q, 0.4)]) { Kind = CombinationKind.ServiceQuasiPermanent });
        if (frequent)
            m.AddCombination(new LoadCombination("FR", [(g, 1), (q, 0.6)]) { Kind = CombinationKind.ServiceFrequent });
        return m;
    }

    private static IReadOnlyList<SlabFrequencyRow> Rows(StructuralModel m)
    {
        var set = SlabChecksTests.Run(m);
        return SlabChecks.Vibration(m, SlabChecks.Serviceability(m, set), SlabChecks.Ribbed(m, set), set, TestContext.Current.CancellationToken);
    }

    [Theory]
    [InlineData(0.14, 8.180)]
    [InlineData(0.18, 11.154)]
    public void Simply_supported_slab_matches_the_published_frequencies(double h, double expected)
    {
        var row = Assert.Single(Rows(Floor(h, 1, 8)));
        Assert.Null(row.Error);
        TestContext.Current.TestOutputHelper!.WriteLine($"f = {row.Frequency}");
        Assert.Equal(expected, row.Frequency, 0.02 * expected);
        Assert.Equal(expected > 9.6, row.Ok); // academia: 1,2 × 8 Hz
    }

    [Fact]
    public void Continuous_panels_swing_in_opposite_ways_and_gain_nothing_from_the_continuity()
    {
        // Dois painéis iguais: no primeiro modo um sobe e o outro desce, e o apoio do meio gira como rótula.
        var rows = Rows(Floor(0.16, 2, 8));
        Assert.Equal(2, rows.Count);
        Assert.All(rows, r => Assert.Equal(9.656, r.Frequency, 0.2));
    }

    [Fact]
    public void Without_the_criterion_there_is_no_row_and_without_the_frequent_combination_it_does_not_pass()
    {
        var m = Floor(0.16, 1, 8, frequent: false);
        var row = Assert.Single(Rows(m));
        Assert.True(!row.Ok && row.Error!.Contains("frequente"));
        m.SetDesignCriterion(m.DesignCriteria.Single() with { Options = new Dictionary<string, string>() });
        Assert.Empty(Rows(m));
    }
}
