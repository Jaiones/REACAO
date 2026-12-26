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

    // Lateral: N_L = 8·π·f·M·ζ/k = 8π × 1,0 × 10 000 × 0,01 / 300 = 8,3776 pedestres (Dallard et al., 2001).
    [Fact]
    public void Lateral_dentro_da_faixa_do_caminhar_reprova_e_da_N_L()
    {
        var step = Reacao.Codes.Design.FootbridgeVibration.Lateral(1.0, 10_000, 0.01);
        Assert.False(step.Verdict!.Ok);
        Assert.Equal(1.2, step.Verdict.Utilization, 6);
        Assert.Equal(8.3776, step.Symbols.Single(x => x.Name == "N_L").Value, 3);
        Assert.Contains("travar a marcha", step.Comment);
    }

    [Fact]
    public void Lateral_entre_1_2_e_2_5_Hz_atende_com_nota_do_2o_harmonico()
    {
        var step = Reacao.Codes.Design.FootbridgeVibration.Lateral(2.0, 10_000, 0.01);
        Assert.True(step.Verdict!.Ok);
        Assert.Contains("2º harmônico", step.Comment);
        Assert.Null(Reacao.Codes.Design.FootbridgeVibration.Lateral(3.0, 10_000, 0.01).Comment);
    }
}
