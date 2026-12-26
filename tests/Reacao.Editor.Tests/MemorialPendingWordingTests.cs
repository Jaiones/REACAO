using Reacao.Codes;
using Reacao.Codes.Design;
using Reacao.Codes.Memorial;
using Reacao.Codes.Trail;
using Reacao.Core.Model;
using Reacao.Editor.Reports;
using Xunit;

namespace Reacao.Editor.Tests;

// "Atende com pendência" nunca pode sair como "atende" (coordenador, 26/12): a linha do grupo no "Resumo dos resultados"
// dizia "todos atendem, 2 com pendência".
public sealed class MemorialPendingWordingTests
{
    private static ApostilaElement Element(int member, double u, bool pending) =>
        new($"Barra {member}", "ABNT NBR 8800", [new MemberCheck("t", "Compressão", new NormReference("ABNT NBR 8800", "2024", "5.3"), "ELU 1", 0, u, new CalcStep { Id = "t", Title = "t" })],
            pending ? [new CriteriaIssue(CriteriaIssueKind.Note, "SEM_SERVICO", "Sem combinação de serviço.")] : [])
        { Group = ProjectMemorial.SteelGroup, Member = member };

    [Fact]
    public void Group_line_does_not_call_pending_elements_all_ok()
    {
        var chapter = ProjectMemorial.Summary(new StructuralModel(), [Element(1, 0.2, false), Element(2, 0.5, true), Element(3, 0.7, true)], new HashSet<string> { "ELU 1" }, [], 0);

        var line = Assert.Single(chapter.Paragraphs, p => p.StartsWith("Barras de aço:", StringComparison.Ordinal));
        Assert.EndsWith("; atendem, 2 deles com pendência.", line, StringComparison.Ordinal);
        Assert.DoesNotContain("todos atendem", line, StringComparison.Ordinal);
    }
}
