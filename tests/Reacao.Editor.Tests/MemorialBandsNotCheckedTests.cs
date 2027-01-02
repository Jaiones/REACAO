using Reacao.Codes;
using Reacao.Codes.Design;
using Reacao.Codes.Memorial;
using Reacao.Codes.Trail;
using Reacao.Core.Model;
using Reacao.Editor.Reports;
using Xunit;

namespace Reacao.Editor.Tests;

// Memorial do Beachlife (01/01/2027): a faixa "acima de 100 %" contava 24 peças e o quadro "não atendem" 23, porque a viga
// não verificada (conta parcial com 1,58) entrava nas faixas; e o quadro da estabilidade dizia "a pior combinação em cada
// direção" sobre 186 linhas, as que não passam.
public sealed class MemorialBandsNotCheckedTests
{
    private static ApostilaElement Element(int member, double u, bool notChecked = false) =>
        new($"Barra {member}", "ABNT NBR 6118", [new MemberCheck("t", "Flexão", new NormReference("ABNT NBR 6118", "2023", "17"), "ELU 1", 0, u, new CalcStep { Id = "t", Title = "t" })],
            notChecked ? [new CriteriaIssue(CriteriaIssueKind.Error, "X", "ancoragem não verificada")] : [])
        { Group = ProjectMemorial.ConcreteGroup, Member = member };

    [Fact]
    public void Not_checked_element_stays_out_of_the_bands()
    {
        var chapter = ProjectMemorial.Summary(new StructuralModel(), [Element(1, 1.2), Element(2, 1.58, notChecked: true), Element(3, 0.5)], new HashSet<string> { "ELU 1" }, [], 0);

        var bands = Assert.Single(chapter.Tables, t => t.Title == "Elementos por faixa de aproveitamento");
        Assert.Equal(["0", "1", "0", "0", "0", "1"], bands.Rows.Select(r => r[1]));
    }

    [Fact]
    public void Stability_title_says_it_keeps_the_failing_ones()
    {
        Assert.Equal("γz e B2: a pior combinação em cada direção (de 48 calculadas)", ProjectMemorial.StabilityTitle(48, 0));
        Assert.Equal("γz e B2: a pior combinação em cada direção e as que não passam (de 2752 calculadas)", ProjectMemorial.StabilityTitle(2752, 176));
    }
}
