using Reacao.Codes.Seismic;

namespace Reacao.Codes.Tests.Seismic;

/// <summary>
/// Forças horizontais equivalentes da ABNT NBR 15421:2006 (9.1 a 9.3), conferidas em valores calculados à mão com as
/// expressões da norma. Zona 2, a_g = 0,10g, terreno D (a_gs0 = 0,16g, a_gs1 = 0,24g), pórtico de aço
/// momento-resistente usual (R = 3,5, Tabela 6), I = 1, h_n = 10 m.
/// </summary>
public class EquivalentLateralForceTests
{
    private static readonly Nbr15421Spectrum Spectrum = new(0.10, SiteClass.D) { System = SeismicSystem.Find("portico-aco-usual") };

    [Fact]
    public void Periodo_aproximado_e_limite_da_tabela_10()
    {
        var ta = EquivalentLateralForce.ApproximatePeriod(PeriodSystem.SteelMomentFrame, 10);
        Assert.Equal(0.0724 * Math.Pow(10, 0.8), ta, 12); // 0,4568 s
        Assert.Equal(1.7 * ta, EquivalentLateralForce.DesignPeriod(ta, 2, modalPeriod: 1.0), 12);
        Assert.Equal(0.6, EquivalentLateralForce.DesignPeriod(ta, 2, modalPeriod: 0.6), 12);
        Assert.Equal(1.0, EquivalentLateralForce.DesignPeriod(ta, 1, modalPeriod: 1.0), 12);
        Assert.Equal(ta, EquivalentLateralForce.DesignPeriod(ta, 3), 12);
    }

    [Fact]
    public void Forca_total_e_distribuicao_com_k_1()
    {
        var ta = EquivalentLateralForce.ApproximatePeriod(PeriodSystem.SteelMomentFrame, 10);
        var r = EquivalentLateralForce.Compute(Spectrum, [new(5, 1000), new(10, 800)], ta);

        Assert.Equal(2.5 * 0.16 / 3.5, r.Cs, 12); // 0,1143: o teto (a_gs1/g)/(T·R/I) = 0,1501 não governa
        Assert.Equal(r.Cs * 1800, r.BaseShear, 9);
        Assert.Equal(1.0, r.K);
        Assert.Equal(r.BaseShear * 5000 / 13000, r.Forces[0], 9);
        Assert.Equal(r.BaseShear * 8000 / 13000, r.Forces[1], 9);
    }

    [Fact]
    public void Periodo_longo_usa_o_teto_e_k_interpolado()
    {
        var r = EquivalentLateralForce.Compute(Spectrum, [new(5, 1000), new(10, 800)], 1.0);
        Assert.Equal(0.24 / 3.5, r.Cs, 12);
        Assert.Equal(1.25, r.K, 12);
        var k = 1.25;
        var parts = new[] { 1000 * Math.Pow(5, k), 800 * Math.Pow(10, k) };
        Assert.Equal(r.BaseShear * parts[1] / parts.Sum(), r.Forces[1], 9);
        Assert.Equal(2.0, EquivalentLateralForce.DistributionExponent(3));
    }

    [Fact]
    public void Minimo_de_0_01_peso_efetivo_e_recusas()
    {
        var weak = new Nbr15421Spectrum(0.025, SiteClass.A) { System = SeismicSystem.Find("portico-aco-especial") };
        Assert.Equal(0.01, EquivalentLateralForce.ResponseCoefficient(weak, 0.5), 12); // 2,5·0,02/8 = 0,00625

        Assert.Equal(100 + 0.25 * 40, SeismicLevel.FromLoads(3, 100, 40).Weight, 12);
        Assert.Throws<ArgumentException>(() => EquivalentLateralForce.ResponseCoefficient(new Nbr15421Spectrum(0.10, SiteClass.D), 0.5));
        Assert.Throws<ArgumentException>(() => EquivalentLateralForce.Compute(Spectrum, [], 0.5));
    }
}
