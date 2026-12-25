using Reacao.Codes.Concrete.Detailing;
using Xunit;

namespace Reacao.Codes.Tests.Concrete;

/// <summary>
/// Pilar 20 × 40 com cobrimento 3 cm e estribo φ 5. Contas à mão com os itens da ABNT NBR 6118:2023: φℓ entre 10 mm e
/// b/8 (18.4.2.1), espaçamentos livre e entre eixos (18.4.2.2), estribo φt ≥ 5 mm e φℓ/4, s ≤ 200 mm, b e 12φℓ (18.4.3),
/// e 2·As ≤ 8 % de Ac na emenda (17.3.5.3.2).
/// </summary>
public class ColumnDetailingTests
{
    [Fact]
    public void Eight_bars_go_to_corners_and_faces_and_pass()
    {
        // 2 barras extras por par de faces: round(2 · 0,2/0,6) = 1 em cada face de 20 → 3 + 3.
        Assert.Equal((3, 3), ColumnDetailing.Layout(0.20, 0.40, 8));
        var positions = ColumnDetailing.Positions(0.20, 0.40, 0.03, 0.005, 0.016, 8);
        Assert.Equal(8, positions.Count);
        Assert.Contains(positions, p => Math.Abs(p.Y - 0.043) < 1e-9 && Math.Abs(p.Z - 0.043) < 1e-9);   // canto: 3 + 0,5 + 0,8 cm
        Assert.Contains(positions, p => Math.Abs(p.Y - 0.043) < 1e-9 && Math.Abs(p.Z - 0.20) < 1e-9);    // meio da face de 40

        // Estribo: φt = máx(5, 16/4) = 5 mm; s = mín(200, 200, 12·16 = 192) → 19 cm.
        var stirrups = ColumnDetailing.AutoStirrups(0.20, 0.40, 0.016, 0.005);
        Assert.Equal(new AdoptedStirrups(0.005, 0.19), stirrups);

        var checks = ColumnDetailing.Check(0.20, 0.40, 0.03, 12e-4, new AdoptedBars(8, 0.016), stirrups, 0.019);
        Assert.All(checks, c => Assert.True(c.Ok, c.Id));
        // Entre eixos na face de 20: (20 − 2·3,5 − 1,6)/2 = 5,7 cm; livre 4,1 cm ≥ máx(2; 1,6; 1,2·1,9 = 2,28).
        Assert.Equal(0.041, checks.Single(c => c.Id == "ESPACAMENTO_LIVRE").Provided, 9);
        Assert.Equal(0.0228, checks.Single(c => c.Id == "ESPACAMENTO_LIVRE").Required, 9);
        // Na face de 40: (40 − 7 − 1,6)/2 = 15,7 cm ≤ mín(2·20; 40).
        Assert.Equal(0.157, checks.Single(c => c.Id == "ESPACAMENTO_MAXIMO").Provided, 9);
    }

    [Fact]
    public void Thick_bars_in_small_column_fail_diameter_and_maximum_steel()
    {
        // 4 φ 32 em 20 × 20: φ > 20/8 = 2,5 cm e 2 · 32,17 = 64,3 cm² > 8 % · 400 = 32 cm².
        var checks = ColumnDetailing.Check(0.20, 0.20, 0.03, 10e-4, new AdoptedBars(4, 0.032), new AdoptedStirrups(0.008, 0.15), 0.019);
        Assert.False(checks.Single(c => c.Id == "DIAMETRO_BARRA").Ok);
        Assert.False(checks.Single(c => c.Id == "AS_MAXIMA").Ok);
        Assert.True(checks.Single(c => c.Id == "AS_PILAR").Ok);
        Assert.Throws<ArgumentException>(() => ColumnDetailing.Layout(0.2, 0.2, 5));
    }

    [Fact]
    public void Schedule_counts_bars_and_closed_ties()
    {
        // 3 m de lance, 8 φ 16 e φ 5 c/ 19: ⌊3/0,19⌋ = 15 estribos (o primeiro a s/2 do pé, nenhum no nó de cima) de
        // 2·(13,5 + 33,5) + 2·5 = 104 cm. A barra do meio da face de 40 fica a (0,40 − 2·0,035 − 0,016)/2 = 15,7 cm do
        // canto, mais que 20φt = 10 cm (18.2.4): um grampo de 13,5 + 10 cm em cada estribo; a da face de 20 (5,7 cm) não.
        var marks = ColumnDetailing.Schedule(3, 0.20, 0.40, 0.03, new AdoptedBars(8, 0.016), new AdoptedStirrups(0.005, 0.19));
        Assert.Equal(new BarMark("N1", 0.016, 8, 3), marks[0]);
        Assert.Equal(15, marks[1].Quantity);
        Assert.Equal(1.04, marks[1].Length, 9);
        Assert.Equal(15, marks[2].Quantity);
        Assert.Equal(0.235, marks[2].Length, 9);
    }

    [Fact]
    public void Wall_column_gets_horizontal_steel_of_a_quarter_of_the_long_face()
    {
        // 18.5: pilar-parede 120 × 20 (6 > 5) com 12φ20: 5 barras em cada face de 1,20 m → 5·3,1416/1,20 = 13,09 cm²/m;
        // horizontal ≥ 25 % = 3,27 cm²/m por face. φ5 c/20 dá 0,98, φ8 c/20 dá 2,51 e φ10 c/20 dá 3,93: sobe para φ10.
        var bars = new AdoptedBars(12, 0.020);
        Assert.Equal(3.27, ColumnDetailing.WallHorizontalSteel(1.20, 0.20, bars)!.Value * 1e4, 2);
        var auto = ColumnDetailing.AutoStirrups(1.20, 0.20, 0.020, 0.005, 12);
        Assert.Equal(new AdoptedStirrups(0.010, 0.20), auto);

        var check = ColumnDetailing.Check(1.20, 0.20, 0.03, 0, bars, new AdoptedStirrups(0.005, 0.20), 0.019).Single(c => c.Id == "ARMADURA_HORIZONTAL_PAREDE");
        Assert.False(check.Ok);
        Assert.Contains(ColumnDetailing.Check(1.20, 0.20, 0.03, 0, bars, auto, 0.019), c => c.Id == "ARMADURA_HORIZONTAL_PAREDE" && c.Ok);

        // Pilar comum (40 ≤ 5 × 20): sem a verificação e com o estribo de sempre.
        Assert.Null(ColumnDetailing.WallHorizontalSteel(0.20, 0.40, new AdoptedBars(8, 0.0125)));
        Assert.Equal(ColumnDetailing.AutoStirrups(0.20, 0.40, 0.0125, 0.005), ColumnDetailing.AutoStirrups(0.20, 0.40, 0.0125, 0.005, 8));
    }
}
