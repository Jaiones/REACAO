using Reacao.Interop.Revit;
using Xunit;
using static Reacao.Interop.Revit.RevitFormPieces;

namespace Reacao.Interop.Tests;

public class RevitFormPiecesTests
{
    private static RevitColumnRun Run(double x, double side, double bottom, double top) => new(new(x - side / 2, -side / 2, side, side), bottom, top);

    [Fact]
    public void Column_continues_with_a_smaller_section_aligned_by_the_face()
    {
        // Seção de 40 que passa a 20 pela mesma face: os eixos ficam a 10 cm um do outro, e o topo do lance para 40 cm abaixo do nível.
        RevitColumnRun below = Run(0, 0.40, 0, 2.6), above = Run(-0.10, 0.20, 3.0, 6.0);
        RevitColumnRun[] all = [below, above, Run(5, 0.40, 0, 6)];

        Assert.Equal((true, false), Ends(below, all));
        Assert.Equal((false, true), Ends(above, all));
        Assert.Equal((true, true), Ends(all[2], all));
    }

    [Fact]
    public void Columns_side_by_side_or_a_floor_apart_do_not_continue_each_other()
    {
        RevitColumnRun column = Run(0, 0.30, 0, 3);

        Assert.Equal((true, true), Ends(column, [column, Run(0.30, 0.30, 3, 6), Run(0, 0.30, 6, 9)]));
    }

    [Fact]
    public void Number_leaves_the_axis_that_crosses_it()
    {
        // Pilar de 50 cm em 1:50 (10 mm): cabe ao lado do eixo. De 20 cm (4 mm): vai para o lado do trecho comprido ou para além da ponta.
        Assert.Equal(2.1, Aside([10, 76.5, 10], 0, 2.8, [5]), 6);
        Assert.Equal(0, Aside([10, 76.5, 10], 1, 7, [-5, 81.5]));
        Assert.Equal(4.1, Aside([10, 4, 76.5], 1, 2.8, [2]), 6);
        Assert.Equal(-4.1, Aside([4, 6.6, 3.2], 0, 2.8, [2]), 6);
    }

    [Fact]
    public void Cut_goes_through_the_free_span_nearest_to_the_middle()
    {
        Assert.Equal(2.67, CutAt(0, 10, [(0, 0.2), (4.0, 5.5), (8.5, 10)], 3.5), 6);
        Assert.Equal(7.45, CutAt(0, 10, [(0, 0.2), (4.0, 5.5), (8.5, 10)]), 6);
        Assert.Equal(5, CutAt(0, 10, [(0, 10)]), 6);
        Assert.Equal(6.5, CutAt(0, 10, []), 6);
    }

    [Fact]
    public void Free_spans_leave_out_the_beams_and_the_narrow_gaps()
    {
        Assert.Equal([(0.2, 4.0), (5.5, 8.5)], Free(0, 10, [(4.0, 5.5), (0, 0.2), (8.5, 10)]));
        Assert.Equal([(5.5, 10.0)], Free(0, 10, [(0, 5), (5.2, 5.5)]));
    }

    [Fact]
    public void Chain_keeps_the_nearest_row_and_what_the_other_rows_add()
    {
        // Fila de fora em 0 e 8 m; a de dentro repete o primeiro, com outra largura, e acrescenta um pilar em 4 m.
        Assert.Equal([2, 3, 1], InChain([(0, 0.40, 5), (8, 8.30, 0), (0, 0.30, 0), (4, 4.30, 5)]));
    }

    [Theory]
    [InlineData(RevitShape.Rectangle, 0.15, 0.45, "15x45")]
    [InlineData(RevitShape.Rectangle, 0.125, 0.30, "12,5x30")]
    [InlineData(RevitShape.Round, 0.30, 0.30, "ø30")]
    [InlineData(RevitShape.Other, 0.15, 0.45, null)]
    public void Section_is_written_in_centimeters(RevitShape shape, double width, double height, string? text) =>
        Assert.Equal(text, SectionText(new RevitSection("", "", shape, width, height)));
}
