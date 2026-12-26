using Reacao.Codes.Nbr;
using Xunit;

namespace Reacao.Codes.Tests;

/// <summary>
/// Aceleração de pico pelo modo do cálculo modal (NBR 8800:2024, I.2.4, com f_0 e a massa modal do solver): conta à mão com
/// a mesma expressão, a_p = 0,55·P_0·e^(−0,35·f_0)/(2·M·β), P_0 = 750 N.
/// </summary>
public class VibrationModeTests
{
    [Fact]
    public void Aceleracao_confere_com_a_conta_a_mao()
    {
        // 0,55 × 750 × e^(−1,75) / (2 × 10 000 × 0,01) = 412,5 × 0,173774 / 200 = 0,35841 m/s².
        var step = Nbr8800Vibration.Mode(5, 10_000, 0.01, 0.49);
        Assert.Equal(0.35841, step.Value, 4);
        Assert.True(step.Verdict!.Ok);
        Assert.Equal(0.35841 / 0.49, step.Verdict.Utilization, 3);
    }

    [Fact]
    public void Abaixo_de_3_Hz_reprova_mesmo_com_aceleracao_baixa()
    {
        var step = Nbr8800Vibration.Mode(2.5, 1e7, 0.05, 0.49);
        Assert.False(step.Verdict!.Ok);
        Assert.Equal(3 / 2.5, step.Verdict.Utilization, 6);
        Assert.Contains("ressonância", step.Comment);
    }
}
