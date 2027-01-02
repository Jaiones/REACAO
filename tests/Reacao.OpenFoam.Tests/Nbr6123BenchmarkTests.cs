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
    internal static StructuralModel LPlan() => FlatPlan([(0, 0), (40, 0), (40, 10), (20, 10), (20, 20), (0, 20)]);

    /// <summary>Planta em T: barra de 40 × 10 m em y ≤ 10 e haste de 10 × 20 m em 15 ≤ x ≤ 25; mesma numeração do L.</summary>
    internal static StructuralModel TPlan() => FlatPlan([(0, 0), (40, 0), (40, 10), (25, 10), (25, 30), (15, 30), (15, 10), (0, 10)]);

    /// <summary>Planta em U: 40 × 20 m com o pátio 20 × 12 m aberto para +y (10 ≤ x ≤ 30, y ≥ 8).</summary>
    internal static StructuralModel UPlan() => FlatPlan([(0, 0), (40, 0), (40, 20), (30, 20), (30, 8), (10, 8), (10, 20), (0, 20)]);

    /// <summary>Paredes de 6 m na ordem do contorno (anti-horário visto de cima), a partir de y = 0, e a cobertura plana num pano só.</summary>
    private static StructuralModel FlatPlan((double X, double Y)[] o)
    {
        var m = new StructuralModel();
        var id = 0;
        const double h = 6;
        for (var i = 0; i < o.Length; i++)
        {
            var (a, b) = (o[i], o[(i + 1) % o.Length]);
            m.SetLoadPanel(new LoadPanel(++id, [new(a.X, a.Y, 0), new(b.X, b.Y, 0), new(b.X, b.Y, h), new(a.X, a.Y, h)]));
        }

        m.SetLoadPanel(new LoadPanel(++id, o.Select(p => new Vector3(p.X, p.Y, h)).ToArray()));
        return m;
    }

    /// <summary>
    /// Galpão de 10·tramos × 20 m (três tramos por padrão) com tramos de a' = 10 m ao longo de x, calha a 6 m e cumeeira a 8 m (a geometria dos
    /// testes do gerador, Tabelas 10 e 12 da NBR 6123:2023), fechado para o CFD: panos 1 e 2 são os oitões y = 0 e
    /// y = 20, recortados pelo perfil do telhado; 3 e 4 as paredes x = 0 e x = 10·tramos; de 10 em diante as águas na ordem de x.
    /// Simétrico: duas águas por tramo. Shed: água subindo para +x e face vertical de 6 a 8 m no fim de cada tramo.
    /// </summary>
    internal static StructuralModel MultiSpan(bool shed, int spans = 3)
    {
        var m = new StructuralModel();
        var top = new List<(double X, double Z)> { (0, 6) };
        for (var k = 0; k < spans; k++)
        {
            var x = 10.0 * k;
            if (shed) top.AddRange([(x + 10, 8), (x + 10, 6)]);
            else top.AddRange([(x + 5, 8), (x + 10, 6)]);
        }

        if (shed) top.RemoveAt(top.Count - 1); // o oitão sobe direto de (10·tramos, 0) a (10·tramos, 8), sem vértice alinhado
        var front = new List<Vector3> { new(0, 0, 0), new(10 * spans, 0, 0) };
        front.AddRange(Enumerable.Reverse(top).Select(t => new Vector3(t.X, 0, t.Z)));
        m.SetLoadPanel(new LoadPanel(1, front.ToArray()));
        m.SetLoadPanel(new LoadPanel(2, Enumerable.Reverse(front).Select(v => v with { Y = 20 }).ToArray()));
        m.SetLoadPanel(new LoadPanel(3, [new(0, 20, 0), new(0, 0, 0), new(0, 0, 6), new(0, 20, 6)]));
        m.SetLoadPanel(new LoadPanel(4, [new(10 * spans, 0, 0), new(10 * spans, 20, 0), new(10 * spans, 20, 6), new(10 * spans, 0, 6)]));
        for (var k = 0; k < spans; k++)
        {
            var x = 10.0 * k;
            if (shed)
            {
                m.SetLoadPanel(new LoadPanel(10 + 2 * k, [new(x, 0, 6), new(x + 10, 0, 8), new(x + 10, 20, 8), new(x, 20, 6)]));
                m.SetLoadPanel(new LoadPanel(11 + 2 * k, [new(x + 10, 0, 6), new(x + 10, 20, 6), new(x + 10, 20, 8), new(x + 10, 0, 8)]));
            }
            else
            {
                m.SetLoadPanel(new LoadPanel(10 + 2 * k, [new(x, 0, 6), new(x + 5, 0, 8), new(x + 5, 20, 8), new(x, 20, 6)]));
                m.SetLoadPanel(new LoadPanel(11 + 2 * k, [new(x + 5, 0, 8), new(x + 10, 0, 6), new(x + 10, 20, 6), new(x + 5, 20, 8)]));
            }
        }

        return m;
    }

    /// <summary>
    /// Prisma de 40 × 20 × 6 m (panos 1 a 4 nas paredes, na ordem do contorno a partir de y = 0, e 5 na cobertura) com
    /// platibanda de 1 m nas quatro bordas (panos 6 a 9, mesma ordem) ou com marquise de 20 × 3 m a 4 m de altura na
    /// fachada y = 0 (pano 6). Os panos acrescentados têm ar dos dois lados.
    /// </summary>
    internal static StructuralModel WithParapetOrCanopy(bool parapet)
    {
        var m = new StructuralModel();
        var id = 0;
        const double h = 6;
        (double X, double Y)[] o = [(0, 0), (40, 0), (40, 20), (0, 20)];
        for (var i = 0; i < 4; i++)
        {
            var (a, b) = (o[i], o[(i + 1) % 4]);
            m.SetLoadPanel(new LoadPanel(++id, [new(a.X, a.Y, 0), new(b.X, b.Y, 0), new(b.X, b.Y, h), new(a.X, a.Y, h)]));
        }

        m.SetLoadPanel(new LoadPanel(++id, o.Select(p => new Vector3(p.X, p.Y, h)).ToArray()));
        if (parapet)
        {
            for (var i = 0; i < 4; i++)
            {
                var (a, b) = (o[i], o[(i + 1) % 4]);
                m.SetLoadPanel(new LoadPanel(++id, [new(a.X, a.Y, h), new(b.X, b.Y, h), new(b.X, b.Y, h + 1), new(a.X, a.Y, h + 1)]));
            }
        }
        else
        {
            m.SetLoadPanel(new LoadPanel(++id, [new(10, 0, 4), new(10, -3, 4), new(30, -3, 4), new(30, 0, 4)]));
        }

        return m;
    }

    /// <summary>
    /// Ce de cada pano pela norma (pressão externa, positiva empurrando para dentro), via gerador do 5.1c. O gerador põe
    /// q(z)·(Ce − Cpi) médio no pano, com q pela cota; rodando com Cpi = 0 e Cpi = 1, Ce = −L(0)/(L(1) − L(0)) sai sem
    /// depender do q do pano.
    /// </summary>
    internal static Dictionary<int, double> NormCe(StructuralModel m, double direction)
    {
        // Um Cpi por chamada: com os dois juntos, o caso " canto" das plantas L/T/U (ADR 0120 dec. 11) entra entre eles.
        Dictionary<int, double> Loads(double cpi) => WindCaseGenerator.Generate(m, Nbr6123.Edition2023, 30, 1, TerrainCategory.III, null, 3, [cpi], [direction])
            .Cases[0].Case.PanelLoads.ToDictionary(l => l.Panel, l => l.Value);
        var (at0, at1) = (Loads(0), Loads(1));
        return at0.ToDictionary(l => l.Key, l => -l.Value / (at1[l.Key] - l.Value));
    }

    /// <summary>
    /// Zonas a barlavento de cada direção: no prisma, o oitão x = 0 (panos 7 e 9) a 0° e a parede y = 0 (1, 3, 5) a 90°;
    /// no L, o oitão x = 0 (pano 6) a 0° e a parede y = 0 (pano 1) a 90°. T, U e telhados múltiplos ("T", "U",
    /// "múltiplo", "shed") rodam pelo mesmo teste, mas saem do critério em panos onde o gerador erra (benchmarks.md).
    /// </summary>
    [Theory]
    [InlineData("prisma", 0.0, new[] { 7, 9 })]
    [InlineData("prisma", 90.0, new[] { 1, 3, 5 })]
    [InlineData("L", 0.0, new[] { 6 }, new[] { 3, 4, 7 })]
    [InlineData("L", 90.0, new[] { 1 }, new[] { 3 })]
    public async Task Prism_against_NBR_6123_tables_6_and_7(string shape, double direction, int[] windward, int[]? conservative = null)
    {
        var bashrc = Environment.GetEnvironmentVariable("REACAO_OPENFOAM");
        Assert.SkipWhen(string.IsNullOrWhiteSpace(bashrc) || Environment.GetEnvironmentVariable("REACAO_OPENFOAM_VALIDACAO") != "1",
            "Validação longa: precisa de REACAO_OPENFOAM e REACAO_OPENFOAM_VALIDACAO=1.");
        var installation = OpenFoamLocator.Locate(bashrc)!;
        var model = shape switch { "L" => LPlan(), "T" => TPlan(), "U" => UPlan(), "múltiplo" => MultiSpan(false), "shed" => MultiSpan(true), _ => Prism() };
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
                // Canto reentrante do L (ADR 0120 dec. 11): o gerador dá às paredes do canto a maior sucção das paredes (−0,80
                // a −0,90) e à cobertura inteira a maior sucção da tabela (−0,80), de propósito acima do túnel (paredes −0,14
                // a −0,46, cobertura −0,43 a 0°); nesses panos só se exige que o túnel não passe do gerador.
                else if (conservative?.Contains(k.Panel) == true) Assert.True(k.Cp >= norm - 0.05, $"Pano {k.Panel}: Cp {k.Cp:0.00} passa do Ce {norm:0.00}.");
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
