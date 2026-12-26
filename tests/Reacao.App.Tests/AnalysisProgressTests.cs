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
        var canCancel = false;
        _s.Vm.PropertyChanged += (_, e) =>
        {
            if (e.PropertyName != nameof(_s.Vm.ProgressPercent) || _s.Vm.ProgressPercent is not { } p)
                return;
            seen.Add(p);
            if (seen.Count != 3)
                return;
            // Cancela dentro do terceiro aviso: cancelar depois de uma espera perdia para o fim da conta numa máquina carregada.
            canCancel = _s.Vm.CancelRunCommand.CanExecute(null);
            _s.Vm.CancelRunCommand.Execute(null);
        };
        // O começo é lido quando o texto aparece, antes de a conta sair para a outra thread.
        (bool Running, bool Indeterminate, string Text)? first = null;
        _s.Vm.StatusBar.PropertyChanged += (_, e) =>
        {
            if (e.PropertyName == nameof(_s.Vm.StatusBar.Analysis))
                first ??= (_s.Vm.IsRunning, _s.Vm.ProgressIndeterminate, _s.Vm.StatusBar.Analysis);
        };

        var run = _s.Vm.RunAnalysisAsync();
        Assert.Equal((true, true, "Montando o modelo e os casos…"), first); // montagem: sem contagem ainda
        await run;

        Assert.True(canCancel);

        Assert.False(_s.Vm.IsRunning);
        Assert.NotEmpty(seen);
        Assert.All(seen, p => Assert.InRange(p, 0, 100));
        Assert.Equal("Cálculo cancelado", _s.Vm.StatusBar.Analysis);
    }
}
