using Xunit;

namespace Reacao.App.Tests;

// 5.4f: tabelas de resultados na tela, acompanhando o estado da barra de resultados (números conferidos no Editor).
public sealed class ResultTablesTests : IDisposable
{
    private readonly Shell _s = new();

    public void Dispose() => _s.Dispose();

    [Fact]
    public async Task Tables_follow_the_state_shown()
    {
        await _s.Vm.OpenExampleAsync();
        Assert.False(_s.Vm.Registry.Get("results.tables").IsEnabled);
        _s.Vm.RunAnalysisNow();
        Assert.True(_s.Vm.Registry.Run("results.tables"));
        var t = _s.Vm.ResultTables!;
        Assert.Equal(28, t.Displacements.Count); // os 28 nós do galpão de exemplo
        Assert.Equal(8, t.Reactions.Count); // 8 apoios
        Assert.All(t.Reactions, r => Assert.Equal("", r.Limit));
        Assert.NotEmpty(t.Forces);

        var envelope = _s.Vm.ResultsView.Set.States.Count - 1;
        _s.Vm.ResultsView.SelectState(envelope);
        Assert.Empty(t.Displacements);
        Assert.Equal(16, t.Reactions.Count); // máximo e mínimo por apoio
        Assert.Equal(_s.Vm.ResultsView.SelectedState!.Label, t.Caption);
    }
}
