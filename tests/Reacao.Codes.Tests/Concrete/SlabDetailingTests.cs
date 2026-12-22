using Reacao.Codes.Concrete.Detailing;
using Xunit;

namespace Reacao.Codes.Tests.Concrete;

/// <summary>
/// Detalhamento de laje maciça pela seção 20.1 da ABNT NBR 6118:2023 (φ ≤ h/8; principal a cada no máximo 2h e 20 cm;
/// secundária a cada no máximo 33 cm e com 20 % da principal; positiva 4 cm além do eixo do apoio). Valores de
/// solução fechada.
/// </summary>
public class SlabDetailingTests
{
    [Fact]
    public void Chooses_smallest_bar_with_practical_spacing()
    {
        // h = 10 cm, As = 2,5 cm²/m: φ5 daria 0,196/2,5 = 7 cm (< 10 cm); φ6,3 dá 0,312/2,5 = 12,47 → 12 cm.
        var layer = SlabDetailing.Choose(2.5e-4, 0.10, main: true)!;
        Assert.Equal(0.0063, layer.Diameter);
        Assert.Equal(0.12, layer.Spacing, 6);
        Assert.All(SlabDetailing.Check(0.10, 2.5e-4, layer, main: true), c => Assert.True(c.Ok, c.Id));
    }

    [Fact]
    public void Spacing_limits_of_item_20_1()
    {
        // Sem área: principal fica no máximo min(2h, 20 cm) = 16 cm com h = 8 cm; secundária 33 cm.
        Assert.Equal(0.16, SlabDetailing.Choose(0, 0.08, main: true)!.Spacing, 6);
        Assert.Equal(0.33, SlabDetailing.Choose(0, 0.08, main: false)!.Spacing, 6);
        Assert.Equal(15 * 0.020, SlabDetailing.MaxSpacing(0.30, 0.020, main: true), 9);
        // φ10 numa laje de 7 cm passa de h/8 = 8,75 mm; secundária abaixo de 20 % da principal.
        var checks = SlabDetailing.Check(0.07, 0, new SlabLayer(0.010, 0.20), main: false, mainArea: 25e-4);
        Assert.False(checks.Single(c => c.Id == "DIAMETRO_LAJE").Ok);
        Assert.False(checks.Single(c => c.Id == "SECUNDARIA_LAJE").Ok); // 3,93 < 0,2 · 25 = 5 cm²/m
        Assert.Null(SlabDetailing.Choose(20e-4, 0.08, main: true)); // nem φ10 a 10 cm (7,85 cm²/m) chega a 20 cm²/m
    }

    [Fact]
    public void Schedule_of_panel_mesh()
    {
        // Painel 4 × 5 m, φ6,3 c/12 em x e φ5 c/20 em y: N1 = ⌊5/0,12⌋+1 = 42 barras de 4,08 m; N2 = ⌊4/0,20⌋+1 = 21 de 5,08 m.
        var marks = SlabDetailing.Schedule(4, 5, new SlabLayer(0.0063, 0.12), new SlabLayer(0.005, 0.20));
        Assert.Equal(2, marks.Count);
        Assert.Equal(("N1", 42, 4.08), (marks[0].Mark, marks[0].Quantity, Math.Round(marks[0].Length, 6)));
        Assert.Equal(("N2", 21, 5.08), (marks[1].Mark, marks[1].Quantity, Math.Round(marks[1].Length, 6)));
    }
}
