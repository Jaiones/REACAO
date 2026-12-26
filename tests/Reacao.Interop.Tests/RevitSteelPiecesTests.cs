using Reacao.Interop.Revit;
using Xunit;
using static Reacao.Interop.Revit.RevitSteelRole;

namespace Reacao.Interop.Tests;

public class RevitSteelPiecesTests
{
    /// <summary>Dois pórticos com tesoura de 6 m (banzos de duas águas), a 5 m um do outro, com terças, correntes, mão-francesa e X na cobertura.</summary>
    private static List<RevitSteelBar> Shed()
    {
        var bars = new List<RevitSteelBar>();
        int Add(RevitBarKind kind, RevitPoint a, RevitPoint b, string section, bool purlin = false, bool rod = false)
        {
            bars.Add(new(bars.Count + 1, kind, a, b, section, purlin, rod));
            return bars.Count;
        }

        static double Top(double x) => 4.5 + 0.1 * Math.Min(x, 6 - x);
        foreach (var y in new[] { 0.0, 5 })
        {
            Add(RevitBarKind.Column, new(0, y, 0), new(0, y, 4), "W");
            Add(RevitBarKind.Column, new(6, y, 0), new(6, y, 4), "W");
            Add(RevitBarKind.Beam, new(0, y, 4), new(6, y, 4), "U");
            Add(RevitBarKind.Beam, new(0, y, Top(0)), new(3, y, Top(3)), "U");
            Add(RevitBarKind.Beam, new(3, y, Top(3)), new(6, y, Top(6)), "U");
            for (var x = 0; x <= 6; x++)
                Add(RevitBarKind.Brace, new(x, y, 4), new(x, y, Top(x)), "u");
            // A segunda treliça está desenhada ao contrário.
            for (var x = 0; x < 3; x++)
            {
                Add(RevitBarKind.Brace, new(x, y, Top(x)), new(x + 1, y, 4), "u");
                Add(RevitBarKind.Brace, new(5 - x, y, 4), new(6 - x, y, Top(x)), "u");
            }
        }

        foreach (var x in new[] { 0.0, 1, 2, 3 })
            Add(RevitBarKind.Beam, new(x, 0, Top(x)), new(x, 5, Top(x)), "Ue", purlin: true);
        Add(RevitBarKind.Brace, new(1, 2.5, Top(1)), new(2, 2.5, Top(2)), "Ø", rod: true); // corrente entre terças
        Add(RevitBarKind.Brace, new(3, 2.5, Top(3)), new(2, 0, Top(2)), "Ø", rod: true); // corrente inclinada, da terça ao banzo
        Add(RevitBarKind.Brace, new(0, 0, Top(0)), new(3, 5, Top(3)), "Ø", rod: true); // X da cobertura, de banzo a banzo
        Add(RevitBarKind.Brace, new(1, 0, 4), new(1, 0.5, Top(1)), "L"); // mão-francesa
        return bars;
    }

    [Fact]
    public void Roles_come_from_what_each_bar_touches()
    {
        var bars = Shed();
        var pieces = RevitSteelPieces.Of(bars);

        int Count(RevitSteelRole role) => pieces.Roles.Values.Count(r => r == role);
        Assert.Equal((4, 0, 4, 2, 14, 12), (Count(Column), Count(Beam), Count(TopChord), Count(BottomChord), Count(Vertical), Count(Diagonal)));
        Assert.Equal((4, 2, 1, 1), (Count(Purlin), Count(SagRod), Count(Bracing), Count(FlyBrace)));
        // Montantes de 500, 600, 700 e 800 mm.
        Assert.Equal(["M1", "M2", "M3", "M4"], bars.Where(b => pieces.Roles[b.Id] == Vertical).Select(b => pieces.Marks[b.Id]).Distinct().Order());
    }

    [Fact]
    public void Equal_trusses_are_drawn_once()
    {
        var bars = Shed();
        var truss = Assert.Single(RevitSteelPieces.Of(bars).Trusses);

        Assert.Equal("TS1", truss.Mark);
        Assert.Equal(16, truss.Bars.Count);
        Assert.Equal(2, truss.Equal.Count);
        Assert.Empty(truss.Equal[0].Intersect(truss.Equal[1]));

        // O nó no meio centímetro, com o ruído da ida e volta em pés, continua o mesmo desenho.
        RevitPoint Off(RevitPoint p) => p.X == 1 ? p with { X = p.Y == 5 ? 1.005 + 1e-9 : 1.005 } : p;
        Assert.Equal(2, Assert.Single(RevitSteelPieces.Of(bars.ConvertAll(b => b with { Start = Off(b.Start), End = Off(b.End) })).Trusses).Equal.Count);

        // Um montante de outro perfil já faz outra treliça.
        var changed = bars.ConvertAll(b => b.Id == bars.Last(v => v.Section == "u").Id ? b with { Section = "u2" } : b);
        Assert.Equal(["TS1", "TS2"], RevitSteelPieces.Of(changed).Trusses.Select(t => t.Mark));
    }

    [Fact]
    public void Bracing_of_a_building_bay_is_not_a_truss()
    {
        RevitSteelBar[] bay =
        [
            new(1, RevitBarKind.Column, new(0, 0, 0), new(0, 0, 6), "W"), new(2, RevitBarKind.Column, new(6, 0, 0), new(6, 0, 6), "W"),
            new(3, RevitBarKind.Beam, new(0, 0, 3), new(6, 0, 3), "W"), new(4, RevitBarKind.Beam, new(0, 0, 6), new(6, 0, 6), "W"),
            new(5, RevitBarKind.Brace, new(0, 0, 3), new(6, 0, 6), "L"), new(6, RevitBarKind.Brace, new(6, 0, 3), new(0, 0, 6), "L"),
            // V invertido: as duas chegam no mesmo ponto da viga.
            new(7, RevitBarKind.Brace, new(0, 0, 0), new(3, 0, 3), "L"), new(8, RevitBarKind.Brace, new(6, 0, 0), new(3, 0, 3), "L"),
        ];
        var pieces = RevitSteelPieces.Of(bay);

        Assert.Empty(pieces.Trusses);
        Assert.Equal([Column, Column, Beam, Beam, Bracing, Bracing, Bracing, Bracing], bay.Select(b => pieces.Roles[b.Id]));
        Assert.Equal(("V1", "V1", "P1"), (pieces.Marks[3], pieces.Marks[4], pieces.Marks[1]));
    }
}
