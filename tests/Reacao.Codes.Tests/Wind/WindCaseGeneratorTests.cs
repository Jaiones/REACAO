using Reacao.Codes.Nbr;
using Reacao.Codes.Wind;
using Reacao.Core.Model;

namespace Reacao.Codes.Tests.Wind;

/// <summary>
/// Casos de vento sobre os panos (5.1c, ADR 0120) num galpão de 40 × 20 m (lado maior em X), beiral a 6 m e cumeeira
/// a 8 m (θ = atan(2/10) = 11,31°). Conta à mão com a ABNT NBR 6123:2023: V0 = 30 m/s, S1 = 1, categoria III,
/// classe B (maior dimensão 40 m), S2 = 0,94·0,98·(8/10)^0,105 = 0,89987 (5.3.3, Tabelas 1 e 2), S3 = 1,00 (grupo 3,
/// Tabela 4); Vk = 26,996 m/s e q = 0,613·Vk² = 0,446745 kN/m² (4.2). h/b = 6/20 = 0,3 e a/b = 2: Tabela 6, linha
/// h/b ≤ 1/2 e 2 ≤ a/b ≤ 4; Tabela 7, h/b ≤ 1/2, EFI entre 10° e 15°: −1,2 + (1,31/5)·0,2 = −1,1476.
/// </summary>
public class WindCaseGeneratorTests
{
    private const double Q = 0.446745;

    /// <summary>
    /// q médio numa parede de 0 a 6 m: S2 = 0,94·0,98·(max(z, 5)/10)^0,105, então a média de S2² vale
    /// (0,94·0,98)²·[5·0,5^0,21 + 10/1,21·(0,6^1,21 − 0,5^1,21)]/6; q = 0,613·(30·S2)²/1000.
    /// </summary>
    private static readonly double QWall = 0.613 * 900 / 1000 * Math.Pow(0.94 * 0.98, 2)
        * (5 * Math.Pow(0.5, 0.21) + 10 / 1.21 * (Math.Pow(0.6, 1.21) - Math.Pow(0.5, 1.21))) / 6;

    private static StructuralModel Shed()
    {
        var model = new StructuralModel();
        Vector3 P(double x, double y, double z) => new(x, y, z);
        model.SetLoadPanel(new LoadPanel(1, [P(0, 0, 0), P(40, 0, 0), P(40, 0, 6), P(0, 0, 6)]));          // parede y = 0
        model.SetLoadPanel(new LoadPanel(2, [P(0, 20, 0), P(0, 20, 6), P(40, 20, 6), P(40, 20, 0)]));      // parede y = 20
        model.SetLoadPanel(new LoadPanel(3, [P(0, 0, 0), P(0, 0, 6), P(0, 10, 8), P(0, 20, 6), P(0, 20, 0)])); // oitão x = 0
        model.SetLoadPanel(new LoadPanel(4, [P(40, 0, 0), P(40, 20, 0), P(40, 20, 6), P(40, 10, 8), P(40, 0, 6)])); // oitão x = 40
        model.SetLoadPanel(new LoadPanel(5, [P(0, 0, 6), P(40, 0, 6), P(40, 10, 8), P(0, 10, 8)]));        // água y = 0 a 10
        model.SetLoadPanel(new LoadPanel(6, [P(0, 10, 8), P(40, 10, 8), P(40, 20, 6), P(0, 20, 6)]));      // água y = 10 a 20
        return model;
    }

    private static WindGeneration Run(StructuralModel model, params double[] cpi) =>
        WindCaseGenerator.Generate(model, Nbr6123.Edition2023, 30, 1, TerrainCategory.III, null, 3, cpi);

    // Pressão no sentido da normal externa do pano (positiva = sai da edificação, sucção).
    private static double Outward(StructuralModel model, LoadCase load, int panel, Vector3 center)
    {
        var p = model.FindLoadPanel(panel)!;
        var n = PlaneGeometry.Normal(p.Outline);
        var c = p.Outline.Aggregate(Vector3.Zero, (s, v) => s + v) * (1.0 / p.Outline.Count);
        var outward = p.Outline.All(v => Math.Abs(v.Z - p.Outline[0].Z) < 1e-9) || Math.Abs(n.Z) > 0.05
            ? (n.Z >= 0 ? n : n * -1)
            : (Vector3.Dot(n, c - center) >= 0 ? n : n * -1);
        var load1 = load.PanelLoads.Single(l => l.Panel == panel);
        return load1.Value * Vector3.Dot(n, outward);
    }

    [Fact]
    public void DynamicPressureAndCaseCount()
    {
        var g = Run(Shed(), 0.2, -0.3);
        Assert.Equal(Q, g.DynamicPressure, 4);
        Assert.Equal(8, g.Cases.Count);
        Assert.All(g.Cases, c => Assert.Equal(LoadNature.Wind, c.Case.Nature));
        Assert.All(g.Cases, c => Assert.Equal(6, c.Case.PanelLoads.Count));
        Assert.DoesNotContain(g.Warnings, w => w.StartsWith("DADOS_A_CONFERIR"));
    }

    /// <summary>
    /// Vento a 90° (+Y, perpendicular à cumeeira, α = 90°), Cpi = −0,3: parede de barlavento A = +0,7 → empurra para
    /// dentro (0,7 + 0,3)·q; sotavento B = −0,5 → (−0,5 + 0,3)·q de sucção, com o q médio da parede (q varia com a cota);
    /// água de barlavento EFI = −1,1476 e de sotavento GHJ = −0,4, com q no topo. O oitão cruza C1 (até min(2h, b/2) =
    /// 10 m do barlavento) e C2 meio a meio: Ce médio = (−0,9 − 0,5)/2 = −0,7, com q entre o da parede e o do topo.
    /// </summary>
    // Avisos saem com vírgula decimal mesmo numa máquina com cultura invariante (pedido da Interface B, memoriais).
    [Fact]
    public void WarningsUseDecimalComma()
    {
        var before = System.Globalization.CultureInfo.CurrentCulture;
        try
        {
            System.Globalization.CultureInfo.CurrentCulture = System.Globalization.CultureInfo.InvariantCulture;
            var g = Run(Shed(), 0.2, -0.3);
            var q = Assert.Single(g.Warnings, w => w.StartsWith("q = "));
            Assert.StartsWith($"q = {Q.ToString("0.###", System.Globalization.CultureInfo.GetCultureInfo("pt-BR"))} kN/m²", q);
            Assert.Contains(",", q.Split(' ')[2]);
        }
        finally
        {
            System.Globalization.CultureInfo.CurrentCulture = before;
        }
    }

    [Fact]
    public void WindPerpendicularToRidge()
    {
        var model = Shed();
        var center = new Vector3(20, 10, 4);
        var load = Run(model, -0.3).Cases.Single(c => c.Direction == 90).Case;
        Assert.Equal(-(0.7 + 0.3) * QWall, Outward(model, load, 1, center), 3);
        Assert.Equal(-(-0.5 + 0.3) * QWall, Outward(model, load, 2, center), 3);
        Assert.Equal(-(-1.1476 + 0.3) * Q, Outward(model, load, 5, center), 4);
        Assert.Equal(-(-0.4 + 0.3) * Q, Outward(model, load, 6, center), 4);
        Assert.InRange(Outward(model, load, 3, center), -(-0.7 + 0.3) * QWall - 1e-3, -(-0.7 + 0.3) * Q + 1e-3);
    }

    /// <summary>
    /// Vento a 180° (−X, ao longo da cumeeira, α = 0°), Cpi = 0: oitão x = 40 de barlavento C = +0,7, oitão x = 0 de
    /// sotavento D = −0,3. Paredes laterais e águas cruzam as zonas ao longo de X: x = min(max(b/3, a/4), 2h) = 10 m, então
    /// 10 m em A1/EG, 10 m em A2/FH e 20 m em A3/IJ; Ce médio = (10·A1 + 10·A2 + 20·A3)/40 (Tabelas 6 e 7).
    /// </summary>
    [Fact]
    public void WindAlongRidge()
    {
        var model = Shed();
        var center = new Vector3(20, 10, 4);
        var load = Run(model, 0).Cases.Single(c => c.Direction == 180).Case;
        Assert.InRange(Outward(model, load, 4, center), -0.7 * Q - 1e-3, -0.7 * QWall + 1e-3);
        Assert.InRange(Outward(model, load, 3, center), 0.3 * QWall - 1e-3, 0.3 * Q + 1e-3);
        var walls = Nbr6123.Edition2023.Coefficients.Walls(6, 20, 40);
        Assert.Equal(-(10 * walls.A1B1 + 10 * walls.A2B2 + 20 * (walls.A3B3 ?? walls.A2B2)) / 40 * QWall, Outward(model, load, 1, center), 3);
        var roof = Nbr6123.Edition2023.Coefficients.TwoSlopeRoof(6, 20, 40, Math.Atan(0.2) * 180 / Math.PI);
        Assert.Equal(-(10 * roof.Ce["0:EG"] + 10 * roof.Ce["0:FH"] + 20 * roof.Ce["0:IJ"]) / 40 * Q, Outward(model, load, 5, center), 3);
    }

    [Fact]
    public void RejectsDiagonalDirectionsAndWarnsOnPendingData()
    {
        Assert.Throws<ArgumentException>(() =>
            WindCaseGenerator.Generate(Shed(), Nbr6123.Edition2023, 30, 1, TerrainCategory.III, null, 3, [0.0], [45.0]));
        var g = WindCaseGenerator.Generate(Shed(), Nbr6123.Edition1988, 30, 1, TerrainCategory.III, null, 2, [0.0], panels: [1, 2, 3, 4]);
        Assert.StartsWith("DADOS_A_CONFERIR", g.Warnings[0]);
    }

    /// <summary>Formato 15: os dados gravados no modelo dão os mesmos casos, cada um com a origem (direção e Cpi).</summary>
    [Fact]
    public void FromModelSettings()
    {
        var model = Shed();
        model.Wind = new WindSettings { V0 = 30, Category = "III", S3Group = 3, Cpi = [0.2, -0.3], Directions = [0, 90] };
        var g = WindCaseGenerator.Generate(model);
        Assert.Equal(Q, g.DynamicPressure, 4);
        Assert.Equal(4, g.Cases.Count);
        Assert.Equal(new WindCaseOrigin(90, -0.3), g.Cases[3].Case.WindOrigin);
        model.Wind = model.Wind with { Edition = "NBR6123:1960" };
        Assert.Throws<InvalidOperationException>(() => WindCaseGenerator.Generate(model));
    }

    /// <summary>
    /// Anexo A (A.2) no gerador: caixa de 100 × 30 m em planta e 20 m de altura, categoria II, V0 = 40 m/s. Vento a 90°
    /// (+Y) bate na face de 100 m &gt; 80 m e usa t = 7,5·Lt/Vt(h) com S2 do Anexo A; vento a 0° bate na face de 30 m e
    /// fica com a classe C (maior dimensão 100 m &gt; 50 m), que é t = 10 s. A face larga dá t &gt; 10 s e portanto q menor.
    /// </summary>
    [Fact]
    public void WideFaceUsesAnnexAInterval()
    {
        var model = new StructuralModel();
        Vector3 P(double x, double y, double z) => new(x, y, z);
        model.SetLoadPanel(new LoadPanel(1, [P(0, 0, 0), P(100, 0, 0), P(100, 0, 20), P(0, 0, 20)]));
        model.SetLoadPanel(new LoadPanel(2, [P(0, 30, 0), P(0, 30, 20), P(100, 30, 20), P(100, 30, 0)]));
        model.SetLoadPanel(new LoadPanel(3, [P(0, 0, 0), P(0, 0, 20), P(0, 30, 20), P(0, 30, 0)]));
        model.SetLoadPanel(new LoadPanel(4, [P(100, 0, 0), P(100, 30, 0), P(100, 30, 20), P(100, 0, 20)]));
        var code = Nbr6123.Edition2023;
        var g = WindCaseGenerator.Generate(model, code, 40, 1, TerrainCategory.II, null, 3, [0.0], [0, 90]);
        var (t, s2) = code.IntervalFor(TerrainCategory.II, 20, 100, 40, 1);
        Assert.InRange(t, 10.5, 60);
        Assert.Contains(g.Warnings, w => w.Contains("Vento a 90°") && w.Contains("Anexo A"));
        Assert.DoesNotContain(g.Warnings, w => w.Contains("Vento a 0°"));

        // Barlavento a 90° é a parede y = 0 (Ce = +0,7): média de q(z) com o S2 do anexo, conferida contra a soma em faixas.
        double QAnnex(double z) => 0.613 * Math.Pow(40 * code.S2ForInterval(TerrainCategory.II, t, z).Value, 2) / 1000;
        var mean = Enumerable.Range(0, 2000).Average(k => QAnnex((k + 0.5) * 20 / 2000));
        var windward = g.Cases.Single(c => c.Direction == 90).Case.PanelLoads.Single(l => l.Panel == 1);
        Assert.Equal(0.7 * mean, Math.Abs(windward.Value), 3);
        // Classe C imposta por quem chama desliga o anexo.
        var forced = WindCaseGenerator.Generate(model, code, 40, 1, TerrainCategory.II, BuildingClass.C, 3, [0.0], [90]);
        Assert.DoesNotContain(forced.Warnings, w => w.Contains("Anexo A"));
        Assert.True(Math.Abs(forced.Cases[0].Case.PanelLoads.Single(l => l.Panel == 1).Value) > Math.Abs(windward.Value));
    }

    /// <summary>
    /// Telhado de uma água (Tabela 8): galpão de 40 × 20 m, beiral alto a 8 m em y = 0 e baixo a 6 m em y = 20
    /// (θ = atan(2/20) = 5,71°). Vento a 90° (+Y) vem do lado alto (α = 90°) e a 270° do lado baixo (α = −90°); o pano
    /// único cruza as metades H/I (alta) e L/J (baixa), então recebe a média dos dois Ce. A 180° (−X, α = 0°) as faixas
    /// são b/2 = 10 m, de 10 m a a/2 = 20 m e o resto (I e J pela Nota 1).
    /// </summary>
    [Fact]
    public void OneSlopeRoofUsesTable8()
    {
        var model = new StructuralModel();
        Vector3 P(double x, double y, double z) => new(x, y, z);
        model.SetLoadPanel(new LoadPanel(1, [P(0, 0, 0), P(40, 0, 0), P(40, 0, 8), P(0, 0, 8)]));
        model.SetLoadPanel(new LoadPanel(2, [P(0, 20, 0), P(0, 20, 6), P(40, 20, 6), P(40, 20, 0)]));
        model.SetLoadPanel(new LoadPanel(3, [P(0, 0, 0), P(0, 0, 8), P(0, 20, 6), P(0, 20, 0)]));
        model.SetLoadPanel(new LoadPanel(4, [P(40, 0, 0), P(40, 20, 0), P(40, 20, 6), P(40, 0, 8)]));
        model.SetLoadPanel(new LoadPanel(5, [P(0, 0, 8), P(40, 0, 8), P(40, 20, 6), P(0, 20, 6)]));
        var g = WindCaseGenerator.Generate(model, Nbr6123.Edition2023, 30, 1, TerrainCategory.III, null, 3, [0.0], [90, 180, 270]);
        var ce = Nbr6123.Edition2023.Coefficients.OneSlopeRoof(8, 20, 40, Math.Atan(0.1) * 180 / Math.PI).Ce;
        var center = new Vector3(20, 10, 4);
        var q = g.DynamicPressure;
        double Roof(double dir) => Outward(model, g.Cases.Single(c => c.Direction == dir).Case, 5, center);
        Assert.Equal(-(ce["90:HI"] + ce["90:LJ"]) / 2 * q, Roof(90), 3);
        Assert.Equal(-(ce["-90:HI"] + ce["-90:LJ"]) / 2 * q, Roof(270), 3);
        Assert.Equal(-(10 * ce["0:HL-ate-b/2"] + 10 * ce["0:HL-de-b/2-a-a/2"] + 20 * ce["0:IJ"]) / 40 * q, Roof(180), 3);
        Assert.DoesNotContain(g.Warnings, w => w.StartsWith("Telhado sem vento"));
    }
}
