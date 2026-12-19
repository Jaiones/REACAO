using Reacao.Codes.Seismic;
using Reacao.Core.Model;

namespace Reacao.Codes.Tests.Seismic;

/// <summary>
/// Espectro de projeto da ABNT NBR 15421:2006 (6.3 e Tabela 3), conferido em valores calculados à mão com as expressões
/// da norma. Terreno D, a_g = 0,10g: C_a = 1,6, C_v = 2,4, a_gs0 = 0,16g, a_gs1 = 0,24g, faixas em 0,12 s e 0,6 s.
/// </summary>
public class Nbr15421SpectrumTests
{
    private const double G = Nbr15421Spectrum.Gravity;

    [Theory]
    [InlineData(0.0, 0.16)]
    [InlineData(0.06, 0.28)] // 0,16·(18,75·0,06·1,6/2,4 + 1)
    [InlineData(0.12, 0.40)]
    [InlineData(0.30, 0.40)]
    [InlineData(0.60, 0.40)]
    [InlineData(1.00, 0.24)]
    [InlineData(2.00, 0.12)]
    public void Terreno_D_com_ag_de_0_10g(double period, double saOverG)
    {
        var s = new Nbr15421Spectrum(0.10, SiteClass.D);
        Assert.Equal(0.12, s.RisingEnd, 12);
        Assert.Equal(0.6, s.PlateauEnd, 12);
        Assert.Equal(saOverG * G, s.Acceleration(period), 9);
        Assert.Equal(0.5 * saOverG * G, new Nbr15421Spectrum(0.10, SiteClass.D, vertical: true).Acceleration(period), 9);
    }

    [Fact]
    public void Tabela_3_interpola_entre_0_10g_e_0_15g()
    {
        var (ca, cv) = Nbr15421Spectrum.Amplification(0.125, SiteClass.E);
        Assert.Equal(2.3, ca, 12);
        Assert.Equal(3.45, cv, 12);
        Assert.Equal((1.0, 1.0), Nbr15421Spectrum.Amplification(0.025, SiteClass.B));
        Assert.Equal((1.5, 2.2), Nbr15421Spectrum.Amplification(0.15, SiteClass.D));
    }

    [Fact]
    public void Recusa_terreno_F_e_ag_fora_da_Tabela_1_e_guarda_os_parametros()
    {
        Assert.Throws<NotSupportedException>(() => new Nbr15421Spectrum(0.05, SiteClass.F));
        Assert.Throws<ArgumentOutOfRangeException>(() => new Nbr15421Spectrum(0.2, SiteClass.B));
        Assert.Throws<ArgumentOutOfRangeException>(() => new Nbr15421Spectrum(0, SiteClass.B));

        var tab = TabulatedSpectrum.From(new Nbr15421Spectrum(0.05, SiteClass.C));
        Assert.Equal("C", tab.Source!["classe"]);
        Assert.Equal(2.5 * 1.2 * 0.05 * G, tab.Acceleration(0.2), 9);
    }

    /// <summary>
    /// Parâmetros para o arquivo com as chaves de Core: zona pela Tabela 1, I da Tabela 4 (categoria II = 1,25) e R e C_d
    /// da Tabela 6 (pórtico de aço momento-resistente usual: R = 3,5, C_d = 3).
    /// </summary>
    [Fact]
    public void Parametros_com_I_R_e_Cd_das_tabelas_4_e_6()
    {
        var s = new Nbr15421Spectrum(0.08, SiteClass.D)
        {
            Importance = Nbr15421Spectrum.ImportanceFactor(2),
            System = SeismicSystem.Find("portico-aco-usual"),
        };
        var p = s.Parameters!;
        Assert.Equal("2", p[SpectrumParameterKeys.Zone]);
        Assert.Equal("0.08", p[SpectrumParameterKeys.GroundAcceleration]);
        Assert.Equal("1.25", p[SpectrumParameterKeys.Importance]);
        Assert.Equal("3.5", p[SpectrumParameterKeys.ResponseModification]);
        Assert.Equal("3", p[SpectrumParameterKeys.DisplacementAmplification]);

        Assert.Equal(17, SeismicSystem.All.Count);
        Assert.Equal(0, new Nbr15421Spectrum(0.025, SiteClass.B).Zone);
        Assert.Equal(4, new Nbr15421Spectrum(0.15, SiteClass.B).Zone);
        Assert.False(new Nbr15421Spectrum(0.05, SiteClass.B).Parameters!.ContainsKey(SpectrumParameterKeys.ResponseModification));
        Assert.Throws<ArgumentOutOfRangeException>(() => Nbr15421Spectrum.ImportanceFactor(4));
    }
}
