using Reacao.Codes.Nbr;
using Xunit;
using C = Reacao.Codes.Nbr.Nbr8800Connections;

namespace Reacao.Codes.Tests;

/// <summary>
/// Ligações de um pórtico publicado: J. A. P. Barbosa, <i>Cálculo de ligações de estruturas de aço de pórtico interno de um
/// edifício comercial</i>, monografia de especialização, UFMG, 2016 (repositorio.ufmg.br), p. 10 a 56, pela NBR 8800:2008.
/// Nó 13 da treliça, viga V1 com cantoneiras, ligação rígida e base do pilar. A causa de cada diferença está em
/// docs/validacao.md.
/// </summary>
public class OpenAccessConnectionsTests
{
    private static readonly SteelGrade A36 = new(250e3, 400e3);

    // A fonte usa f_ub = 825 MPa e eletrodo E70.
    private static readonly BoltMaterial A325 = BoltMaterial.A325 with { Fub = 825e3 };
    private const double E70 = 485e3;

    private static void Near(double expected, double actual, double relative = 0.002) => Assert.InRange(actual / expected, 1 - relative, 1 + relative);

    [Fact]
    public void Contato_tracao_cisalhamento_e_rasgamento_conferem()
    {
        Near(59.27, C.Bearing(0.02625, 0.016, 0.00635, A36).Resistance);
        Near(74.67, C.Bearing(0.02625, 0.016, 0.008, A36).Resistance);
        Near(61.60, C.Bearing(0.01825, 0.022, 0.0095, A36).Resistance);
        Near(71.38, C.Bearing(0.01825, 0.022, 0.011, A36).Resistance);
        Near(98.92, C.Bearing(0.02525, 0.022, 0.011, A36).Resistance);
        Near(216.30, C.ElementTension(15.34e-4, 7.30e-4, A36).Resistance);
        Near(109.19, C.BlockShear(5.72e-4, 4.05e-4, 1.54e-4, A36).Resistance);
        Near(291.56, C.BlockShear(7.2e-4, 5.1e-4, 7.14e-4, A36).Resistance);
        Near(604.36, C.ElementShear(27.7e-2 * 0.016, (27.7 * 1.6 - 2 * 1.6 * 2) * 1e-4, A36).Resistance);
        Near(10.05 * 21.55, C.FilletWeld(0.006, 0.237, E70).Resistance);
    }

    [Fact]
    public void Cortante_do_parafuso_muda_com_a_edicao()
    {
        // 2008: 0,40·f_ub com a rosca no plano; 2024: 0,45. A razão é 1,125. A fonte imprime 982,96 no nó 13 onde a conta dá 98,3.
        Near(98.296 * 1.125, C.BoltShear(0.016, A325, true, 2).Resistance);
        Near(185.78 * 1.125, C.BoltShear(0.022, A325, true, 2).Resistance);
    }

    [Fact]
    public void Erros_de_conta_da_fonte_nao_sao_seguidos()
    {
        // Rasgamento da cantoneira da V1: a soma da fonte, 311,6/1,35, é 230,8 e não 211,56.
        Near(311.6 / 1.35, C.BlockShear(16.15e-4, 10.57e-4, 1.734e-4, A36).Resistance);

        // Solda de três filetes (66,2 + 200 + 66,2 mm): centroide em 2·66,2·33,1/332,4 = 13,18 mm, a fonte usa 28,8 mm; a
        // excentricidade certa é 63,0 mm. Pelo centro instantâneo, 31,6 kN dão 0,134; pela conta elástica da fonte, 0,184.
        C.WeldSegment[] segments = [new(0, -0.1, 0, 0.1, 0.005), new(0, -0.1, 0.0662, -0.1, 0.005), new(0, 0.1, 0.0662, 0.1, 0.005)];
        var centroid = 2 * 0.0662 * 0.0331 / 0.3324;
        Assert.Equal(0.01318, centroid, 5);
        Assert.Equal(0.134, 31.6 / C.FilletGroupEccentric(segments, 0.0762 - centroid, E70).Resistance, 3);
    }

    [Fact]
    public void Chapa_de_topo_com_efeito_alavanca()
    {
        // F = 71,37 kN por parafuso, b = 33, a = 37, p = 74 mm. A fonte pede 25 mm (f_y, braço cheio, sem alavanca); a chapa
        // de 11 mm não passa por nenhuma das contas.
        var bolt = C.BoltTension(0.022, A325).Resistance;
        var thin = C.Prying(0.033, 0.037, 0.022, 0.0235, 0.074, 0.011, bolt, 71.37, A36);
        Assert.Equal(15.3, thin.RigidThickness * 1e3, 1);
        Assert.Equal(11.8, thin.FlexibleThickness * 1e3, 1);
        Assert.False(thin.Trail.Verdict!.Ok);
        Assert.True(C.Prying(0.033, 0.037, 0.022, 0.0235, 0.074, 0.025, bolt, 71.37, A36).Trail.Verdict!.Ok);
    }

    [Theory]
    [InlineData(10.204e3 * 1.4 / 0.85, 111.7, 68.3)] // concreto com a tensão da fonte, 10,2 MPa
    [InlineData(20e3, 104.6, 74.5)] // concreto com a resistência da edição de 2024
    public void Base_do_pilar_confere_na_tracao_e_reprova_a_placa(double fck, double tension, double plate)
    {
        // HP 310, N = 478,34 kN, M = 218,4 kN·m, 6 Ø 50 mm, placa de 60 mm. Publicado: 111,42 kN nos três chumbadores
        // tracionados e t_mín = 51 mm com o balanço de 17 cm; o que governa é o lateral, de 22,8 cm.
        var r = Nbr8800ColumnBase.Check(new ColumnBase(0.308, 0.305, 0.011, 1, 6, 0.05, 0.10425, 0.24575, 0.25825, 0.06, A36, A36, fck), 478.34, 478.34 * 0.4565, 107.39);
        Assert.Equal("C3", r.Case);
        Near(tension, 3 * r.AnchorTension, 0.005);
        Near(plate, r.MinPlateThickness * 1e3, 0.005);
        Assert.False(r.Ok);
    }
}
