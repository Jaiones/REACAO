using Reacao.Core.Model;
using Reacao.Editor.Results;
using Xunit;

namespace Reacao.Editor.Tests;

// Sobreposição em planta das fundações gravadas (achado do teste do "Gerar sapatas", 26/12).
public sealed class FoundationOverlapTests
{
    private static StructuralModel Two(double distance, double rotation = 0)
    {
        var m = new StructuralModel();
        m.AddNode(1, 0, 0, 0);
        m.AddNode(2, distance, 0, 0);
        m.Foundations =
        [
            new Foundation(1, FoundationKind.Footing, [new FoundationColumn(1, 0.3, 0.3)], 2.0, 1.5, 0.5, 0.05, 25_000),
            new Foundation(2, FoundationKind.Footing, [new FoundationColumn(2, 0.3, 0.3)], 2.0, 1.5, 0.5, 0.05, 25_000) { Rotation = rotation },
        ];
        return m;
    }

    [Theory]
    [InlineData(1.93, 0, 0.07)]           // lados a (2,0 m) alinhados: 2,0 − 1,93 = 7 cm
    [InlineData(2.0, 0, 0)]               // encostadas: não conta
    [InlineData(1.70, Math.PI / 2, 0.05)] // a segunda girada 90°: meia largura 0,75 + meia a 1,0 = 1,75 − 1,70
    public void Footings_that_invade_each_other_in_plan_are_reported(double distance, double rotation, double depth)
    {
        var overlaps = FoundationChecks.Overlaps(Two(distance, rotation));
        if (depth == 0)
        {
            Assert.Empty(overlaps);
            return;
        }

        var o = Assert.Single(overlaps);
        Assert.Equal((1, 2), (o.A, o.B));
        Assert.Equal(depth, o.Depth, 9);
    }

    // ABNT NBR 6122:2019, 7.7.4: tg α = distância livre entre os bordos sobre o desnível das bases; 60° em solo pouco resistente.
    [Theory]
    [InlineData(2.80, 0, 0.80)]             // 2,80 − 2,0; α = atan(0,8/0,5) = 58°
    [InlineData(2.90, 0, null)]             // 0,90 > 0,5·√3 = 0,866
    [InlineData(2.50, Math.PI / 2, 0.75)]   // a segunda girada: 2,5 − 1,0 − 0,75
    public void Neighbouring_footings_at_different_levels_are_reported(double distance, double rotation, double? gap)
    {
        var m = Two(distance, rotation);
        Assert.Empty(FoundationChecks.Steps(m)); // mesma cota
        m.Foundations = [m.Foundations[0], m.Foundations[1] with { H = 1.0 }];
        var steps = FoundationChecks.Steps(m);
        if (gap is not { } free)
        {
            Assert.Empty(steps);
            return;
        }

        var s = Assert.Single(steps);
        Assert.Equal((2, 1), (s.Lower, s.Upper));
        Assert.Equal((0.5, free), (Math.Round(s.Drop, 9), Math.Round(s.Gap, 9)));
        var note = Assert.Single(FoundationChecks.Check(m, m.Foundations[0], _ => []).Notes, n => n.Id == "FUNDACOES_COTAS");
        Assert.Contains("só para solo resistente ou rocha", note.Message);
        Assert.Contains("87 cm", note.Message);
    }

    [Fact]
    public void Inner_footing_is_also_checked_with_what_the_strap_beam_takes_or_adds()
    {
        // Divisa com e = 0,85 e ℓ = 5: a viga alivia o pilar interno em N1·e/(ℓ − e) = 800·0,85/4,15 e, com o pilar de divisa tracionado em 30 kN, o carrega
        // em 30·0,85/4,15 (equilíbrio de momentos no centro da sapata de divisa).
        var m = Two(5);
        m.Foundations = [new Foundation(1, FoundationKind.EdgeFooting, [new FoundationColumn(1, 0.3, 0.3)], 2.0, 1.5, 0.6, 0.05, 30_000) { LeverNode = 2, OffsetX = 0.85 }, m.Foundations[1]];
        Reacao.Codes.Concrete.Foundations.FoundationLoad[] edge = [new("1", true, 800), new("2", true, -30)], inner = [new("1", true, 1000), new("2", true, 1000)];
        var all = FoundationChecks.WithLevers(m, m.Foundations[1], 2, inner, n => n == 1 ? edge : []);
        Assert.Equal(inner, all.Take(2));
        Assert.Equal([1000 - 800 * 0.85 / 4.15, 1000 + 30 * 0.85 / 4.15], all.Skip(2).Select(l => Math.Round(l.N, 9)), (a, b) => Math.Abs(a - b) < 1e-6);
        Assert.Same(edge, FoundationChecks.WithLevers(m, m.Foundations[0], 1, edge, _ => []));

        // Com a viga de 25 × 40, metade dos 3 m livres pesa 25·0,25·0,4·3/2 = 3,75 kN no interno: entra só onde passa do alívio.
        var beam = m.Foundations[0] with { LeverBeam = new(0.25, 0.4) };
        m.Foundations = [beam, m.Foundations[1]];
        Assert.Equal([1000, 1000 + 1.4 * 3.75], FoundationChecks.WithLevers(m, m.Foundations[1], 2, inner, n => n == 1 ? edge : []).Take(2).Select(l => Math.Round(l.N, 9)));
        m.Foundations = [beam with { LeverBeam = null }, m.Foundations[1]];

        // A ancoragem da viga no pilar interno conta o menor lado dele.
        m.Foundations = [m.Foundations[0], m.Foundations[1] with { Columns = [new(2, 0.4, 0.14)] }];
        Assert.Equal(0.14, FoundationChecks.WithColumns(m.Foundations[0], m).Columns[0].LeverSupport);

        // Na associada dos nós 2 e 3, o nó 3 não recebe viga: as mesmas combinações a mais, com a normal dele.
        var pair = m.Foundations[1] with { Kind = FoundationKind.CombinedFooting, Columns = [m.Foundations[1].Columns[0], new(3, 0.3, 0.3)] };
        IReadOnlyList<Reacao.Codes.Concrete.Foundations.FoundationLoad> At(int node) => FoundationChecks.WithLevers(m, pair, node, inner, n => n == 1 ? edge : []);
        Assert.Equal(all, At(2));
        Assert.Equal(all.Select(l => (l.Combination, 1000.0)), At(3).Select(l => (l.Combination, l.N)));
    }
}
