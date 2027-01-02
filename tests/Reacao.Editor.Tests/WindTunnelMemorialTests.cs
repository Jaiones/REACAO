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

    /// <summary>
    /// Pano solto (mensagem "Panos soltos" gravada pela ponte): o Cp guardado é o líquido contra a normal do contorno.
    /// Desenhado nas duas ordens, o capítulo mostra o mesmo valor no sentido da tabela e não destaca a parede de barlavento.
    /// </summary>
    [Fact]
    public void Free_panel_reads_in_the_table_sign_whatever_the_outline_order()
    {
        var rows = new List<IReadOnlyList<string>>();
        foreach (var reversed in new[] { false, true })
        {
            var m = Prism();
            if (reversed) m.SetLoadPanel(new LoadPanel(4, m.FindLoadPanel(4)!.Outline.Reverse().ToList()));
            var net = reversed ? -1.28 : 1.28; // contorno original para fora: o líquido já está no sentido da tabela
            m.WindTunnel = [new WindTunnelDirection(0, "OpenCfd v2506", 29.2, new WindTunnelMesh(1.5, 80, 30, 20, 2),
                [new(1, -0.5, 0.01), new(2, -0.3, 0.02), new(3, -0.5, 0.01), new(4, net, 0.0), new(5, -0.6, 0.02)])
            {
                Messages = ["Panos soltos (ar dos dois lados: platibanda, marquise ou edificação aberta): 4. Na malha ganham 0.75 m de espessura."],
            }];
            var chapter = ProjectMemorial.WindTunnel(m)!;
            rows.Add(chapter.Tables[1].Rows[3]);
            Assert.DoesNotContain(3, chapter.Tables[1].Failing);
            Assert.Contains(chapter.Paragraphs, p => p.StartsWith("Pano solto", StringComparison.Ordinal));
        }

        Assert.Equal(rows[0], rows[1]);
        Assert.Equal(["0°", "4 (solto)", "+1,28", "0,00", "+0,70"], rows[0]);
    }

    /// <summary>
    /// Casos gerados com a tabela como piso (ponte OpenFOAM, opção tableFloor): a descrição lista os panos que ficaram com
    /// o Ce. O capítulo ganha a coluna "Carga aplicada": pano 2 nos dois Cpi, pano 3 só no Cpi −0,3, pano 4 só no caso
    /// alternativo "(OpenFOAM, tabela)", os outros do túnel.
    /// Projeto sem casos do túnel não ganha a coluna.
    /// </summary>
    [Fact]
    public void Chapter_says_which_panels_took_the_table_in_the_cases()
    {
        var m = Prism();
        m.WindTunnel = [new WindTunnelDirection(0, "OpenCfd v2506", 29.2, new WindTunnelMesh(1.5, 80, 30, 20, 2),
            [new(1, -0.5, 0.01), new(2, -0.1, 0.02), new(3, -0.5, 0.01), new(4, 0.86, 0.0), new(5, -0.6, 0.02)])];
        Assert.Equal(5, ProjectMemorial.WindTunnel(m)!.Tables[1].Header.Count);
        foreach (var (cpi, list) in new[] { (0.2, "2"), (-0.3, "2, 3") })
            m.AddLoadCase(new LoadCase($"Vento 0° Cpi {cpi} (OpenFOAM)")
            {
                Nature = LoadNature.Wind,
                WindOrigin = new WindCaseOrigin(0, cpi),
                Description = $"OpenFOAM v2506 (OpenCfd), gerado pelo Reação: vento a 0°. Ce da NBR 6123:2023 no lugar do túnel nos panos: {list}.",
            });
        m.AddLoadCase(new LoadCase("Vento 0° Cpi 0.2 (OpenFOAM, tabela)")
        {
            Nature = LoadNature.Wind,
            WindOrigin = new WindCaseOrigin(0, 0.2),
            Description = "OpenFOAM v2506 (OpenCfd). Alternativo ao caso sem \"tabela\": Ce da NBR 6123:2023 no caso alternativo, com o sinal da tabela nos panos: 4.",
        });
        var chapter = ProjectMemorial.WindTunnel(m)!;
        var cp = chapter.Tables[1];
        Assert.Equal("Carga aplicada", cp.Header[^1]);
        Assert.Equal(["túnel", "NBR 6123", "NBR 6123 (Cpi −0,3)", "túnel; NBR 6123 no caso alternativo", "túnel"], cp.Rows.Select(r => r[^1]));
        Assert.Contains(chapter.Paragraphs, p => p.Contains("(OpenFOAM, tabela)"));
        Assert.Contains(chapter.Paragraphs, p => p.Contains("|Ce − Cpi| > |Cp − Cpi|"));
    }
}
