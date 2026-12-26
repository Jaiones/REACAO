using Reacao.Codes.Memorial;
using Reacao.Core.Model;

namespace Reacao.Codes.Tests.Memorial;

// Resumido: linha "atende com pendência" de tabela longa não some (como a que não atende).
public class SummaryKeepsPendingRowsTests
{
    [Fact]
    public void Long_table_keeps_every_pending_row()
    {
        var rows = Enumerable.Range(0, 40).Select(i => (IReadOnlyList<string>)[$"E{i}"]).ToList();
        var table = new MemorialTable("Lajes", ["Laje"], rows) { Failing = new HashSet<int> { 25 }, Pending = new HashSet<int> { 33 } };
        var doc = new ApostilaDocument(ApostilaLevel.Summary, MemorialBuilder.Build(new StructuralModel()), [])
        { Opening = [new MemorialChapter("Resumo", [], [table])] };

        var html = doc.ToHtml();

        Assert.Contains("22 de 40, todas as que não atendem ou têm pendência", html, StringComparison.Ordinal);
        Assert.Contains("<td>E33</td>", html, StringComparison.Ordinal);
        Assert.DoesNotContain("<td>E30</td>", html, StringComparison.Ordinal);
    }
}
