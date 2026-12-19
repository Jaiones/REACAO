using Reacao.Codes.Trail;
using Reacao.Connections.Design;
using Reacao.Core.Model;
using Xunit;

namespace Reacao.Connections.Tests;

/// <summary>Chapa de cisalhamento e chapa de extremidade (roteiro 8.2a, parte 2).</summary>
public class PlateDesignTests
{
    private const double D = 0.0127; // 1/2"

    /// <summary>
    /// Grupo de Pfeil, 8. ed., problema resolvido 3.5.6 (p. 84-85): 6 parafusos de 1/2" em 3 linhas a 60 mm e
    /// 2 colunas a 100 mm, chapa de 12 mm, carga de 30 kN × 1,3 a 200 mm do centro do grupo.
    /// </summary>
    private static ShearPlateConnection Pfeil356() => new(
        1, 1, 1, 2, SupportFace.ColumnFlange,
        new ConnectionPlate(0.012, 0.29, 0.22, "MR250"),
        new BoltGroup(D, "ASTM F3125 A325", 3, 2, 0.060, 0.100, 0.050, 0.040),
        new FilletWeld(0.006, 0.20, 485e3));

    private static CalcStep Step(CalcStep root, string title) => root.Steps.Single(s => s.Title == title);

    [Fact]
    public void Chapa_de_cisalhamento_confere_o_grupo_excentrico_de_Pfeil_3_5_6()
    {
        var root = ShearPlateDesign.Check(Pfeil356(), 0.008, "MR250", 39);

        // Livro: 1,3·√[(5,0 + 10,2)² + 12,2²] = 25,3 kN no parafuso mais solicitado.
        Assert.Equal(25.3, Step(root, "Força no parafuso mais solicitado").Value, 0.1);

        // Livro: R_d = 2,4·d·t·f_u/1,35 = 2,4 × 1,27 × 1,2 × 40/1,35 = 108 kN.
        var bearing = Step(root, "Pressão de contato na chapa");
        Assert.Equal(2.4 * D * 0.012 * 400e3 / 1.35, bearing.Value, 1e-9);
        Assert.Equal(108, bearing.Value, 0.5);
    }

    [Fact]
    public void Chapa_de_cisalhamento_solda_leva_metade_da_cortante_em_cada_cordao()
    {
        var weld = Step(ShearPlateDesign.Check(Pfeil356(), 0.008, "MR250", 39), "Solda da chapa no apoio, por cordão");

        // Tabela 9 da NBR 8800: 0,6·(d_w·√2/2·ℓ)·f_w/1,35.
        var rd = 0.6 * Math.Sqrt(0.5) * 0.006 * 0.20 * 485e3 / 1.35;
        Assert.Equal(rd, weld.Value, 1e-6);
        Assert.Equal(19.5 / rd, weld.Verdict!.Utilization, 1e-9);
    }

    [Fact]
    public void Chapa_de_cisalhamento_falha_com_a_cortante_grande()
    {
        var root = ShearPlateDesign.Check(Pfeil356(), 0.008, "MR250", 300);
        Assert.False(root.Verdict!.Ok);
        Assert.True(root.Verdict.Utilization > 1);
    }

    /// <summary>
    /// Solda da alma de Pfeil, 8. ed., problema resolvido 4.6.7 (p. 114-115): VS 850 × 120 na chapa de topo, dois
    /// filetes verticais de 5 mm e 825 mm, E60, V = 250 kN em serviço (× 1,4). Só a parcela da cortante:
    /// τ = 1,4 × 43,3 = 60,6 MPa contra 0,6 × 415/1,35 = 184 MPa.
    /// </summary>
    [Fact]
    public void Chapa_de_extremidade_confere_a_solda_da_alma_de_Pfeil_4_6_7()
    {
        var c = new EndPlateConnection(
            1, 1, 1, 2, SupportFace.ColumnFlange,
            new ConnectionPlate(0.016, 0.35, 0.95, "MR250"),
            new BoltGroup(0.022, "ASTM F3125 A325", 6, 2, 0.150, 0.140, 0.100, 0.050),
            new FilletWeld(0.005, 0.35, 415e3),
            new FilletWeld(0.005, 0.825, 415e3));
        var root = EndPlateDesign.Check(c, 0.008, "MR250", 0.016, "MR250", 350);

        var weld = Step(root, "Solda da alma na chapa, por cordão");
        // O livro arredonda a garganta para 0,7·d_w; a NBR 8800 usa d_w·√2/2 (diferença de 1%).
        Assert.Equal(60.6 / 184, weld.Verdict!.Utilization, 0.005);

        // Parafusos: V/n em corte simples; contato no apoio sem borda: 2,4·d·t·f_u/1,35 por furo.
        var bolt = Step(root, "Parafuso, corte simples");
        Assert.Equal(350.0 / 12 / bolt.Value, bolt.Verdict!.Utilization, 1e-9);
        Assert.Equal(2.4 * 0.022 * 0.016 * 400e3 / 1.35, Step(root, "Pressão de contato no apoio").Value, 1e-9);

        // Borda lateral pela largura: (350 − 140)/2 = 105 mm, abaixo de min(12·t; 150 mm) = 150 mm.
        Assert.True(Step(root, "Distância máxima à borda").Verdict!.Ok);

        // Faixa da chapa por coluna: V/2 na faixa de altura 950 mm.
        var plate = Step(root, "Cisalhamento da chapa, por coluna de parafusos");
        Assert.Equal(175 / plate.Value, plate.Verdict!.Utilization, 1e-9);
        Assert.True(root.Verdict!.Ok);
    }
}
