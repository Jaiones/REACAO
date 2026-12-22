using Reacao.Codes.Nbr;
using Reacao.Codes.Wind;
using Reacao.Core.Model;
using Xunit;

namespace Reacao.OpenFoam.Tests;

/// <summary>
/// Validação F.4 (ADR 0230, decisão 14) contra a ABNT NBR 6123:2023: prisma de 40 × 20 × 6 m com cobertura plana,
/// dividido num pano por zona da Tabela 6 (paredes: A1/B1 até x = 10 m, A2/B2 até a/2 = 20 m, A3/B3 além; C1/D1 até
/// b/2 = 10 m e C2/D2) e da Tabela 7 (cobertura a θ = 0°). O Ce da norma sai do gerador de casos do 5.1c com Cpi = 0;
/// o Cp do OpenFOAM, da ponte (malha grossa). Categoria III, V0 = 30 m/s.
/// Critério (fixado em 19/12/2026 com a rodada da OpenCFD v2506): mesmo sinal em todas as zonas; parede a barlavento
/// com Cp ≥ Ce − 0,05 (o CFD dá mais pressão, a favor da segurança); as demais zonas a até 0,35 do Ce. Resultados zona
/// a zona em docs/benchmarks.md, "Ponte OpenFOAM".
/// Roda só com REACAO_OPENFOAM e REACAO_OPENFOAM_VALIDACAO=1 (cerca de 15 min por direção em 4 núcleos).
/// </summary>
[Trait("Category", "OpenFoamValidacao")]
public class Nbr6123BenchmarkTests
{
    internal static StructuralModel Prism()
    {
        var m = new StructuralModel();
        var id = 0;
        Vector3 P(double x, double y, double z) => new(x, y, z);
        void Add(params Vector3[] p) => m.SetLoadPanel(new LoadPanel(++id, p));
        double[] xs = [0, 10, 20, 40], ys = [0, 10, 20];
        const double h = 6;
        for (var i = 0; i < 3; i++)
        {
            Add(P(xs[i], 0, 0), P(xs[i + 1], 0, 0), P(xs[i + 1], 0, h), P(xs[i], 0, h));
            Add(P(xs[i], 20, 0), P(xs[i], 20, h), P(xs[i + 1], 20, h), P(xs[i + 1], 20, 0));
        }

        for (var j = 0; j < 2; j++)
        {
            Add(P(0, ys[j], 0), P(0, ys[j], h), P(0, ys[j + 1], h), P(0, ys[j + 1], 0));
            Add(P(40, ys[j], 0), P(40, ys[j + 1], 0), P(40, ys[j + 1], h), P(40, ys[j], h));
        }

        for (var i = 0; i < 3; i++)
            for (var j = 0; j < 2; j++)
                Add(P(xs[i], ys[j], h), P(xs[i + 1], ys[j], h), P(xs[i + 1], ys[j + 1], h), P(xs[i], ys[j + 1], h));
        return m;
    }

    /// <summary>
    /// Galpão em L de 6 m de altura: 40 × 20 m menos o canto 20 × 10 m em x ≥ 20, y ≥ 10. Panos 1 a 6 são as paredes
    /// na ordem do contorno, a partir de y = 0 (6 é o oitão x = 0); o pano 7 é a cobertura plana inteira, côncava.
    /// O gerador do 5.1c trata a planta em L pelo retângulo envolvente (ADR 0120, decisão 11).
    /// </summary>
    internal static StructuralModel LPlan()
    {
        var m = new StructuralModel();
        var id = 0;
        const double h = 6;
        (double X, double Y)[] o = [(0, 0), (40, 0), (40, 10), (20, 10), (20, 20), (0, 20)];
        for (var i = 0; i < o.Length; i++)
        {
            var (a, b) = (o[i], o[(i + 1) % o.Length]);
            m.SetLoadPanel(new LoadPanel(++id, [new(a.X, a.Y, 0), new(b.X, b.Y, 0), new(b.X, b.Y, h), new(a.X, a.Y, h)]));
        }

        m.SetLoadPanel(new LoadPanel(++id, o.Select(p => new Vector3(p.X, p.Y, h)).ToArray()));
        return m;
    }

    /// <summary>
    /// Ce de cada pano pela norma (pressão externa, positiva empurrando para dentro), via gerador do 5.1c. O gerador põe
    /// q(z)·(Ce − Cpi) médio no pano, com q pela cota; rodando com Cpi = 0 e Cpi = 1, Ce = −L(0)/(L(1) − L(0)) sai sem
    /// depender do q do pano.
    /// </summary>
    internal static Dictionary<int, double> NormCe(StructuralModel m, double direction)
    {
        var g = WindCaseGenerator.Generate(m, Nbr6123.Edition2023, 30, 1, TerrainCategory.III, null, 3, [0.0, 1.0], [direction]);
        var at1 = g.Cases[1].Case.PanelLoads.ToDictionary(l => l.Panel, l => l.Value);
        return g.Cases[0].Case.PanelLoads.ToDictionary(l => l.Panel, l => -l.Value / (at1[l.Panel] - l.Value));
    }

    /// <summary>
    /// Zonas a barlavento de cada direção: no prisma, o oitão x = 0 (panos 7 e 9) a 0° e a parede y = 0 (1, 3, 5) a 90°;
    /// no L, o oitão x = 0 (pano 6) a 0° e a parede y = 0 (pano 1) a 90°.
    /// </summary>
    [Theory]
    [InlineData("prisma", 0.0, new[] { 7, 9 })]
    [InlineData("prisma", 90.0, new[] { 1, 3, 5 })]
    [InlineData("L", 0.0, new[] { 6 })]
    [InlineData("L", 90.0, new[] { 1 })]
    public async Task Prism_against_NBR_6123_tables_6_and_7(string shape, double direction, int[] windward)
    {
        var bashrc = Environment.GetEnvironmentVariable("REACAO_OPENFOAM");
        Assert.SkipWhen(string.IsNullOrWhiteSpace(bashrc) || Environment.GetEnvironmentVariable("REACAO_OPENFOAM_VALIDACAO") != "1",
            "Validação longa: precisa de REACAO_OPENFOAM e REACAO_OPENFOAM_VALIDACAO=1.");
        var installation = OpenFoamLocator.Locate(bashrc)!;
        var model = shape == "L" ? LPlan() : Prism();
        var foamCase = OpenFoamCaseBuilder.Build(model, Nbr6123.Edition2023, 30, 1, TerrainCategory.III, null, 3, direction, installation.Line, MeshLevel.Coarse);
        var dir = Path.Combine(Path.GetTempPath(), "reacao-of-validacao-" + Guid.NewGuid().ToString("N"));
        try
        {
            var run = await OpenFoamRunner.RunAsync(installation, foamCase, dir, TimeSpan.FromHours(1), TestContext.Current.CancellationToken);
            var ce = NormCe(model, direction);
            foreach (var k in run.Coefficients)
            {
                var norm = ce[k.Panel];
                Assert.True(Math.Sign(k.Cp) == Math.Sign(norm), $"Pano {k.Panel}: sinal do Cp {k.Cp:0.00} diferente do Ce {norm:0.00}.");
                if (windward.Contains(k.Panel)) Assert.True(k.Cp >= norm - 0.05, $"Pano {k.Panel} a barlavento: Cp {k.Cp:0.00} < Ce {norm:0.00}.");
                else Assert.True(Math.Abs(k.Cp - norm) <= 0.35, $"Pano {k.Panel}: Cp {k.Cp:0.00} contra Ce {norm:0.00}.");
            }
        }
        finally
        {
            if (Directory.Exists(dir)) Directory.Delete(dir, true);
        }
    }

    /// <summary>As zonas do prisma batem com a Tabela 6 da NBR 6123:2023 (h/b = 0,3 e a/b = 2) pelo gerador do 5.1c.</summary>
    [Fact]
    public void Prism_zones_follow_tables_6_and_7()
    {
        var m = Prism();
        var at0 = NormCe(m, 0);
        Assert.Equal([-0.8, -0.8, -0.4, -0.4, -0.2, -0.2, 0.7, -0.3, 0.7, -0.3, -0.8, -0.8, -0.4, -0.4, -0.2, -0.2],
            Enumerable.Range(1, 16).Select(i => Math.Round(at0[i], 6)).ToArray());
        var at90 = NormCe(m, 90);
        Assert.Equal([0.7, -0.5, 0.7, -0.5, 0.7, -0.5, -0.9, -0.9, -0.5, -0.5, -0.8, -0.4, -0.8, -0.4, -0.8, -0.4],
            Enumerable.Range(1, 16).Select(i => Math.Round(at90[i], 6)).ToArray());
    }
}
