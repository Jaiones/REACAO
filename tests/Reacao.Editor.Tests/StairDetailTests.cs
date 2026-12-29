using Reacao.Codes.Memorial;
using Reacao.Core.Model;
using Reacao.Editor.Document;
using Reacao.Editor.Reports;
using Reacao.Editor.Results;
using Xunit;

namespace Reacao.Editor.Tests;

/// <summary>Barras da escada no corte longitudinal. Contas à mão.</summary>
public sealed class StairDetailTests
{
    /// <summary>16 espelhos de 17,5 cm e pisos de 28 cm (4,2 m), com patamares de 1,2 m embaixo e 0,8 m em cima; h = 22 cm.</summary>
    private static readonly StairRun Run = new(1, new(0, 0, 0), new(0, 6.2, 2.8), 1.2, 16, 0.22) { StartLanding = 1.2, EndLanding = 0.8, BarDiameter = 0.0125 };

    [Fact]
    public void Memorial_lists_the_bars_of_each_stair()
    {
        var m = new StructuralModel { Stairs = [Run] };
        var set = AnalysisRunner.Run(ModelBridge.FromModel(m), 1, TestContext.Current.CancellationToken);
        var chapter = ProjectMemorial.Build(m, set, ApostilaLevel.Technical).ToHtml();
        var bars = StairDetail.Of(StairChecks.Check(Run))!.Bars;
        Assert.Contains("Barras (18.2.3", chapter, StringComparison.Ordinal);
        Assert.All(bars, b => Assert.Contains($"<td>{b.Mark}</td>", chapter, StringComparison.Ordinal));
    }

    [Fact]
    public void Bars_cross_at_the_upper_landing_and_cover_the_required_steel()
    {
        var check = StairChecks.Check(Run);
        var d = StairDetail.Of(check)!;
        Assert.Equal(["N1", "N2", "N3", "N4", "N5"], d.Bars.Select(b => b.Mark));
        Assert.All(d.Bars.Take(2), b => Assert.True(b.PerMeter >= check.Flight!.Main.As));
        Assert.True(d.Bars[4].PerMeter >= check.Flight!.Distribution);
        Assert.InRange(d.Bars[4].Spacing, 0.05, 0.33); // NBR 6118:2023, 20.1

        // N1: patamar de baixo, dobra, reta até junto à face de cima do patamar (2,8 − 0,03), sem dobrar no canto reentrante.
        var n1 = d.Bars[0].Path;
        Assert.Equal((0.03, -0.19), (n1[0].X, Math.Round(n1[0].Z, 9)));
        Assert.Equal(0.625, (n1[2].Z - n1[1].Z) / (n1[2].X - n1[1].X), 9); // 17,5 / 28
        Assert.Equal(2.77, n1[2].Z, 9);
        // N2: embaixo do patamar de cima e reta até a face de cima do lance.
        var n2 = d.Bars[1].Path;
        Assert.Equal((6.17, 2.61), (Math.Round(n2[0].X, 9), Math.Round(n2[0].Z, 9)));
        Assert.Equal(n2[0].Z, n2[1].Z);
        Assert.True(n2[1].X < n1[2].X); // as duas se cruzam

        // Nenhuma barra sai do concreto.
        foreach (var p in d.Bars.SelectMany(b => b.Path).Concat(d.Distribution))
            Assert.True(Inside(d.Outline, p), $"({p.X:0.000}; {p.Z:0.000})");
        // 0,22 × (1,2 + 0,8 + 4,2 / cos α) + 15 triângulos de 0,28 × 0,175 / 2, mais os cantos: por volta de 1,9 m² no corte.
        Assert.InRange(d.Volume, 1.2 * 1.70, 1.2 * 2.00);
        Assert.InRange(d.SteelMass / d.Volume, 40, 130); // kg/m³
    }

    [Theory]
    [InlineData(0, 0)]
    [InlineData(1.2, 0)]
    [InlineData(0, 1.2)]
    [InlineData(0, 0.3)]
    public void Every_landing_arrangement_keeps_the_bars_inside(double below, double above)
    {
        var s = Run with { End = new(0, 4.2 + below + above, 2.8), StartLanding = below, EndLanding = above };
        var d = StairDetail.Of(StairChecks.Check(s))!;
        Assert.Equal(above > 0 ? 5 : 4, d.Bars.Count);
        foreach (var b in d.Bars)
            foreach (var p in b.Path)
                Assert.True(Inside(d.Outline, p), $"{b.Mark} ({p.X:0.000}; {p.Z:0.000})");
    }

    private static bool Inside(IReadOnlyList<(double X, double Z)> o, (double X, double Z) p)
    {
        var inside = false;
        for (int i = 0, j = o.Count - 1; i < o.Count; j = i++)
            if (o[i].Z > p.Z != o[j].Z > p.Z && p.X < (o[j].X - o[i].X) * (p.Z - o[i].Z) / (o[j].Z - o[i].Z) + o[i].X)
                inside = !inside;
        return inside;
    }
}
