using Reacao.Codes.Trail;
using Reacao.Connections.Design;
using Reacao.Core.Model;
using Xunit;

namespace Reacao.Connections.Tests;

/// <summary>
/// Duas cantoneiras parafusadas nas duas abas contra o exemplo da viga V2 de SILVÉRIO, T. G. L., Análise e dimensionamento
/// de ligações metálicas e base de pilar, monografia de especialização, UFMG, 2015, item 7.3 (p. 28-35), pela NBR
/// 8800:2008: V_Sd = 70 kN, quatro parafusos A325 de 19 mm a 75 mm com 40 mm às bordas, cantoneiras de 9,5 mm em A36
/// com 305 mm, gabarito de 65 mm do canto (37 mm à ponta da aba de 102 mm), alma da viga de 6,3 mm em A572 Grau 50 e
/// alma do apoio de 8 mm.
/// </summary>
public class SilverioDoubleAngleTests
{
    private static CalcStep Run()
    {
        var bolts = new BoltGroup(0.019, "ASTM F3125 A325", 4, 1, 0.075, 0, 0.040, 0.037);
        var c = new DoubleAngleConnection(1, 1, 1, 2, SupportFace.GirderWeb, new AngleCleat(0.102, 0.102, 0.0095, 0.305, "ASTM A36"), bolts, bolts);
        return DoubleAngleDesign.Check(c, 0.0063, "ASTM A572 Grau 50", 0.008, "ASTM A572 Grau 50", 70);
    }

    private static CalcStep Beam(string title) => Run().Steps.Single(s => s.Id == "ligacao.cantoneiras.viga").Steps.Single(s => s.Title == title);

    [Fact]
    public void Confere_o_rasgamento_e_o_contato_na_alma_da_fonte()
    {
        var root = Run();
        Assert.True(root.Verdict!.Ok);

        // Fonte, 7.3.6: colapso por rasgamento de cada cantoneira, 352,4 kN (escoamento da área bruta cisalhada governa).
        Assert.Equal(352.4, Beam("Colapso por rasgamento da aba na viga").Value, 1.0);

        // Fonte, 7.3.3: contato na alma da viga, 2,4·d·t·f_u/1,35 = 95,8 kN por parafuso. A fonte escreve f_u = 40 kN/cm²
        // mas a conta só dá 95,8 com 45 kN/cm², que é o A572 Grau 50 da viga; com 40 seriam 85,1 kN.
        Assert.Equal(95.8, Beam("Pressão de contato na alma da viga").Value, 0.2);
    }

    /// <summary>
    /// Onde o Reação difere da fonte, e por quê. Corte do parafuso: a fonte usa 0,40·A_b·f_ub/γ_a2 = 69,3 kN (NBR
    /// 8800:2008); o Reação segue a NBR 8800:2024, com 0,45 no lugar de 0,40 (rosca no plano de corte), 12,5% a mais.
    /// Contato na cantoneira: a fonte toma ℓ_f = 40 − 22,5/2 = 28,75 mm com o furo acrescido dos 2 mm da área líquida
    /// (97,1 kN); o Reação usa o furo-padrão, d + 1,5 mm, e dá uns 3% a mais.
    /// </summary>
    [Fact]
    public void Diferencas_de_edicao_e_de_furo_ficam_explicadas()
    {
        Assert.Equal(69.31 * 0.45 / 0.40, Beam("Parafuso, por plano de corte").Value, 0.7);
        var angle = Beam("Pressão de contato na cantoneira").Value;
        Assert.InRange(angle / 97.11, 1.02, 1.04);
    }
}
