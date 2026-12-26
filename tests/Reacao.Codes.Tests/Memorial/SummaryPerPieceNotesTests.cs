using Reacao.Codes.Design;
using Reacao.Codes.Memorial;
using Reacao.Codes.Trail;
using Reacao.Core.Model;

namespace Reacao.Codes.Tests.Memorial;

// Ressalvas da entrega do prédio de Paiva (26/12): uma mensagem de espaçamento livre por viga enchia a lista e as outras
// ressalvas caíam em "Mais 250 ressalva(s) no memorial técnico".
public class SummaryPerPieceNotesTests
{
    private static ApostilaElement Element(int id, params CriteriaIssue[] notes) =>
        new($"Barra {id}", "ABNT NBR 6118",
            [new MemberCheck("F", "Flexão", new NormReference("ABNT NBR 6118", "2023", "17"), "ELU", 0, 0.5, new CalcStep { Id = "F", Title = "F" })], notes);

    [Fact]
    public void Code_with_one_text_per_piece_becomes_one_line()
    {
        var elements = Enumerable.Range(1, 20)
            .Select(i => Element(i, new CriteriaIssue(CriteriaIssueKind.Deviation, "ESPACO", $"Viga {i}: barras a {i} mm."), new CriteriaIssue(CriteriaIssueKind.Note, "OUTRA", "Nota comum.")))
            .Append(Element(99, new CriteriaIssue(CriteriaIssueKind.Note, "RARA", "Nota rara."))).ToList();

        var html = new ApostilaDocument(ApostilaLevel.Summary, MemorialBuilder.Build(new StructuralModel()), elements).ToHtml();

        Assert.Contains("Uma ressalva diferente em cada elemento. Por exemplo: Viga", html, StringComparison.Ordinal);
        Assert.Contains("20 elementos", html, StringComparison.Ordinal);
        Assert.Contains("Nota comum.", html, StringComparison.Ordinal);
        Assert.Contains("Nota rara.", html, StringComparison.Ordinal);
        Assert.DoesNotContain("ressalva(s) no memorial técnico", html, StringComparison.Ordinal);
    }
}
