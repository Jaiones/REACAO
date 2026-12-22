using Reacao.Codes.Nbr;

namespace Reacao.Codes.Tests;

/// <summary>
/// Barra de aço pela NBR 8800 comparada com o relatório de verificação do CYPE 3D publicado em
/// calculistadeaco.com.br ("Relatorio-CYPE-VIGA.pdf", 2017, NBR 8800:2008): W 250 × 44,8 em A572 Gr.50, barra de 2 m
/// com mesas destravadas em 4 m (β = 2) e C_b = 1. Propriedades e unidades do relatório (tf, kgf/cm²; 1 tf = 9,80665
/// kN), para comparar só o cálculo. O relatório não entra no repositório. Diferenças em docs/benchmarks.md
/// ("Aço: relatório do CYPE 3D").
/// </summary>
public class CypeSteelComparisonTests
{
    private const double Tf = 9.80665;
    private static readonly SteelGrade A572 = new(3516.82 * 0.0980665e3, 450e3);
    private static readonly ISection W250 = new(0.266, 0.148, 0.013, 0.0076, 0.240, 57.60e-4, 7158e-8, 704e-8, 25.19e-8, 538.20e-6, 596.21e-6);

    [Fact]
    public void Flexao_com_FLT_e_cortante_conferem_com_o_CYPE()
    {
        // CYPE: FLT λ = 114,42, λp = 42,38, λr = 139,35, Mr = 13,249 tf·m, M_Rd = 13,849 tf·m; FLM e FLA plásticas,
        // 19,062 tf·m; cortante V_Rd = 38,780 tf.
        var f = Nbr8800Flexure.Resistance(W250, A572, 4.0, 1.0);
        Assert.Equal("FLT", f.Governing);
        var flt = f.States.Single(s => s.Name == "FLT");
        Assert.Equal(114.42, flt.Lambda, 0.01);
        Assert.Equal(42.38, flt.LambdaP, 0.01);
        Assert.Equal(139.35, flt.LambdaR, 0.1);
        Assert.Equal(13.249, flt.Mr / Tf, 0.001);
        Assert.Equal(13.849, f.Resistance / Tf, 0.005);
        Assert.Equal(19.062, f.States.Single(s => s.Name == "FLM").Resistance / Tf, 0.002);
        Assert.Equal(38.780, Nbr8800Flexure.Shear(W250, A572).Resistance / Tf, 0.002);
    }

    [Fact]
    public void Compressao_e_flexocompressao_conferem_com_o_CYPE()
    {
        // CYPE: L_x = L_y = 2 m, L_z = 4 m: N_e = N_ez = 248,539 tf, λ0 = 0,903, χ = 0,711, N_c,Rd = 130,926 tf.
        // Interação com N_Sd = 2,230 tf e M_x,Sd = 16,767 tf·m: 1,219 (não passa).
        var c = Nbr8800Compression.Resistance(new CompressionSection(W250.Area, W250.Ix, W250.Iy, W250.J, W250.Cw),
            new UnbracedLengths(2, 2, 4), A572);
        Assert.Equal(248.539, c.Ne / Tf, 0.3); // C_w da expressão I_y·(d − t_f)²/4, 0,1% acima do do CYPE
        Assert.Equal(0.711, c.Chi, 0.001);
        Assert.Equal(130.926, c.Resistance / Tf, 0.05);

        var m = Nbr8800Flexure.Resistance(W250, A572, 4.0, 1.0).Resistance;
        Assert.Equal(1.219, Nbr8800Combined.Interaction(2.230 * Tf, c.Resistance, 16.767 * Tf, m).Value, 0.001);
    }
}
