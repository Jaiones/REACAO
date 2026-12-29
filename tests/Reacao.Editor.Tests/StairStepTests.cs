using Reacao.Core.Model;
using Reacao.Editor.Editing;
using Xunit;

namespace Reacao.Editor.Tests;

/// <summary>Fórmula de Blondel com os limites da ABNT NBR 9050:2020, 6.8.2. Contas à mão.</summary>
public sealed class StairStepTests
{
    [Theory]
    [InlineData(0.175, 0.28, true, true)]   // 63
    [InlineData(0.175, 0.30, true, true)]   // 65
    [InlineData(0.175, 0.31, false, false)] // 66
    [InlineData(0.16, 0.30, false, false)]  // 62
    [InlineData(0.19, 0.26, true, false)]   // 64, com o espelho e o piso fora
    public void Sum_and_limits(double riser, double tread, bool blondel, bool ok)
    {
        Assert.Equal(blondel, StairStep.BlondelOk(riser, tread));
        Assert.Equal(ok, StairStep.Ok(riser, tread));
    }

    private static StairRun Run(double rise, double flight, int risers) => new(1, new(0, 0, 0), new(0, flight, rise), 1.2, risers, 0.15);

    [Fact]
    public void Suggestion_keeps_the_length_when_another_number_of_risers_fits()
    {
        var (risers, tread) = StairStep.Suggest(Run(2.8, 4.2, 12))!.Value;
        Assert.Equal(16, risers); // 17,5 × 28
        Assert.Equal(0.28, tread, 9);
    }

    [Fact]
    public void Suggestion_changes_the_length_when_none_fits()
    {
        // 2,80 m em 3,0 m: com 16 espelhos (17,5) o menor piso que atende é 28 e o lance vai a 4,20 m; com 17 (16,5), 30 e 4,80 m.
        var (risers, tread) = StairStep.Suggest(Run(2.8, 3.0, 16))!.Value;
        Assert.Equal((16, 0.28), (risers, Math.Round(tread, 9)));
        Assert.Null(StairStep.Suggest(Run(0.25, 1.0, 2))); // 12,5 cm: nenhum espelho de 16 a 18 cm divide 25 cm
    }
}
