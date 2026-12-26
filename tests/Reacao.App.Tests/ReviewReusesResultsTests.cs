using Reacao.Editor.Assistant;
using Reacao.Editor.Editing;
using Reacao.Editor.Results;
using Xunit;

namespace Reacao.App.Tests;

/// <summary>Sem rodar junto com os outros testes: a opção da rigidez das ligações e o último cálculo lido são um só para o processo.</summary>
[CollectionDefinition(nameof(ReviewReusesResultsTests), DisableParallelization = true)]
public sealed class SharedAnalysisState;

/// <summary>A revisão do modelo usa o cálculo que a tela já tem, só com o mesmo modelo e as mesmas opções.</summary>
[Collection(nameof(ReviewReusesResultsTests))]
public sealed class ReviewReusesResultsTests : IDisposable
{
    private readonly Shell _s = new();

    public void Dispose() => _s.Dispose();

    [Fact]
    public async Task Review_reuses_the_results_until_an_edit()
    {
        await _s.Vm.OpenExampleAsync();
        await _s.Vm.RunAnalysisAsync();
        await _s.Vm.OpenModelReviewAsync();
        var document = _s.Vm.Session.Document;
        Assert.Same(_s.Vm.LastResults, AssistantReports.Analyze(document));
        // Um documento igual, mas outro objeto, calcula do zero: a lista sai a mesma.
        var rows = _s.Vm.ModelReview!.Rows.ToList();
        var fresh = AssistantReports.Review(document with { }, "");
        Assert.Equal(System.Text.Json.JsonSerializer.Serialize(fresh), System.Text.Json.JsonSerializer.Serialize(_s.Vm.ModelReview.Report));

        _s.Vm.Session.History.Execute(ModelEdits.AddNode(50, 50, 50));
        await _s.Vm.OpenModelReviewAsync();
        Assert.NotSame(_s.Vm.LastResults, AssistantReports.Analyze(_s.Vm.Session.Document));
        Assert.True(_s.Vm.ModelReview.Rows.Count > rows.Count, "o nó solto da edição não apareceu na revisão");
    }

    [Fact]
    public async Task Second_order_results_are_not_the_linear_ones_the_review_needs()
    {
        await _s.Vm.OpenExampleAsync();
        await _s.Vm.RunAnalysisAsync(secondOrder: true);
        await _s.Vm.OpenModelReviewAsync();
        Assert.NotSame(_s.Vm.LastResults, AssistantReports.Analyze(_s.Vm.Session.Document));
    }

    /// <summary>A caixa da tela de ligações liga a opção do Motor (8.3), que fica fora do documento.</summary>
    [Fact]
    public async Task Changing_the_connection_stiffness_option_calculates_again()
    {
        await _s.Vm.OpenExampleAsync();
        await _s.Vm.RunAnalysisAsync();
        _s.Vm.OpenConnections();
        var connections = _s.Vm.Connections!;
        try
        {
            connections.UseStiffness = false;
            Assert.False(AnalysisRunner.UseConnectionStiffness);
            await _s.Vm.OpenModelReviewAsync();
            var without = AssistantReports.Analyze(_s.Vm.Session.Document);
            Assert.NotSame(_s.Vm.LastResults, without);
            connections.UseStiffness = true;
            Assert.NotSame(without, AssistantReports.Analyze(_s.Vm.Session.Document));
        }
        finally
        {
            connections.UseStiffness = true;
        }
    }
}
