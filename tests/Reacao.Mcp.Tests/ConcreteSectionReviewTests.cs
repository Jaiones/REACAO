using Reacao.Editor.Assistant;
using Reacao.Editor.Session;
using Xunit;

namespace Reacao.Mcp.Tests;

/// <summary>
/// Conferência das seções depois da proposta (<see cref="ConcreteSectionReview"/>): o pilar de 20 × 20 do pórtico de 6 m com
/// 40 kN/m na viga reprova na verificação do concreto (NBR 6118, a mesma do memorial); a rodada sugere a menor seção das
/// opções do "como faço passar" que atende, calcula de novo e devolve antes e depois, sem mexer no documento até aceitar.
/// </summary>
public sealed class ConcreteSectionReviewTests
{
    [Fact]
    public void Failing_column_gets_the_smallest_passing_section_and_nothing_changes_until_accepted()
    {
        var s = new DocumentSession();
        EndToEndTests.Approve(s, """
            [{"tipo":"gerar_portico","vaos":[6],"alturas":[3],"secaoPilar":"Ret 20x20","secaoViga":"Ret 20x60","material":"C30","apoio":"engaste"},
             {"tipo":"acrescentar_caso","nome":"G","natureza":"permanente","pesoProprio":true},
             {"tipo":"acrescentar_caso","nome":"Q","natureza":"variavel"}]
            """);
        var beam = s.Document.Members.Values.Single(m => m.Section.Name == "Ret 20x60").Id;
        EndToEndTests.Approve(s, $$"""
            [{"tipo":"acrescentar_carga_barra","caso":"Q","barras":[{{beam}}],"valor":-40},
             {"tipo":"gerar_combinacoes"}]
            """);
        var before = s.Document;
        var steps = new List<string>();

        var result = ConcreteSectionReview.Run(before, progress: new SyncProgress(steps.Add), cancellationToken: TestContext.Current.CancellationToken);

        Assert.Same(before, s.Document);
        // os dois pilares (ancoragem no topo) e a viga (ancoragem no apoio) reprovam; com as trocas todas, nenhum
        Assert.Equal(3, result.FailingBefore);
        Assert.Equal(0, result.FailingAfter);
        Assert.InRange(result.Analyses, 2, 1 + ConcreteSectionReview.MaxRounds);
        Assert.Contains(steps, x => x.StartsWith("cálculo", StringComparison.Ordinal));
        Assert.Equal(3, result.Rows.Count);
        Assert.All(result.Rows, r => Assert.True(r.Ok));
        var column = result.Rows.First(r => r.Column && r.Before == "Ret 20x20");
        Assert.NotEqual(column.Before, column.After);
        Assert.True(column.UtilizationBefore > 1);
        Assert.InRange(column.UtilizationAfter!.Value, 0, 1);

        s.History.Execute(ConcreteSectionReview.Accept(result.Rows)!);
        Assert.Equal(column.After, s.Document.Members[column.Member].Section.Name);
    }

    [Fact]
    public void Stops_when_cancelled()
    {
        var s = new DocumentSession();
        EndToEndTests.Approve(s, """
            [{"tipo":"gerar_portico","vaos":[6],"alturas":[3],"secaoPilar":"Ret 20x20","secaoViga":"Ret 20x60","material":"C30","apoio":"engaste"},
             {"tipo":"acrescentar_caso","nome":"G","natureza":"permanente","pesoProprio":true},
             {"tipo":"gerar_combinacoes"}]
            """);
        using var cancel = new CancellationTokenSource();
        cancel.Cancel();
        Assert.ThrowsAny<OperationCanceledException>(() => ConcreteSectionReview.Run(s.Document, cancellationToken: cancel.Token));
    }

    private sealed class SyncProgress(Action<string> report) : IProgress<string>
    {
        public void Report(string value) => report(value);
    }
}
