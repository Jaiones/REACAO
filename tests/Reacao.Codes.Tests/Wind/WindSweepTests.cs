using Reacao.Codes.Nbr;
using Reacao.Codes.Wind;
using Reacao.Core.Model;

namespace Reacao.Codes.Tests.Wind;

/// <summary>
/// Varredura de geometrias no gerador (pedido do coordenador, 22/12): todo pano externo recebe carga em cada direção, ou
/// o gerador avisa que ficou sem vento. É o defeito que apareceu três vezes (cumeeira paralela ao lado menor, lanternim e
/// shed de dois tramos saíam com panos zerados sem aviso). Exceção da norma: platibanda paralela ao vento (força de muro
/// só no sentido do vento, documentada em docs/limitacoes.md).
/// </summary>
public class WindSweepTests
{
    private static Vector3 P(double x, double y, double z) => new(x, y, z);

    private sealed class Builder
    {
        public readonly StructuralModel Model = new();
        public readonly HashSet<int> ParallelParapets = [];
        private int _id = 1;
        public int S(params Vector3[] v) { Model.SetLoadPanel(new LoadPanel(_id, v)); return _id++; }
    }

    // Caixa de paredes a x0..x1, y0..y1 até a altura h.
    private static void Walls(Builder b, double x1, double y1, double h)
    {
        b.S(P(0, 0, 0), P(x1, 0, 0), P(x1, 0, h), P(0, 0, h));
        b.S(P(x1, 0, 0), P(x1, y1, 0), P(x1, y1, h), P(x1, 0, h));
        b.S(P(x1, y1, 0), P(0, y1, 0), P(0, y1, h), P(x1, y1, h));
        b.S(P(0, y1, 0), P(0, 0, 0), P(0, 0, h), P(0, y1, h));
    }

    // Duas águas com cumeeira ao longo de X (oitões em x = 0 e x = a), beiral a 6 m e cumeeira a 8 m.
    private static Builder Gable(double a, double b)
    {
        var g = new Builder();
        var r = b / 2;
        g.S(P(0, 0, 0), P(a, 0, 0), P(a, 0, 6), P(0, 0, 6));
        g.S(P(0, b, 0), P(0, b, 6), P(a, b, 6), P(a, b, 0));
        g.S(P(0, 0, 0), P(0, 0, 6), P(0, r, 8), P(0, b, 6), P(0, b, 0));
        g.S(P(a, 0, 0), P(a, b, 0), P(a, b, 6), P(a, r, 8), P(a, 0, 6));
        g.S(P(0, 0, 6), P(a, 0, 6), P(a, r, 8), P(0, r, 8));
        g.S(P(0, r, 8), P(a, r, 8), P(a, b, 6), P(0, b, 6));
        return g;
    }

    private static Builder Flat()
    {
        var g = new Builder();
        Walls(g, 40, 20, 6);
        g.S(P(0, 0, 6), P(40, 0, 6), P(40, 20, 6), P(0, 20, 6));
        return g;
    }

    private static Builder Parapet()
    {
        var g = Flat();
        g.S(P(0, 0, 6), P(40, 0, 6), P(40, 0, 7), P(0, 0, 7));
        g.S(P(40, 0, 6), P(40, 20, 6), P(40, 20, 7), P(40, 0, 7));
        g.S(P(40, 20, 6), P(0, 20, 6), P(0, 20, 7), P(40, 20, 7));
        g.S(P(0, 20, 6), P(0, 0, 6), P(0, 0, 7), P(0, 20, 7));
        return g;
    }

    // Uma água: parede alta (y = 0) de 4 + 10·tg 10° e baixa (y = 10) de 4 m.
    private static Builder MonoPitch()
    {
        var g = new Builder();
        var hi = 4 + 10 * Math.Tan(10 * Math.PI / 180);
        g.S(P(0, 0, 0), P(20, 0, 0), P(20, 0, hi), P(0, 0, hi));
        g.S(P(0, 10, 0), P(0, 10, 4), P(20, 10, 4), P(20, 10, 0));
        g.S(P(0, 0, 0), P(0, 0, hi), P(0, 10, 4), P(0, 10, 0));
        g.S(P(20, 0, 0), P(20, 10, 0), P(20, 10, 4), P(20, 0, hi));
        g.S(P(0, 0, hi), P(20, 0, hi), P(20, 10, 4), P(0, 10, 4));
        return g;
    }

    // Telhado múltiplo de n tramos de 10 m ao longo de X (calha a 6 m): shed (água subindo para +X e face vertical) ou
    // duas águas por tramo.
    private static Builder MultiSpan(int n, bool shed)
    {
        var g = new Builder();
        var a = 10.0 * n;
        g.S(P(0, 0, 0), P(a, 0, 0), P(a, 0, 6), P(0, 0, 6));
        g.S(P(a, 20, 0), P(0, 20, 0), P(0, 20, 6), P(a, 20, 6));
        g.S(P(0, 20, 0), P(0, 0, 0), P(0, 0, 6), P(0, 20, 6));
        g.S(P(a, 0, 0), P(a, 20, 0), P(a, 20, 6), P(a, 0, 6));
        for (var k = 0; k < n; k++)
        {
            var x = 10.0 * k;
            if (shed)
            {
                g.S(P(x, 0, 6), P(x + 10, 0, 8), P(x + 10, 20, 8), P(x, 20, 6));
                g.S(P(x + 10, 0, 6), P(x + 10, 20, 6), P(x + 10, 20, 8), P(x + 10, 0, 8));
                // oitões triangulares em y = 0 e y = 20
                g.S(P(x, 0, 6), P(x + 10, 0, 6), P(x + 10, 0, 8));
                g.S(P(x, 20, 6), P(x + 10, 20, 8), P(x + 10, 20, 6));
            }
            else
            {
                g.S(P(x, 0, 6), P(x + 5, 0, 8), P(x + 5, 20, 8), P(x, 20, 6));
                g.S(P(x + 5, 0, 8), P(x + 10, 0, 6), P(x + 10, 20, 6), P(x + 5, 20, 8));
                g.S(P(x, 0, 6), P(x + 10, 0, 6), P(x + 5, 0, 8));
                g.S(P(x, 20, 6), P(x + 5, 20, 8), P(x + 10, 20, 6));
            }
        }
        return g;
    }

    // Planta em L: 30 × 10 m mais a ala de 10 × 20 m em x = 0..10, cobertura plana a 6 m.
    private static Builder LPlan()
    {
        var g = new Builder();
        g.S(P(0, 0, 0), P(30, 0, 0), P(30, 0, 6), P(0, 0, 6));
        g.S(P(30, 0, 0), P(30, 10, 0), P(30, 10, 6), P(30, 0, 6));
        g.S(P(30, 10, 0), P(10, 10, 0), P(10, 10, 6), P(30, 10, 6));
        g.S(P(10, 10, 0), P(10, 30, 0), P(10, 30, 6), P(10, 10, 6));
        g.S(P(10, 30, 0), P(0, 30, 0), P(0, 30, 6), P(10, 30, 6));
        g.S(P(0, 30, 0), P(0, 0, 0), P(0, 0, 6), P(0, 30, 6));
        g.S(P(0, 0, 6), P(30, 0, 6), P(30, 10, 6), P(0, 10, 6));
        g.S(P(0, 10, 6), P(10, 10, 6), P(10, 30, 6), P(0, 30, 6));
        return g;
    }

    // Galpão de duas águas com lanternim ao longo da cumeeira (como em WindEdgeCaseTests).
    private static Builder Lantern()
    {
        var g = new Builder();
        g.S(P(0, 0, 0), P(40, 0, 0), P(40, 0, 6), P(0, 0, 6));
        g.S(P(0, 20, 0), P(0, 20, 6), P(40, 20, 6), P(40, 20, 0));
        g.S(P(0, 0, 0), P(0, 0, 6), P(0, 8, 7.6), P(0, 8, 8.2), P(0, 10, 8.6), P(0, 12, 8.2), P(0, 12, 7.6), P(0, 20, 6), P(0, 20, 0));
        g.S(P(40, 0, 0), P(40, 20, 0), P(40, 20, 6), P(40, 12, 7.6), P(40, 12, 8.2), P(40, 10, 8.6), P(40, 8, 8.2), P(40, 8, 7.6), P(40, 0, 6));
        g.S(P(0, 0, 6), P(40, 0, 6), P(40, 8, 7.6), P(0, 8, 7.6));
        g.S(P(0, 12, 7.6), P(40, 12, 7.6), P(40, 20, 6), P(0, 20, 6));
        g.S(P(0, 8, 7.6), P(40, 8, 7.6), P(40, 8, 8.2), P(0, 8, 8.2));
        g.S(P(0, 12, 7.6), P(0, 12, 8.2), P(40, 12, 8.2), P(40, 12, 7.6));
        g.S(P(0, 8, 8.2), P(40, 8, 8.2), P(40, 10, 8.6), P(0, 10, 8.6));
        g.S(P(0, 10, 8.6), P(40, 10, 8.6), P(40, 12, 8.2), P(0, 12, 8.2));
        return g;
    }

    public static IEnumerable<object[]> Shapes() =>
        new[] { "duas águas ao longo de X", "duas águas ao longo de Y", "cumeeira no lado menor", "plana", "platibanda", "uma água",
                "shed 2", "shed 3", "múltiplo 2", "múltiplo 3", "L", "lanternim" }.Select(s => new object[] { s });

    private static Builder Make(string shape) => shape switch
    {
        "duas águas ao longo de X" => Gable(40, 20),
        "duas águas ao longo de Y" => Swap(Gable(40, 20)),
        "cumeeira no lado menor" => Gable(20, 30),
        "plana" => Flat(),
        "platibanda" => Parapet(),
        "uma água" => MonoPitch(),
        "shed 2" => MultiSpan(2, true),
        "shed 3" => MultiSpan(3, true),
        "múltiplo 2" => MultiSpan(2, false),
        "múltiplo 3" => MultiSpan(3, false),
        "L" => LPlan(),
        _ => Lantern(),
    };

    // Troca X e Y (e inverte a ordem dos vértices, para manter a normal para fora).
    private static Builder Swap(Builder from)
    {
        var g = new Builder();
        foreach (var p in from.Model.LoadPanels.OrderBy(p => p.Id))
            g.S(p.Outline.Reverse().Select(v => P(v.Y, v.X, v.Z)).ToArray());
        return g;
    }

    [Theory]
    [MemberData(nameof(Shapes))]
    public void Todo_pano_externo_recebe_carga_ou_aviso(string shape)
    {
        var b = Make(shape);
        var g = WindCaseGenerator.Generate(b.Model, Nbr6123.Edition2023, 30, 1, TerrainCategory.III, BuildingClass.B, 3, [0.0, -0.3], [0, 90, 180, 270]);
        var silent = g.Warnings.Any(w => w.Contains("sem vento", StringComparison.OrdinalIgnoreCase));
        var missing = new List<string>();
        foreach (var direction in new[] { 0.0, 90, 180, 270 })
        {
            var cases = g.Cases.Where(c => c.Direction == direction).ToList();
            Assert.NotEmpty(cases);
            foreach (var panel in b.Model.LoadPanels)
            {
                var loaded = cases.Any(c => c.Case.PanelLoads.Any(l => l.Panel == panel.Id && Math.Abs(l.Value) > 1e-9));
                if (loaded || IsParallelParapet(panel, direction)) continue;
                missing.Add($"{shape}: pano {panel.Id} sem carga a {direction}°");
            }
        }
        Assert.True(missing.Count == 0 || silent, string.Join("\n", missing) + "\n" + string.Join("\n", g.Warnings));
        Assert.Empty(missing);
    }

    // Platibanda (acima de 6 m, vertical) paralela ao vento: pela Tabela 23 só leva força no sentido do vento.
    private static bool IsParallelParapet(LoadPanel panel, double direction)
    {
        if (panel.Outline.Min(p => p.Z) < 6 - 1e-6 || panel.Outline.Max(p => p.Z) < 7 - 1e-6) return false;
        var n = PlaneGeometry.Normal(panel.Outline);
        if (Math.Abs(n.Z) > 1e-6) return false;
        var rad = direction * Math.PI / 180;
        return Math.Abs(n.X * Math.Cos(rad) + n.Y * Math.Sin(rad)) < 1e-6;
    }
}
