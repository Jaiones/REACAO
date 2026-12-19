using Reacao.Codes.Trail;
using Reacao.Connections.Design;
using Reacao.Connections.Model;
using Reacao.Core.Model;
using Xunit;

namespace Reacao.Connections.Tests;

/// <summary>
/// Ligação viga-pilar com duas cantoneiras de alma (8.2a). Fonte: Pfeil, W.; Pfeil, M. Estruturas de aço:
/// dimensionamento prático, 8. ed., LTC, 2009, problema resolvido 9.10.2 (p. 255-258): V = 150 kN (V_d = 210 kN),
/// viga VS 450 × 51, cantoneiras L 76 × 9,1 kg/m em A36 (t = 8 mm no livro), três parafusos A325 de 5/8" (A_b = 1,98
/// cm²) com rosca fora do plano de corte, a 50 mm, e₂ = 44 mm. O livro segue a NBR 8800:2008; onde a 2024 muda o
/// resultado, o teste diz.
/// </summary>
public class DoubleAngleDesignTests
{
    private const double Vd = 210;
    private const double D = 0.015875;
    private const double T = 0.008;

    private static DoubleAngleConnection Pfeil()
    {
        var bolts = new BoltGroup(D, "ASTM F3125 A325", 3, 1, 0.050, 0, 0.050, 0.032, ThreadsInShearPlane: false);
        return new DoubleAngleConnection(1, 1, 1, 2, SupportFace.ColumnFlange, new AngleCleat(0.076, 0.076, T, 0.200, "ASTM A36"), bolts, bolts);
    }

    private static CalcStep Run() => DoubleAngleDesign.Check(Pfeil(), 0.0063, "MR250", 0.0095, "MR250", Vd);

    private static CalcStep Beam(string title) => Run().Steps.Single(s => s.Id == "ligacao.cantoneiras.viga").Steps.Single(s => s.Title == title);

    [Fact]
    public void Forca_no_parafuso_pelo_metodo_elastico()
    {
        // Livro: F_dy = 210/6 = 35 kN, F_dx = 105·4,4/10 = 46,2 kN, F_d = 58,0 kN.
        Assert.Equal(Math.Sqrt(35 * 35 + 46.2 * 46.2), Beam("Força no parafuso mais solicitado, por plano").Value, 1e-9);
    }

    [Fact]
    public void Corte_do_parafuso()
    {
        // Livro (2008): 1,98·0,5·82,5/1,35 = 60,5 kN. A 2024 (6.3.3.2-b) usa 0,56 e f_ub = 830 MPa: 68,1 kN.
        var step = Beam("Parafuso, por plano de corte");
        Assert.Equal(0.56 * Math.PI * D * D / 4 * 830e3 / 1.35, step.Value, 1e-9);
        Assert.True(step.Verdict!.Ok);
    }

    [Fact]
    public void Pressao_de_contato_na_cantoneira()
    {
        // Livro: 2,4·1,6·0,8·40/1,35 = 91,0 kN, com d = 1,6 cm; com d = 5/8", 90,3 kN. O rasgamento entre furos
        // (ℓ_f = 50 − 17,5 mm, Tabela 14) dá 92,6 kN, acima do esmagamento.
        var step = Beam("Pressão de contato na cantoneira");
        Assert.Equal(2.4 * D * T * 400e3 / 1.35, step.Value, 1e-9);
        Assert.True(step.Verdict!.Ok);
    }

    [Fact]
    public void Cisalhamento_flexao_e_rasgamento_da_aba()
    {
        // Escoamento: (20·0,8)·0,6·25/1,10 = 218 kN, como no livro. Ruptura: o livro desconta o diâmetro nominal
        // (216 kN); aqui desconta o furo mais 2 mm (5.2.4.1-a), 3 × 19,5 mm: 201 kN.
        var shear = Beam("Cisalhamento da aba na viga");
        var net = (0.200 - 3 * (0.0174625 + 0.002)) * T;
        Assert.Equal(Math.Min(0.6 * 250e3 * 0.200 * T / 1.10, 0.6 * 400e3 * net / 1.35), shear.Value, 1e-3);

        // Colapso por rasgamento: livro 186,7 kN, com meio furo de 9,5 mm na área tracionada.
        Assert.Equal(186.7, Beam("Colapso por rasgamento da aba na viga").Value, 1.0);

        // Flexão: livro W = 45,4 cm³ e M_d = 105·4,4 = 462 kN·cm.
        var bending = Beam("Flexão da aba na viga na seção líquida");
        Assert.Equal(45.4e-6, bending.Symbols.Single(s => s.Name == "W_n").Value, 0.1e-6);
        Assert.Equal(4.62, bending.Symbols.Single(s => s.Name == "M_Sd").Value, 1e-9);
        Assert.Equal(45.4e-6 * 250e3 / 1.10, bending.Value, 0.03);
    }

    [Fact]
    public void Alma_da_viga_nao_passa_na_pressao_de_contato()
    {
        // O livro não confere a alma da VS 450 × 51 (t_w = 6,3 mm, aço MR250 suposto): cada parafuso leva 2 × 58 kN
        // na alma, e 2,4·d·t·f_u/γ_a2 = 71,1 kN (6.3.3.3). A ligação montada acusa.
        var step = Beam("Pressão de contato na alma da viga");
        Assert.Equal(2.4 * D * 0.0063 * 400e3 / 1.35, step.Value, 1e-9);
        Assert.False(step.Verdict!.Ok);
        var root = Run();
        Assert.False(root.Verdict!.Ok);
        Assert.Equal(2 * Math.Sqrt(35 * 35 + 46.2 * 46.2) / step.Value, root.Verdict.Utilization, 1e-9);
    }

    [Fact]
    public void Lado_do_apoio_divide_a_cortante()
    {
        // Solução fechada (o livro solda esse lado): V_d/(2n) = 35 kN por parafuso, em corte simples.
        var side = Run().Steps.Single(s => s.Id == "ligacao.cantoneiras.apoio");
        var bolt = side.Steps.Single(s => s.Title == "Parafuso, corte simples");
        Assert.Equal(35 / bolt.Value, bolt.Verdict!.Utilization, 1e-9);
        var bearing = side.Steps.Single(s => s.Title == "Pressão de contato no apoio");
        Assert.Equal(2.4 * D * 0.0095 * 400e3 / 1.35, bearing.Value, 1e-9);
    }

    [Fact]
    public void Grupo_com_duas_colunas_soma_o_giro_nas_duas_direcoes()
    {
        // 2 × 2 parafusos a 100 mm × 60 mm, força 100 kN a 50 mm: Σr² = 4·(0,05² + 0,03²) = 0,0136 m²,
        // no canto F_x = 5·0,05/0,0136 = 18,38 kN, F_y = 25 + 5·0,03/0,0136 = 36,03 kN.
        var g = new BoltGroup(0.016, "ASTM F3125 A325", 2, 2, 0.100, 0.060, 0.035, 0.035);
        var f = DoubleAngleDesign.EccentricBoltForce(g, 100, 0.05);
        Assert.Equal(Math.Sqrt(Math.Pow(5 * 0.05 / 0.0136, 2) + Math.Pow(25 + 5 * 0.03 / 0.0136, 2)), f, 1e-9);
    }
}
