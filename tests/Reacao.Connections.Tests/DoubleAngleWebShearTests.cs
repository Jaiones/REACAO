using Reacao.Connections.Design;
using Reacao.Core.Model;
using Xunit;

namespace Reacao.Connections.Tests;

public class DoubleAngleWebShearTests
{
    /// <summary>
    /// Alma da viga na linha dos parafusos das cantoneiras (NBR 8800 6.5.5): W 360 × 32,9 (d = 349 mm, t_w = 5,8 mm), MR250,
    /// três parafusos de 3/4" (furo 20,55 mm + 2 mm de 5.2.4 = 22,55 mm). A_g = 349·5,8 = 2024 mm², 0,6·A_g·f_y/1,10 =
    /// 276,0 kN; A_nv = (349 − 3·22,55)·5,8 = 1632 mm², 0,6·A_nv·f_u/1,35 = 290,1 kN. Com V = 200 kN, 200/276,0 = 0,725.
    /// </summary>
    [Fact]
    public void Cantoneiras_verificam_a_alma_da_viga_na_linha_dos_parafusos()
    {
        var bolts = new BoltGroup(0.01905, "ASTM F3125 A325", 3, 1, 0.075, 0, 0.040, 0.031);
        var c = new DoubleAngleConnection(1, 1, 1, 2, SupportFace.ColumnFlange, new AngleCleat(0.076, 0.076, 0.0064, 0.230, "ASTM A36"), bolts, bolts);
        var trail = DoubleAngleDesign.Check(c, 0.0058, "MR250", 0.0156, "MR250", 200, beamDepth: 0.349);
        var web = trail.All().Single(s => s.Title == "Cisalhamento da alma da viga");
        Assert.Equal(276.0, web.Value, 0.1);
        Assert.Equal(0.725, web.Verdict!.Utilization, 0.003);
        Assert.DoesNotContain(DoubleAngleDesign.Check(c, 0.0058, "MR250", 0.0156, "MR250", 200).All(), s => s.Title == "Cisalhamento da alma da viga");
    }
}
