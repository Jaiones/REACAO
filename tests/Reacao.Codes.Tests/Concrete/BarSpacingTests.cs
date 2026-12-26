using Reacao.Codes.Concrete;
using Reacao.Codes.Design;
using Reacao.Codes.Trail;
using Reacao.Core.Model;
using Segment = Reacao.Codes.Concrete.ConcreteMemberDesigner.SpacingSegment;

namespace Reacao.Codes.Tests.Concrete;

// NBR 6118:2023, 18.3.2.2: espaçamento livre entre faces ≥ max(20 mm, φ, 1,2·d_máx) na horizontal e
// max(20 mm, φ, 0,5·d_máx) na vertical, também nas emendas por traspasse. Com brita 1 (19 mm): 22,8 mm e 20 mm.
public class BarSpacingTests
{
    private static readonly Vector3 X = new(1, 0, 0);

    private static Segment Bar(int member, string mark, double phi, double y, double z, double x0 = 0, double x1 = 6, bool column = false) =>
        new(member, column, mark, phi, new(x0, y, z), new(x1, y, z), Vector3.Zero, X);

    [Fact]
    public void Bars_closer_than_the_clear_spacing_are_flagged_with_the_place()
    {
        // φ12,5 a 30 mm entre eixos: 17,5 mm livres contra 22,8 mm, na viga 2 só de x = 5 a 6 m (negativa que entra no vizinho).
        var issues = ConcreteMemberDesigner.ClearSpacing([Bar(1, "N1", 0.0125, 0, 0.5), Bar(2, "N4", 0.0125, 0.030, 0.5, 5, 7)]);
        Assert.Equal(2, issues.Count); // um aviso em cada viga
        var one = issues.Single(i => i.Member == 1);
        Assert.Equal(("N1", 2, "N4"), (one.Mark, one.OtherMember, one.OtherMark));
        Assert.Equal(0.0175, one.Clear, 9);
        Assert.Equal(1.2 * 0.019, one.Required, 9);
        Assert.Equal(5, one.X, 6);
        Assert.Equal(1, one.Length, 6);
        Assert.Equal("Barras N1 e N4 da peça 2 com 17,5 mm livres entre faces (mínimo 22,8 mm) a partir de x = 5,00 m, por 1,00 m: confira a montagem.", one.Message);
    }

    [Fact]
    public void Contact_laps_wide_enough_bars_short_overlaps_and_crossings_are_not_flagged()
    {
        Assert.Empty(ConcreteMemberDesigner.ClearSpacing(
        [
            Bar(1, "N1", 0.0125, 0, 0.5),
            Bar(2, "N1", 0.0125, 0.0125, 0.5, 5, 7), // traspasse por contato
            Bar(1, "N2", 0.0125, 0.0128 + 0.0228 + 0.0125, 0.5), // 22,8 mm livres da barra encostada
            Bar(3, "N1", 0.0125, 0.1, 0.5, 5.95, 8), // paralela por só 5 cm
            new(4, false, "N1", 0.0125, new(3, -1, 0.5), new(3, 1, 0.5), Vector3.Zero, new(0, 1, 0)), // cruza
        ]));
    }

    [Fact]
    public void Vertical_layers_use_twenty_millimetres_and_columns_among_themselves_are_left_out()
    {
        // Duas camadas de φ10 a 28 mm entre eixos: 18 mm livres contra 20 mm (0,5·19 = 9,5 mm não governa).
        var issue = Assert.Single(ConcreteMemberDesigner.ClearSpacing([Bar(1, "N1", 0.010, 0, 0.5), Bar(1, "N2", 0.010, 0, 0.528)]),
            i => i.Mark == "N1");
        Assert.Equal(0.020, issue.Required, 9);
        Assert.Empty(ConcreteMemberDesigner.ClearSpacing([Bar(5, "N1", 0.016, 0, 0, column: true), Bar(6, "N1", 0.016, 0.02, 0, column: true)]));
    }

    [Fact]
    public void Flagged_beam_gets_a_pending_note_with_the_worst_stretch()
    {
        // Testes, 26/12: a viga com folga abaixo de 18.3.2.2 saía "atende" sem pendência.
        var ok = new MemberCheckResult(1, null, [new MemberCheck("FLEXAO", "Flexão", new NormReference("ABNT NBR 6118", "2023", "17.2"), "ELU", 0, 0.5, new CalcStep { Id = "FLEXAO", Title = "Flexão" })], []);
        var other = ok with { MemberId = 2 };
        var issues = new[] { new SpacingIssue(1, "N1", 1, "N2", 0.2, 0.5, 0.012, 0.020), new SpacingIssue(1, "N3", 3, "N1", 1.0, 0.4, 0.002, 0.020) };
        var r = ConcreteMemberDesigner.WithSpacing([ok, other], issues);
        var note = Assert.Single(r[0].Notes);
        Assert.Equal("ESPACAMENTO_LIVRE", note.Id);
        Assert.True(PendingChecks.IsPending(note));
        Assert.Contains("2 trecho(s)", note.Message);
        Assert.Contains("2 mm livres", note.Message);
        Assert.Empty(r[1].Notes);
    }
}
