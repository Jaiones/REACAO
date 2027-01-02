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

    /// <summary>
    /// Pórtico de 6 × 5 m com as vigas de borda de 15 × 40 e, no meio delas, uma viga de 20 × 50 apoiada (compatibilidade: a
    /// de borda gira junto com ela) e um balanço de 2 m (equilíbrio: sem a torção da borda o balanço cai).
    /// </summary>
    private static DocumentSession Torsion(bool cantilever)
    {
        var s = new DocumentSession();
        string B(double xi, double yi, double xf, double yf, string sec) =>
            $$"""{"tipo":"acrescentar_barra","xi":{{xi}},"yi":{{yi}},"zi":3,"xf":{{xf}},"yf":{{yf}},"zf":3,"secao":"{{sec}}","material":"C30","funcao":"viga"}""";
        string C(double x, double y) => $$"""{"tipo":"acrescentar_barra","xi":{{x}},"yi":{{y}},"zi":0,"xf":{{x}},"yf":{{y}},"zf":3,"secao":"Ret 30x30","material":"C30","funcao":"pilar"}""";
        var ops = new List<string> { C(0, 0), C(6, 0), C(0, 5), C(6, 5), B(0, 0, 3, 0, "Ret 15x40"), B(3, 0, 6, 0, "Ret 15x40"), B(0, 5, 3, 5, "Ret 15x40"), B(3, 5, 6, 5, "Ret 15x40"),
            B(0, 0, 0, 5, "Ret 20x50"), B(6, 0, 6, 5, "Ret 20x50"), cantilever ? B(3, 0, 3, -2, "Ret 20x50") : B(3, 0, 3, 5, "Ret 20x50") };
        EndToEndTests.Approve(s, "[" + string.Join(",", ops) + """
            ,{"tipo":"definir_apoio","pontos":[[0,0,0],[6,0,0],[0,5,0],[6,5,0]],"apoio":"engaste"},
             {"tipo":"acrescentar_caso","nome":"G","natureza":"permanente","pesoProprio":true},
             {"tipo":"acrescentar_caso","nome":"Q","natureza":"variavel"}]
            """);
        var loaded = s.Document.Members.Values.Single(m => m.Start.X == 3 && m.End.X == 3).Id;
        EndToEndTests.Approve(s, $$"""
            [{"tipo":"acrescentar_carga_barra","caso":"Q","barras":[{{loaded}}],"valor":{{(cantilever ? -15 : -40)}}},
             {"tipo":"gerar_combinacoes"}]
            """);
        return s;
    }

    [Theory]
    [InlineData(false)]
    [InlineData(true)]
    public void Torsion_of_compatibility_is_neglected_and_of_equilibrium_is_kept(bool cantilever)
    {
        var s = Torsion(cantilever);
        var result = ConcreteSectionReview.Run(s.Document, cancellationToken: TestContext.Current.CancellationToken);
        foreach (var r in result.Rows)
            TestContext.Current.TestOutputHelper?.WriteLine($"{r.Member} {r.Before} → {r.After} t={r.Torsion} eq={r.Equilibrium} {r.UtilizationBefore}({r.GoverningBefore}) → {r.UtilizationAfter}({r.GoverningAfter}) ok={r.Ok}");
        var edge = result.Rows.Where(r => r.GoverningBefore == "TORCAO").ToList();
        Assert.NotEmpty(edge);
        if (cantilever)
            Assert.All(edge, r => Assert.Null(r.Torsion));
        else
            Assert.All(edge, r => Assert.Equal(ConcreteSectionReview.NeglectedTorsion, r.Torsion));
    }

    [Fact]
    public void Beam_sizes_prefer_wider_and_stay_constructible()
    {
        var s = Torsion(false);
        var beam = s.Document.Members.Values.First(m => m.Section.Name == "Ret 15x40");
        var sizes = ConcreteSectionReview.Sizes(beam, 15, 40).ToList();
        // na mesma área, a mais larga primeiro: 20 × 45 (900) antes de 15 × 60 (900)
        Assert.True(sizes.IndexOf((20, 45)) < sizes.IndexOf((15, 60)));
        Assert.All(sizes, x => Assert.True(x.H <= ConcreteSectionReview.MaxDepthRatio * x.B && x.H <= 100));
        Assert.DoesNotContain((15, 80), sizes);
        Assert.Contains((30, 40), sizes);
    }

    private sealed class SyncProgress(Action<string> report) : IProgress<string>
    {
        public void Report(string value) => report(value);
    }
}
