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
    public void Cut_goes_through_the_free_span_nearest_to_the_middle()
    {
        Assert.Equal(7, CutAt(0, 10, [(0, 0.2), (4.0, 5.5), (8.5, 10)]), 6);
        Assert.Equal(5, CutAt(0, 10, [(0, 10)]), 6);
        Assert.Equal(5, CutAt(0, 10, []), 6);
    }
}
