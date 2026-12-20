using Xunit;

namespace Reacao.App.Tests;

// Cartão de progresso do cálculo (pedido do João, 20/12): etapa, porcentagem pelos estados prontos e Cancelar.
public sealed class AnalysisProgressTests : IDisposable
{
    private readonly Shell _s = new();

    public void Dispose() => _s.Dispose();

    [Fact]
    public async Task Run_reports_percent_and_cancel_stops_it()
    {
        await _s.Vm.OpenExampleAsync(Reacao.App.ViewModels.MainWindowViewModel.FullExample);
        var seen = new List<double>();
        _s.Vm.PropertyChanged += (_, e) =>
        {
            if (e.PropertyName == nameof(_s.Vm.ProgressPercent) && _s.Vm.ProgressPercent is { } p)
                lock (seen)
                    seen.Add(p);
        };

        var run = _s.Vm.RunAnalysisAsync();
        Assert.True(_s.Vm.IsRunning);
        Assert.True(_s.Vm.ProgressIndeterminate); // montagem: sem contagem ainda
        Assert.Equal("Montando o modelo e os casos…", _s.Vm.StatusBar.Analysis);
        // Espera alguns estados prontos e cancela.
        for (var i = 0; i < 400 && seen.Count < 3; i++)
            await Task.Delay(25, TestContext.Current.CancellationToken);
        Assert.True(_s.Vm.CancelRunCommand.CanExecute(null));
        _s.Vm.CancelRunCommand.Execute(null);
        await run;

        Assert.False(_s.Vm.IsRunning);
        Assert.NotEmpty(seen);
        Assert.All(seen, p => Assert.InRange(p, 0, 100));
        Assert.Equal("Cálculo cancelado", _s.Vm.StatusBar.Analysis);
    }
}
