using Reacao.Codes.Trail;
using Reacao.Connections.Design;
using Reacao.Core.Model;
using Xunit;

namespace Reacao.Connections.Tests;

/// <summary>
/// Resistências de cálculo das ligações flexíveis contra as tabelas do Manual de Ligações para Estruturas de Aço da Gerdau
/// (NBR 8800:2008; aço da viga ASTM A572 Grau 50, chapas e cantoneiras A36, parafusos A325 com rosca no plano de corte,
/// eletrodo E70XX). A cortante resistente do Reação é achada por bisseção sobre a verificação montada. Onde o método do
/// manual e o do Reação diferem, o teste mostra a diferença e de onde ela vem.
/// </summary>
public class GerdauConnectionTablesTests
{
    private const string Beam = "ASTM A572 Grau 50";
    private const double D34 = 0.01905; // 3/4"

    private static double Capacity(Func<double, CalcStep> check)
    {
        double lo = 1, hi = 1000;
        for (var i = 0; i < 50; i++)
        {
            var m = (lo + hi) / 2;
            if (check(m).Verdict!.Ok) lo = m;
            else hi = m;
        }

        return lo;
    }

    private static IEnumerable<string> Failing(CalcStep root) =>
        root.All().Where(s => s.Verdict is { Ok: false } && s.Steps.Count == 0).Select(s => s.Title);

    /// <summary>
    /// Gerdau, tabela LCHE 20-B (p. 70): chapa de extremidade 200 × 155 × 6,3, quatro parafusos de 3/4" (gabarito 120 mm,
    /// passo 75 mm, 40 mm às bordas), filetes de 5 mm na alma, sem força normal. Nos W 250 a tabela é governada pelo
    /// cisalhamento da alma da viga na altura da chapa, 0,6·f_y·L·t_w/1,1 (NBR 8800 6.5.5), e o Reação chega ao mesmo.
    /// </summary>
    [Theory]
    [InlineData(0.0048, 140)] // W 250 × 17,9
    [InlineData(0.0058, 169)] // W 250 × 22,3
    [InlineData(0.0064, 187)] // W 250 × 28,4 (o exemplo 4.3 do manual, p. 65, usa esta linha)
    [InlineData(0.0066, 191)] // W 250 × 38,5
    public void Chapa_de_extremidade_confere_a_tabela_LCHE_20_B(double tw, double table)
    {
        var c = new EndPlateConnection(1, 1, 1, 2, SupportFace.ColumnFlange, new ConnectionPlate(0.0063, 0.200, 0.155, "ASTM A36"),
            new BoltGroup(D34, "ASTM F3125 A325", 2, 2, 0.075, 0.120, 0.040, 0.040), new FilletWeld(0.005, 0.001, 485e3), new FilletWeld(0.005, 0.155, 485e3));
        CalcStep Check(double v) => EndPlateDesign.Check(c, tw, Beam, 0.0095, Beam, v);
        var v = Capacity(Check);
        Assert.Equal(table, v, table * 0.01);
        Assert.Equal(["Cisalhamento da alma da viga junto à solda"], Failing(Check(v * 1.001)));
    }

    /// <summary>
    /// Gerdau, tabela LCPP 30-B (p. 33): duas cantoneiras L 76 × 76 × 6,4 × 230 parafusadas nas duas abas, três parafusos
    /// de 3/4" a 75 mm, 40 mm às bordas, gabarito de 45 mm, viga sem recorte. A tabela é governada pela pressão de contato
    /// na alma da viga, 3·2,4·d·t_w·f_u/1,35, com a cortante dividida igualmente entre os parafusos. O Reação leva também a
    /// excentricidade e₂ = 45 mm da linha de parafusos à face das cantoneiras (Pfeil, 8. ed., problema 9.10.2): o parafuso
    /// mais solicitado leva √[(V/3)² + (V·e₂·p/(2p²))²] = 0,448·V em vez de V/3, e a resistência fica em
    /// (1/3)/0,448 = 0,744 da tabela, a favor da segurança. A pressão de contato por parafuso é a mesma do manual.
    /// </summary>
    [Theory]
    [InlineData(0.0058, 265)] // W 360 × 32,9
    [InlineData(0.0065, 297)] // W 360 × 39,0
    [InlineData(0.0072, 329)] // W 360 × 51,0 (o exemplo 3.3.1 do manual, p. 22, usa esta viga)
    public void Cantoneiras_conferem_a_tabela_LCPP_30_B_com_a_excentricidade(double tw, double table)
    {
        var bolts = new BoltGroup(D34, "ASTM F3125 A325", 3, 1, 0.075, 0, 0.040, 0.031);
        var c = new DoubleAngleConnection(1, 1, 1, 2, SupportFace.ColumnFlange, new AngleCleat(0.076, 0.076, 0.0064, 0.230, "ASTM A36"), bolts, bolts);
        CalcStep Check(double v) => DoubleAngleDesign.Check(c, tw, Beam, 0.0156, Beam, v);
        var v = Capacity(Check);
        var web = Check(v).All().Single(s => s.Title == "Pressão de contato na alma da viga");
        Assert.Equal(table, 3 * web.Value, table * 0.01); // a mesma pressão de contato do manual, por parafuso
        var factor = Math.Sqrt(1.0 / 9 + Math.Pow(0.045 * 0.075 / (2 * 0.075 * 0.075), 2));
        Assert.Equal(1.0 / 3 / factor, v / table, 0.005);
        Assert.Equal(["Pressão de contato na alma da viga"], Failing(Check(v * 1.001)));
    }

    /// <summary>
    /// Gerdau, tabelas LCHS 20-B (p. 101: dois parafusos de 3/4", 60 kN) e LCHS 30-B (p. 102: três de 3/4", 120 kN, a do
    /// exemplo 5.3 do manual, p. 96; p. 103: três de 7/8" com chapa de 8 mm, 144 kN): chapa simples de 115 mm (linha de
    /// parafusos a 75 mm da solda, 40 mm à ponta), passo 75 mm, 40 mm às bordas, viga W 310 × 21,0 (t_w = 5,1 mm). O manual
    /// leva a excentricidade pelo centro instantâneo de rotação (coeficientes da AISC, 13ª ed., Tab. 7-7); o Reação, pelo
    /// método elástico (Pfeil, item 3.4.2), que dá ao parafuso de canto mais força. Com dois parafusos os dois métodos
    /// quase coincidem; com três, o Reação fica de 7 a 8% abaixo da tabela, a favor da segurança, governado pela pressão de
    /// contato com rasgamento no furo junto à borda da chapa.
    /// </summary>
    [Theory]
    [InlineData(2, 0.0063, D34, 0.005, 60, 0.97, 1.0)]
    [InlineData(3, 0.0063, D34, 0.005, 120, 0.90, 0.95)]
    [InlineData(3, 0.008, 0.02223, 0.006, 144, 0.90, 0.95)]
    public void Chapa_simples_fica_um_pouco_abaixo_da_tabela_LCHS(int n, double t, double d, double leg, double table, double min, double max)
    {
        var height = 0.080 + (n - 1) * 0.075;
        var c = new ShearPlateConnection(1, 1, 1, 2, SupportFace.ColumnFlange, new ConnectionPlate(t, 0.115, height, "ASTM A36"),
            new BoltGroup(d, "ASTM F3125 A325", n, 1, 0.075, 0, 0.040, 0.040), new FilletWeld(leg, height, 485e3));
        CalcStep Check(double v) => ShearPlateDesign.Check(c, 0.0051, Beam, v, 0.303);
        var v = Capacity(Check);
        Assert.InRange(v / table, min, max);
        Assert.Equal(["Pressão de contato na chapa"], Failing(Check(v * 1.001)));
    }
}
