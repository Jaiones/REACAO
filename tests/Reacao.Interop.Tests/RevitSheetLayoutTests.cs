using Reacao.Interop.Revit;
using Xunit;
using static Reacao.Interop.Revit.RevitSheetLayout;

namespace Reacao.Interop.Tests;

public class RevitSheetLayoutTests
{
    /// <summary>Campo livre do carimbo A1 do projeto, até o quadro.</summary>
    private static readonly RevitSheetArea Area = new(26.6, 10, 632, 574);

    [Fact]
    public void What_is_already_clear_stays_and_the_rest_goes_to_the_nearest_free_place()
    {
        IReadOnlyList<RevitSheetArea>[] blocks =
        [
            [new(60, 300, 200, 200), new(60, 285, 60, 10)],
            [new(250, 300, 150, 200), new(250, 285, 60, 10)],
            [new(600, 100, 100, 50)],
        ];

        var shifts = Arrange(Area, blocks, 4);

        Assert.Equal((0, 0), shifts[0]);
        // A segunda vista anda só de lado, até a folga da primeira.
        Assert.Equal((14, 0), shifts[1]);
        // A tabela sai de cima do carimbo.
        Assert.Equal(658.6 - 700, shifts[2]!.Value.X, 6);
        Assert.Equal(0, shifts[2]!.Value.Y);
    }

    [Fact]
    public void Title_over_the_next_view_counts_as_overlap()
    {
        IReadOnlyList<RevitSheetArea>[] blocks = [[new(60, 300, 40, 200), new(60, 285, 60, 10)], [new(110, 280, 40, 220)]];

        var shifts = Arrange(Area, blocks, 4);

        Assert.Equal((14, 0), shifts[1]);
    }

    [Fact]
    public void Larger_block_goes_first_when_the_given_order_runs_out_of_room_and_what_does_not_fit_is_told()
    {
        RevitSheetArea small = new(0, 0, 100, 100);
        IReadOnlyList<RevitSheetArea>[] blocks = [[new(40, 40, 20, 20)], [new(0, 0, 100, 70)]];
        Assert.DoesNotContain(null, Arrange(small, blocks, 2));

        Assert.Null(Arrange(small, [[new(0, 0, 120, 20)]], 2)[0]);
        Assert.Single(Arrange(small, [[new(0, 0, 80, 80)], [new(0, 0, 80, 80)]], 2), s => s is null);
    }

    [Fact]
    public void Label_over_a_section_bubble_slides_along_its_bar()
    {
        (RevitSheetArea, bool)[] labels = [(new(100, 50, 40, 4), false), (new(300, 50, 40, 4), false)];
        RevitSheetArea[] bubble = [new(115, 20, 10, 60)];

        var shifts = Separate(labels, bubble, [], 1);

        Assert.Equal(0, shifts[0].Y);
        Assert.False(Touches(new(100 + shifts[0].X, 50, 40, 4), bubble[0], 1));
        Assert.Equal((0, 0), shifts[1]);
    }

    [Fact]
    public void Stacked_labels_part_without_entering_another_drawing()
    {
        (RevitSheetArea Box, bool)[] labels = [(new(100, 50, 40, 4), false), (new(110, 51, 40, 4), false)];
        RevitSheetArea[] drawing = [new(90, 58, 200, 20)];

        var shifts = Separate(labels, [], drawing, 1);

        var boxes = labels.Zip(shifts, (l, s) => l.Box with { X = l.Box.X + s.X, Y = l.Box.Y + s.Y }).ToList();
        Assert.False(Touches(boxes[0], boxes[1], 1));
        Assert.DoesNotContain(boxes, b => Touches(b, drawing[0], 0));
    }

    [Fact]
    public void Label_under_its_bar_does_not_jump_to_the_side_of_the_bar_length()
    {
        // Barra de cima com as pernas para baixo: a medida fica em cima dela, a etiqueta embaixo, e o balão do corte encosta na etiqueta.
        RevitSheetArea label = new(38, 2, 24, 2.5), drawing = new(0, 0, 100, 13), bubble = new(45, -10, 10, 11.8);

        var shift = Separate([(label, false)], [bubble], [drawing], 0.5)[0];

        Assert.False(Touches(label with { X = label.X + shift.X, Y = label.Y + shift.Y }, bubble, 0.5));
        Assert.Equal(0, shift.Y);
    }

    [Fact]
    public void Form_label_leaves_the_column_and_the_beam_it_was_born_on()
    {
        // Etiqueta do pilar em cima dele e da viga que chega pela direita.
        RevitSheetArea label = new(-4, -1, 29, 3), column = new(-1.5, -3, 3, 6), beam = new(1.5, -1.5, 90, 3);

        var shift = Separate([(label, false)], [], [], 0.5, [column, beam])[0];

        var at = label with { X = label.X + shift.X, Y = label.Y + shift.Y };
        Assert.False(Touches(at, column, 0.5));
        Assert.False(Touches(at, beam, 0.5));
    }
}
