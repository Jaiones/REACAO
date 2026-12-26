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

    /// <summary>
    /// Gerdau, tabela LMPA (p. 131), W 460 × 89,0: chapa de cabeça estendida A36 de 31,5 × 220 × 563 mm, seis parafusos de
    /// 1" A325 (gabarito 110 mm; duas linhas tracionadas a 40 mm da mesa, por fora e por dentro, e a terceira junto da mesa
    /// comprimida), soldas de penetração total, sem força normal: M_R,d = 401 kN·m. O exemplo 6.3.1 do manual (p. 113) usa a
    /// mesma linha. O manual leva os quatro parafusos tracionados com o braço H − t_f (até 4·T·(H − t_f) = 414 kN·m, item
    /// 6.4). O Reação usa o método dos componentes (6.2.7.2): a linha de fora rompe nos parafusos (2·F_t,Rd) e a de dentro
    /// fica limitada à distribuição triangular a partir dela, F_1·h_2/h_1, por isso dá 391 kN·m, 0,975 da tabela. Só o lado
    /// da viga: o pilar fica de fora, como na nota 3 da tabela.
    /// </summary>
    [Fact]
    public void Chapa_estendida_fica_perto_da_tabela_LMPA()
    {
        var t = 0.75 * Math.PI * 0.0254 * 0.0254 / 4 * 825e3 / 1.35; // 6.3.3.1, A325 de 1"
        var j = new EndPlateMomentDesign.Joint(Depth: 0.463, BeamWidth: 0.192, BeamFlange: 0.0177, BeamWeb: 0.0105, BeamFy: 345e3,
            BeamMoment: 627, PlateWidth: 0.220, PlateThickness: 0.0315, PlateFy: 250e3, Extension: 0.080, Below: 0.020,
            FlangeWeld: 0.0177, WebWeld: 0.0105, Gauge: 0.110, BoltTension: t, HeadWidth: EndPlateMomentDesign.Washer(0.0254),
            Rows: [-0.040, 0.040, 0.463 - 0.0177 - 0.040], Column: null, BoltDiameter: 0.0254);
        var r = EndPlateMomentDesign.Resistance(j);
        Assert.Equal(2 * t, r.RowForces[0], 0.5);
        Assert.Equal(r.RowForces[0] * r.Levers[1] / r.Levers[0], r.RowForces[1], 0.5);
        Assert.InRange(r.Moment / 401, 0.96, 0.99);
        Assert.True(r.Moment < 4 * t * (0.463 - 0.0177));
    }

    /// <summary>
    /// Soldas da viga na chapa pelo método elástico das linhas de solda: a mesma ligação da LMPA com filetes de 8 mm nas
    /// mesas e 6 mm na alma, M = 300 kN·m e V = 100 kN. Gargantas 0,7071·a; I_w = 2·b_f·a_f·d²/4 + 2·a_w·L³/12 com
    /// L = d − 2·t_f = 427,6 mm: 1,717·10⁻⁴ m⁴. Mesa: 300·0,2315/I_w = 404 MPa; f_w,Rd = 0,6·485/1,35 = 215,6 MPa
    /// (NBR 8800 6.2.5.1, Tabela 8): 1,88. A Gerdau usa penetração total, que esta conta não cobre.
    /// </summary>
    [Fact]
    public void Soldas_de_filete_da_chapa_estendida_pela_linha_de_solda()
    {
        var t = 0.75 * Math.PI * 0.0254 * 0.0254 / 4 * 825e3 / 1.35;
        var j = new EndPlateMomentDesign.Joint(Depth: 0.463, BeamWidth: 0.192, BeamFlange: 0.0177, BeamWeb: 0.0105, BeamFy: 345e3,
            BeamMoment: 627, PlateWidth: 0.220, PlateThickness: 0.0315, PlateFy: 250e3, Extension: 0.080, Below: 0.020,
            FlangeWeld: 0.008, WebWeld: 0.006, Gauge: 0.110, BoltTension: t, HeadWidth: EndPlateMomentDesign.Washer(0.0254),
            Rows: [-0.040, 0.040, 0.463 - 0.0177 - 0.040], Column: null, BoltDiameter: 0.0254, WeldStrength: 485e3);
        var weld = EndPlateMomentDesign.Resistance(j, 300, shear: 100).Trail.All().Single(s => s.Id == "ligacao.momento.solda");
        Assert.Equal(1.877, weld.Value, 0.005);
        Assert.StartsWith("Soldas da viga na chapa: filete da mesa", weld.Title, StringComparison.Ordinal);
        Assert.False(weld.Verdict!.Ok);
    }
}
