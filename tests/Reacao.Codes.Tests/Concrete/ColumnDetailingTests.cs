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
        // C55 a C90: a nota de 18.4.3 recomenda metade do espaçamento máximo.
        Assert.Equal(0.09, ColumnDetailing.AutoStirrups(0.20, 0.40, 0.016, 0.005, highStrength: true).Spacing, 9);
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
        // 3 m de lance, 8 φ 16 e φ 5 c/ 19: ⌈3/0,19⌉ = 16 estribos (centrados, até s/2 do pé e do topo) de
        // 2·(13,5 + 33,5) + 2·5 = 104 cm. A barra do meio da face de 40 fica a (0,40 − 2·0,035 − 0,016)/2 = 15,7 cm do
        // canto, mais que 20φt = 10 cm (18.2.4): um grampo de 13,5 + 10 cm em cada estribo; a da face de 20 (5,7 cm) não.
        var marks = ColumnDetailing.Schedule(3, 0.20, 0.40, 0.03, new AdoptedBars(8, 0.016), new AdoptedStirrups(0.005, 0.19));
        Assert.Equal(new BarMark("N1", 0.016, 8, 3), marks[0]);
        Assert.Equal(16, marks[1].Quantity);
        Assert.Equal(1.04, marks[1].Length, 9);
        Assert.Equal(16, marks[2].Quantity);
        Assert.Equal(0.235, marks[2].Length, 9);
    }

    [Fact]
    public void Wall_column_gets_horizontal_steel_of_a_quarter_of_the_long_face()
    {
        // 18.5: pilar-parede 120 × 20 (6 > 5) com 12φ20: 5 barras em cada face de 1,20 m → 5·3,1416/1,20 = 13,09 cm²/m;
        // horizontal ≥ 25 % = 3,27 cm²/m por face. φ5 c/20 dá 0,98, φ8 c/20 dá 2,51 e φ10 c/20 dá 3,93; o mais leve que cobre é φ8 c/15, 3,35.
        var bars = new AdoptedBars(12, 0.020);
        Assert.Equal(3.27, ColumnDetailing.WallHorizontalSteel(1.20, 0.20, bars)!.Value * 1e4, 2);
        var auto = ColumnDetailing.AutoStirrups(1.20, 0.20, 0.020, 0.005, 12);
        Assert.Equal(new AdoptedStirrups(0.008, 0.15), auto);
        // Um ramo de 2,03 cm²/m em pilar 20 × 35 com φ16: φ5 c/9 (2,18), quase empatado com φ6,3 c/15 (2,08) e com as
        // barras mais perto da face, em vez de φ8 c/19 (2,65). Com 3,30, φ5 pediria passo de 5 cm: φ6,3 c/9 (3,46).
        Assert.Equal(new AdoptedStirrups(0.005, 0.09), ColumnDetailing.AutoStirrups(0.20, 0.35, 0.016, 0.005, 10, leg: 2.03e-4));
        Assert.Equal(new AdoptedStirrups(0.0063, 0.09), ColumnDetailing.AutoStirrups(0.20, 0.35, 0.016, 0.005, 10, leg: 3.30e-4));

        var check = ColumnDetailing.Check(1.20, 0.20, 0.03, 0, bars, new AdoptedStirrups(0.005, 0.20), 0.019).Single(c => c.Id == "ARMADURA_HORIZONTAL_PAREDE");
        Assert.False(check.Ok);
        Assert.Contains(ColumnDetailing.Check(1.20, 0.20, 0.03, 0, bars, auto, 0.019), c => c.Id == "ARMADURA_HORIZONTAL_PAREDE" && c.Ok);

        // Pilar comum (40 ≤ 5 × 20): sem a verificação e com o estribo de sempre.
        Assert.Null(ColumnDetailing.WallHorizontalSteel(0.20, 0.40, new AdoptedBars(8, 0.0125)));
        Assert.Equal(ColumnDetailing.AutoStirrups(0.20, 0.40, 0.0125, 0.005), ColumnDetailing.AutoStirrups(0.20, 0.40, 0.0125, 0.005, 8));
    }

    [Fact]
    public void Spacing_and_ties_use_the_bars_where_they_are_laid()
    {
        // 20 × 50 com 10 φ 16 e estribo φ 8: na face de 50, duas barras no meio, a 13,6 cm dos cantos, dentro de 20φt = 16 cm: o
        // estribo protege todas (18.2.4). Se uma anda para 18 cm do canto, pede grampo, e o maior espaçamento (18.4.2.2) é o real.
        Assert.Equal((3, 4), ColumnDetailing.Layout(0.20, 0.50, 10));
        List<(double Y, double Z)> laid = [.. ColumnDetailing.Positions(0.20, 0.50, 0.03, 0.008, 0.016, 10)];
        IReadOnlyList<(int A, int B)> Ties(IReadOnlyList<(double, double)>? at) => ColumnDetailing.SupplementaryTies(0.20, 0.50, 0.03, 0.008, 0.016, 10, laid: at);
        double Widest(IReadOnlyList<(double, double)>? at) => ColumnDetailing.Check(0.20, 0.50, 0.03, 0, new AdoptedBars(10, 0.016),
            new AdoptedStirrups(0.008, 0.15), 0.019, laid: at).Single(c => c.Id == "ESPACAMENTO_MAXIMO").Provided;
        Assert.Empty(Ties(null));
        Assert.Empty(Ties(laid));
        Assert.Equal(0.408 / 3, Widest(laid), 9); // 50 − 2·(3 + 0,8 + 0,8) = 40,8 cm entre os cantos
        Assert.Equal(Widest(null), Widest(laid), 9);

        var i = laid.FindIndex(p => p.Y < 0.05 && p.Z is > 0.10 and < 0.25);
        laid[i] = (laid[i].Y, 0.046 + 0.18);
        Assert.Equal((i, i + 1), Assert.Single(Ties(laid)));
        Assert.Equal(0.18, Widest(laid), 9);
    }
}
