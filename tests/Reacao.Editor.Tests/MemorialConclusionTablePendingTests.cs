using Reacao.Codes.Memorial;
using Reacao.Core.Model;
using Reacao.Editor.Reports;
using Xunit;

namespace Reacao.Editor.Tests;

// Prédio de Paiva (26/12, depois do #1446): a nervurada saía "atende com pendência" (NERVURADA_SEM_ELS) só na linha da
// tabela do capítulo, e a conclusão não falava dela.
public sealed class MemorialConclusionTablePendingTests
{
    [Fact]
    public void Conclusion_cites_chapter_with_pending_table_row()
    {
        var slabs = new MemorialChapter("Lajes e punção", ["Lajes de concreto."],
            [new MemorialTable("Nervuradas", ["Laje", "Situação"], [["L2", "atende com pendência: confira à mão."]]) { Pending = new HashSet<int> { 0 } }]);

        var chapter = ProjectMemorial.Summary(new StructuralModel(), [], new HashSet<string> { "ELU 1" }, [], 0, chapters: [slabs]);

        Assert.Contains("Também há pendência em \"Lajes e punção\"", Assert.Single(chapter.Paragraphs, p => p.StartsWith("Conclusão:", StringComparison.Ordinal)), StringComparison.Ordinal);
    }
}
