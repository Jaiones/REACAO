using Reacao.Core.Model;
using Reacao.Editor.Reports;
using Xunit;

namespace Reacao.Editor.Tests;

/// <summary>
/// Capítulo do túnel virtual no memorial do projeto: prisma de 40 × 20 × 6 m (um pano por face) com Cp gravados no
/// arquivo a 0°. O Ce ao lado vem do gerador da NBR 6123:2023: parede a barlavento +0,7 e sotavento −0,3 (Tabela 6,
/// h/b = 0,3, a/b = 2, conferida em Nbr6123BenchmarkTests da ponte).
/// </summary>
public sealed class WindTunnelMemorialTests
{
    private static StructuralModel Prism()
    {
        var m = new StructuralModel();
        const double h = 6;
        (double X, double Y)[] o = [(0, 0), (40, 0), (40, 20), (0, 20)];
        for (var i = 0; i < 4; i++)
        {
            var (a, b) = (o[i], o[(i + 1) % 4]);
            m.SetLoadPanel(new LoadPanel(i + 1, [new(a.X, a.Y, 0), new(b.X, b.Y, 0), new(b.X, b.Y, h), new(a.X, a.Y, h)]));
        }

        m.SetLoadPanel(new LoadPanel(5, o.Select(p => new Vector3(p.X, p.Y, h)).ToArray()));
        m.Wind = new WindSettings { V0 = 30, Category = "III", S3Group = 3, Cpi = [0.2], Directions = [0] };
        return m;
    }

    [Fact]
    public void Chapter_lists_the_runs_and_puts_the_norm_beside_each_panel()
    {
        var m = Prism();
        Assert.Null(ProjectMemorial.WindTunnel(m));
        // Pano 4 (oitão x = 0) a barlavento; pano 2 (oitão x = 40) a sotavento com sinal trocado, para o destaque.
        m.WindTunnel = [new WindTunnelDirection(0, "OpenCfd v2506", 29.2, new WindTunnelMesh(1.5, 80, 30, 20, 2),
            [new(1, -0.5, 0.01), new(2, 0.1, 0.02), new(3, -0.5, 0.01), new(4, 0.86, 0.0), new(5, -0.6, 0.02)])];
        var chapter = ProjectMemorial.WindTunnel(m)!;
        Assert.Equal("Túnel virtual (OpenFOAM)", chapter.Title);
        Assert.Contains("80 × 30 × 20 células de 1,5 m", chapter.Tables[0].Rows[0]);
        var cp = chapter.Tables[1];
        Assert.Equal(["0°", "4", "+0,86", "0,00", "+0,70"], cp.Rows[3]);
        Assert.Equal(["0°", "2", "+0,10", "0,02", "−0,30"], cp.Rows[1]);
        Assert.Equal(new HashSet<int> { 1 }, cp.Failing);
        Assert.Contains(chapter.Paragraphs, p => p.Contains("Seção 1, Nota 4"));
        Assert.Contains(chapter.Paragraphs, p => p.Contains("diferença média por face foi de 0,16")); // margem contra ensaio real
    }
}
