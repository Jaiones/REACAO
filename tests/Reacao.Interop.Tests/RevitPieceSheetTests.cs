using Reacao.Interop.Revit;
using Xunit;

namespace Reacao.Interop.Tests;

public class RevitPieceSheetTests
{
    [Fact]
    public void Pieces_fill_rows_and_the_one_that_does_not_fit_goes_to_the_next_sheet()
    {
        var shelves = new RevitSheetShelves(500, 400, 15);

        Assert.Equal((0, 0), shelves.Place(250, 120));
        Assert.Equal((265, 0), shelves.Place(200, 150));
        // A fileira de baixo começa depois da peça mais alta.
        Assert.Equal((0, 165), shelves.Place(300, 100));
        Assert.Null(shelves.Place(400, 200));
        // Recusar não ocupa lugar.
        Assert.Equal((315, 165), shelves.Place(100, 100));
        Assert.False(shelves.Empty);
    }

    [Fact]
    public void A_piece_larger_than_the_sheet_is_refused_with_the_sheet_still_empty()
    {
        var shelves = new RevitSheetShelves(500, 400, 15);

        Assert.Null(shelves.Place(501, 100));
        Assert.Null(shelves.Place(100, 401));
        Assert.True(shelves.Empty);
    }

    [Fact]
    public void Equal_bars_of_different_pieces_share_the_number_and_steel_and_diameter_give_the_order()
    {
        RevitSheetBar[] bars =
        [
            new("V8/N1", 50, 16, 889, [19, 867, 10], false),
            new("V8/N2", 60, 5, 127, [19, 39, 19, 39], true),
            new("V10/N1", 50, 16, 889.3, [10, 867, 19], false),
            new("V10/N3", 50, 6.3, 148, [24, 44, 24, 44], true),
            new("V10/N2", 50, 16, 321, [53, 272], false),
        ];

        Assert.Equal([3, 1, 3, 2, 4], RevitBarNumbering.Assign(bars));
    }

    [Fact]
    public void Bars_of_one_position_keep_one_number_even_when_their_lengths_differ()
    {
        RevitSheetBar[] bars = [new("P3/N1", 50, 16, 368, [342, 31], false), new("P3/N1", 50, 16, 369.4, [343.4, 31], false)];

        Assert.Equal([1, 1], RevitBarNumbering.Assign(bars));
    }

    [Fact]
    public void Same_length_with_another_shape_is_another_number()
    {
        RevitSheetBar[] bars = [new("V1/N1", 50, 10, 200, [20, 180], false), new("V2/N1", 50, 10, 200, [200], false)];

        Assert.Equal([1, 2], RevitBarNumbering.Assign(bars));
    }

    [Fact]
    public void Pieces_with_the_same_bars_in_any_order_are_equal_and_a_moved_bar_makes_another()
    {
        RevitPieceShape Piece(params RevitPieceBars[] bars) => new("15x30", [150, 300, 2400], bars);
        RevitPieceBars main = new("N1/10/1", [40, 110, 0]), other = main with { Values = [-40, 110, 0] }, ties = new("N2/5/21", [0, 0, 900]);

        Assert.True(Piece(main, other, ties).SameAs(Piece(ties, new("N1/10/1", [-41, 110, 2]), main)));
        Assert.False(Piece(main, main, ties).SameAs(Piece(main, other, ties)));
        Assert.False(Piece(main, ties).SameAs(Piece(main, ties with { Key = "N2/5/20" })));
        Assert.False(Piece(main, ties).SameAs(Piece(main, ties) with { Size = [150, 300, 2420] }));
    }
}
