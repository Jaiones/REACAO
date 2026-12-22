using Reacao.Catalogs.Profiles;
using static Reacao.Catalogs.Tests.Check;

namespace Reacao.Catalogs.Tests;

/// <summary>
/// Cantoneiras de abas desiguais da série americana contra a tabela publicada.
/// Fonte: AISC, Steel Construction Manual, 16ª ed. (2023), Tabela 1-7 (Angles), valores da AISC Shapes Database
/// v16.0. O catálogo guarda só as cotas; a tolerância cobre o raio das pontas, que a AISC não publica (r2 = r1/2), e o
/// arredondamento da tabela a três algarismos.
/// </summary>
public class AiscAngleTests
{
    private const double In = 0.0254;

    [Theory]
    // Designação, A (in²), Ix (in⁴), Iy (in⁴), rz (in), tg α, x̄ (in), ȳ (in).
    [InlineData("L 8 x 6 x 1", 13.1, 80.9, 38.8, 1.28, 0.542, 1.65, 2.65)]
    [InlineData("L 6 x 4 x 1/2", 4.75, 17.3, 6.22, 0.864, 0.440, 0.981, 1.98)]
    [InlineData("L 4 x 3 x 3/8", 2.49, 3.94, 1.89, 0.636, 0.551, 0.775, 1.27)]
    [InlineData("L 3 x 2 x 1/4", 1.20, 1.09, 0.390, 0.431, 0.437, 0.487, 0.980)]
    public void Propriedades_contra_a_tabela_1_7(string designation, double a, double ix, double iy, double rz, double tan, double x, double y)
    {
        var p = ProfileCatalogs.AiscAngles.Find(designation);
        Assert.Equal("EUA", ProfileCatalogs.AiscAngles.Origin);
        var q = p.Properties;
        Near(a * In * In, q.Area, 0.02);
        Near(ix * Math.Pow(In, 4), q.Ix, 0.03);
        Near(iy * Math.Pow(In, 4), q.Iy, 0.03);
        Near(rz * In, q.Rmin, 0.02);
        Near(tan, Math.Abs(Math.Tan(q.PrincipalAngle)), 0.02);
        Near(x * In, q.CentroidX, 0.02);
        Near(y * In, q.CentroidY, 0.02);
    }

    [Fact]
    public void Serie_inteira_contra_a_base_AISC()
    {
        // AISC Shapes Database v16.0, as 76 cantoneiras do catálogo (A em in², Ix, Iy e Iz em in⁴), lidas da base do
        // pacote efficalc 1.2.7 (licença MIT). Com r2 = r1/2: A até 1,5 %, Ix e Iy até 3 % (abaixo nas abas finas),
        // Iz até 3,7 % acima (com r2 = 0 a inércia mínima chegava a 8,8 % acima, contra a segurança na flambagem).
        var table = TestData.Table("aisc-cantoneiras-tabela.json");
        Assert.Equal(76, table.Count);
        foreach (var p in ProfileCatalogs.AiscAngles.Profiles)
        {
            var (tab, q) = (table[p.Designation], p.Properties);
            Near(tab["A"] * In * In, q.Area, 0.016);
            Near(tab["Ix"] * Math.Pow(In, 4), Math.Max(q.Ix, q.Iy), 0.03);
            Near(tab["Iy"] * Math.Pow(In, 4), Math.Min(q.Ix, q.Iy), 0.03);
            Near(tab["Iz"] * Math.Pow(In, 4), q.I2, 0.038);
        }
    }
}
