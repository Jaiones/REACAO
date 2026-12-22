using Reacao.Codes.Wind;

namespace Reacao.Codes.Tests.Wind;

/// <summary>
/// Conforto humano em edifícios (NBR 6123:2023, 9.6.1 e 9.6.2), contas à mão: a = 4π²·f²·u e
/// a_lim = 0,01·k0·f^−0,445 (k0 = 4,08 residencial, 6,12 escritórios). A 0,2 Hz, 0,2^−0,445 = e^(0,445·1,609438) = 2,04671.
/// </summary>
public class WindComfortTests
{
    [Fact]
    public void Aceleracao_e_limite_conferem_a_mao()
    {
        // f = 0,2 Hz, u = 5 cm no topo: a = 4π²·0,04·0,05 = 0,078957 m/s².
        var a = DynamicWind.ComfortAcceleration(0.2, 0.05);
        Assert.Equal(0.078957, a, 5);
        Assert.Equal(0.0408 * 2.04664, DynamicWind.ComfortLimit(0.2, residential: true), 5);    // 0,08350: residência passa
        Assert.Equal(0.0612 * 2.04664, DynamicWind.ComfortLimit(0.2, residential: false), 5);   // 0,12525
        Assert.True(a < DynamicWind.ComfortLimit(0.2, residential: true));
        Assert.Equal(1.15 * 0.0408 * 2.04664, DynamicWind.ComfortLimit(0.2, true, monitored: true), 5);
        Assert.Equal(0.0408, DynamicWind.ComfortLimit(1.0, true), 9);   // a 1 Hz o limite é 0,01·k0 (patamar da Figura 26)
        Assert.Throws<ArgumentOutOfRangeException>(() => DynamicWind.ComfortLimit(1.5, true));
        Assert.Equal(0.54, DynamicWind.ComfortS3);
    }
}
