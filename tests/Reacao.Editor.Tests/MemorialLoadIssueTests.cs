using Reacao.Codes;
using Reacao.Codes.Design;
using Reacao.Codes.Memorial;
using Reacao.Codes.Trail;
using Reacao.Core.Model;
using Reacao.Editor.Reports;
using Xunit;

namespace Reacao.Editor.Tests;

// Fila do João (25/12): com a carga do pano numa barra errada a soma das reações confere, então só a pendência acusava. O
// resumo de abertura agora avisa e a conclusão não diz "todos atendem" sem a ressalva.
public sealed class MemorialLoadIssueTests
{
    [Fact]
    public void Panel_load_that_missed_its_members_is_in_the_summary_and_the_conclusion()
    {
        var element = new ApostilaElement("Barra 1", "ABNT NBR 8800",
            [new MemberCheck("t", "Compressão", new NormReference("ABNT NBR 8800", "2024", "5.3"), "ELU 1", 0, 0.5, new CalcStep { Id = "t", Title = "t" })], [])
            { Group = ProjectMemorial.SteelGroup, Member = 1 };
        string[] issues = ["Pano 1 (cobertura): 1 barra(s) no plano do pano, dentro dele, sem carga do pano (2); confira se os nós estão no plano."];

        var chapter = ProjectMemorial.Summary(new StructuralModel(), [element], new HashSet<string> { "ELU 1" }, [], 1, loadIssues: issues);

        Assert.Contains(chapter.Paragraphs, p => p.StartsWith("Cargas: 1 aviso(s) de carga que não chegou às barras", StringComparison.Ordinal));
        Assert.StartsWith("Conclusão: os elementos verificados atendem, mas há carga que não chegou às barras", chapter.Paragraphs[^1], StringComparison.Ordinal);
    }
}
