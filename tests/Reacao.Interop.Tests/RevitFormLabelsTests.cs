using Xunit;
using Reacao.Interop.Revit;
using static Reacao.Interop.Revit.RevitFormLabels;

namespace Reacao.Interop.Tests;

public class RevitFormLabelsTests
{
    [Fact]
    public void Labels_of_a_frame_stay_beside_their_pieces_and_clear_of_everything()
    {
        // Planta em 1:50: pilares 15x30 em x = 0 e 97, vigas de 15 entre eles, uma viga no meio e as cadeias de cota em cima e à esquerda.
        double[] rows = [0, 54, 116, 178];
        var columns = rows.SelectMany(y => new[] { 0.0, 97 }.Select(x => new RevitSheetArea(x - 1.5, y - 3, 3, 6))).ToList();
        var beams = rows.Select(y => (From: (X: 1.5, Y: y), To: (X: 95.5, Y: y))).Concat([(From: (X: 48.5, Y: 0.0), To: (X: 48.5, Y: 178.0)), (From: (X: 0.0, Y: 3.0), To: (X: 0.0, Y: 175.0))]).ToList();
        List<RevitFormLabel> labels = [.. beams.Select(b => b.From.X == b.To.X ? OfBeam(4, 29, b.From, b.To, 3) : OfBeam(29, 4, b.From, b.To, 3)), .. columns.Select(c => OfColumn(29, 3, c)), OfSlab(10, 3, new(0, 0, 97, 178))];
        List<RevitSheetArea> pieces = [.. columns, .. beams.SelectMany(b => Strip(b.From, b.To, 3))];
        List<RevitSheetArea> lines = [new(0, 189, 97, 0), new(0, 196, 97, 0), new(-9.5, 0, 0, 178), new(-16.5, 0, 0, 178), new(0, 181, 0, 15), new(97, 181, 0, 15)];

        var boxes = Place(labels, pieces, lines).Zip(labels, (at, l) => new RevitSheetArea(at.X - l.Width / 2, at.Y - l.Height / 2, l.Width, l.Height)).ToList();

        Assert.DoesNotContain(boxes, b => pieces.Concat(lines).Any(p => RevitSheetLayout.Touches(b, p, 0)));
        Assert.DoesNotContain(boxes, b => boxes.Any(o => o != b && RevitSheetLayout.Touches(b, o, 0)));
        // Nenhuma etiqueta de viga ou pilar a mais de 1,1 mm da peça dela.
        var own = beams.Select(b => Strip(b.From, b.To, 3).Single()).Concat(columns).ToList();
        Assert.All(own.Zip(boxes), p => Assert.True(RevitSheetLayout.Touches(p.First, p.Second, 1.1)));
    }

    [Fact]
    public void Labels_of_footings_stay_outside_them_and_clear_of_axes_and_measures()
    {
        // Sapatas de 46 x 40 mm em 1:50, com os eixos pelo meio, 12 mm entre as duas filas e as cotas embaixo e à esquerda de cada uma.
        List<RevitSheetArea> footings = [.. from x in new[] { 0.0, 90 } from y in new[] { 0.0, 52, 150 } select new RevitSheetArea(x, y, 46, 40)];
        List<RevitSheetArea> lines = [.. footings.SelectMany(f => new RevitSheetArea[] { new(f.X, f.Y - 6, f.Width, 6), new(f.X - 8, f.Y, 6, f.Height) }),
            .. new[] { 23.0, 113 }.Select(x => new RevitSheetArea(x - 0.5, -30, 1, 260)), .. new[] { 20.0, 72, 170 }.Select(y => new RevitSheetArea(-30, y - 0.5, 200, 1))];
        List<RevitFormLabel> labels = [.. footings.SelectMany(f => new[] { OfFooting(16, 3, f), OfFooting(6, 3, f) })];

        var boxes = Place(labels, footings, lines).Zip(labels, (at, l) => new RevitSheetArea(at.X - l.Width / 2, at.Y - l.Height / 2, l.Width, l.Height)).ToList();

        Assert.DoesNotContain(boxes, b => footings.Concat(lines).Any(p => RevitSheetLayout.Touches(b, p, 0)));
        Assert.DoesNotContain(boxes, b => boxes.Any(o => o != b && RevitSheetLayout.Touches(b, o, 0)));
        Assert.All(boxes.Select((b, i) => (b, footings[i / 2])), p => Assert.True(RevitSheetLayout.Touches(p.b, p.Item2, 10.1)));
    }

    [Fact]
    public void Strip_of_an_inclined_beam_leaves_the_corner_of_its_rectangle_free()
    {
        var strip = Strip((0, 0), (60, 60), 3).ToList();

        Assert.DoesNotContain(strip, s => RevitSheetLayout.Touches(s, new(5, 40, 15, 10), 0));
        Assert.Contains(strip, s => RevitSheetLayout.Touches(s, new(29, 29, 2, 2), 0));
    }

    [Fact]
    public void Name_of_a_beam_goes_to_another_span_only_when_a_line_crosses_it_in_the_longest()
    {
        List<((double, double) From, (double, double) To, double Thickness)> spans = [((0, 0), (0, 40), 3), ((0, 50), (0, 80), 3), ((0, 90), (0, 100), 3)];

        Assert.InRange(Place([OfBeam(4, 20, spans)], [], []).Single().Y, 10, 30);
        Assert.InRange(Place([OfBeam(4, 20, spans)], [], [new(-10, 15, 20, 0), new(-10, 28, 20, 0)]).Single().Y, 60, 70);
    }

    [Fact]
    public void Spans_on_both_sides_of_a_column_are_one_run()
    {
        List<((double, double) From, (double, double) To, double Thickness)> spans = [((0, 50), (0, 80), 3), ((0, 42), (0, 10), 3), ((0, 120), (0, 140), 3)];

        Assert.Equal([((0, 10), (0, 80), 3), ((0, 120), (0, 140), 3)], Joined(spans));
    }

    [Fact]
    public void Each_run_of_the_same_section_takes_the_name()
    {
        // V110: 20x60, 24x60 no meio e 20x60 de novo, com um pilar no meio do trecho de baixo; a sobra curta não leva o nome.
        List<((double, double) From, (double, double) To, double Thickness)> spans = [((0, 50), (0, 90), 4), ((0, 10), (0, 40), 4), ((0, 145), (0, 175), 4), ((0, 230), (0, 240), 4)];

        Assert.Equal([0, 2], Runs(spans).Select(r => r.Longest));
    }
}
