using Reacao.Catalogs.Profiles;
using Reacao.Catalogs.Sections;
using Xunit;

namespace Reacao.Catalogs.Tests;

/// <summary>
/// Contorno público das seções (issue #25, parte 1). O contorno é o mesmo polígono de onde saem as propriedades, então
/// a área e o centroide dele conferem com os valores calculados (fórmula do polígono, teorema de Green; ver Outline).
/// </summary>
public class SectionContourTests
{
    private static (double Area, double Sx, double Sy) Moments(SectionContour c)
    {
        double a = 0, sx = 0, sy = 0;
        foreach (var loop in c.Loops)
        {
            var p = loop.Points;
            for (var i = 0; i < p.Count; i++)
            {
                var (x0, y0) = p[i];
                var (x1, y1) = p[(i + 1) % p.Count];
                var cross = x0 * y1 - x1 * y0;
                a += cross / 2;
                sx += (y0 + y1) * cross / 6;
                sy += (x0 + x1) * cross / 6;
            }
        }

        return (a, sx, sy);
    }

    [Fact]
    public void Todo_perfil_dos_catalogos_tem_contorno_com_a_area_e_o_centroide_das_propriedades()
    {
        var count = 0;
        foreach (var profile in ProfileCatalogs.All.SelectMany(c => c.Profiles))
        {
            var p = profile.Properties;
            var contour = p.Contour;
            Assert.NotNull(contour);
            var (area, sx, sy) = Moments(contour);
            var size = Math.Max(p.Width, p.Height);

            // Tubos e barras redondas: o círculo do desenho tem 128 lados (erro de área ≈ (2π/128)²/6 ≈ 4·10⁻⁴).
            var tolerance = contour.Loops.Any(l => l.Points.Count == 128) ? 1e-3 : 1e-9;
            Assert.True(Math.Abs(area - p.Area) <= tolerance * p.Area, $"{profile.Designation}: área {area} × {p.Area}");
            Assert.True(Math.Abs(sx) <= 1e-9 * p.Area * size, $"{profile.Designation}: centroide em y fora da origem");
            Assert.True(Math.Abs(sy) <= 1e-9 * p.Area * size, $"{profile.Designation}: centroide em x fora da origem");

            // O retângulo envolvente do contorno é o das propriedades (os pontos intermediários dos arcos ficam num
            // raio corrigido, por isso a folga de 0,5%).
            var xs = contour.Loops.SelectMany(l => l.Points).Select(q => q.X).ToArray();
            var ys = contour.Loops.SelectMany(l => l.Points).Select(q => q.Y).ToArray();
            Assert.True(Math.Abs(xs.Max() - xs.Min() - p.Width) <= 5e-3 * p.Width, $"{profile.Designation}: largura");
            Assert.True(Math.Abs(ys.Max() - ys.Min() - p.Height) <= 5e-3 * p.Height, $"{profile.Designation}: altura");
            count++;
        }

        Assert.Equal(5258, count);
    }

    [Fact]
    public void Perfil_W_laminado_tem_os_raios_de_concordancia_e_o_centroide_na_meia_altura()
    {
        // Gerdau W 310 x 38,7: d = 310 mm, bf = 165 mm, com raio de concordância alma-mesa.
        var profile = ProfileCatalogs.Gerdau.Find("W 310 x 38,7");
        var contour = profile.Properties.Contour!;
        var loop = Assert.Single(contour.Loops);
        Assert.False(loop.IsHole);
        Assert.True(loop.SignedArea > 0);
        Assert.True(loop.Points.Count > 12, "sem os arcos dos raios de concordância");
        Assert.Equal(0.310 / 2, loop.Points.Max(q => q.Y), 9);
        Assert.Equal(-0.310 / 2, loop.Points.Min(q => q.Y), 9);
        Assert.Equal(0.165 / 2, loop.Points.Max(q => q.X), 9);
    }

    [Fact]
    public void Tubo_retangular_tem_furo_no_sentido_horario()
    {
        var tube = new RectangularTubeSection(0.1, 0.05, 0.004);
        var contour = tube.Properties.Contour!;
        Assert.Equal(2, contour.Loops.Count);
        Assert.Single(contour.Loops, l => l.IsHole && l.SignedArea < 0);
        Assert.Single(contour.Loops, l => !l.IsHole && l.SignedArea > 0);
        Assert.Equal(tube.Properties.Area, contour.Area, 12);
    }

    [Fact]
    public void Secoes_de_formula_fechada_tambem_tem_contorno()
    {
        var rectangle = new RectangleSection(0.2, 0.5).Properties;
        Assert.Equal(0.1, rectangle.Contour!.Area, 12);
        Assert.Equal(0.25, rectangle.Contour.Loops[0].Points.Max(q => q.Y), 12);

        var circle = new CircleSection(0.3).Properties;
        Assert.Equal(circle.Area, circle.Contour!.Area, 3);

        var pipe = new CircularTubeSection(0.2, 0.01).Properties;
        Assert.Equal(2, pipe.Contour!.Loops.Count);
        Assert.True(Math.Abs(pipe.Contour.Area - pipe.Area) <= 1e-3 * pipe.Area);
    }

    [Fact]
    public void Contorno_recusa_laco_com_orientacao_errada()
    {
        var clockwise = new ContourLoop([(0, 0), (0, 1), (1, 1), (1, 0)], IsHole: false);
        Assert.Throws<ArgumentException>(() => new SectionContour([clockwise]));
    }
}
