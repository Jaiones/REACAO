using Reacao.App.ViewModels;
using Reacao.Editor.Document;
using Reacao.Editor.Results;
using Xunit;

namespace Reacao.App.Tests;

// Pedido do Motor (25/12), antes de subir o limite de 2.000 combinações: a verificação e o memorial usam o cartão de
// progresso do cálculo, com o Cancelar; e o erro de memória insuficiente aparece na tela em vez de "sem combinação".
public sealed class VerificationProgressTests : IDisposable
{
    private readonly Shell _s = new();

    public void Dispose() => _s.Dispose();

    private sealed class CancelledWork : ILongWork
    {
        public Task<T> RunAsync<T>(string stage, Func<IProgress<AnalysisProgress>, CancellationToken, T> work)
        {
            using var cancel = new CancellationTokenSource();
            cancel.Cancel();
            return Task.FromResult(work(new Progress<AnalysisProgress>(), cancel.Token));
        }
    }

    [Fact]
    public async Task Long_work_shows_the_card_and_stops_on_cancel()
    {
        var started = new TaskCompletionSource();
        var run = _s.Vm.RunAsync(_s.L["progress.stage.members"], (progress, token) =>
        {
            progress.Report(new AnalysisProgress(1, 4, ""));
            started.SetResult();
            token.WaitHandle.WaitOne(TimeSpan.FromSeconds(30));
            token.ThrowIfCancellationRequested();
            return 1;
        });
        await started.Task.WaitAsync(TestContext.Current.CancellationToken);

        Assert.True(_s.Vm.IsRunning);
        Assert.Equal(_s.L["progress.title.checks"], _s.Vm.ProgressTitle);
        _s.Vm.CancelAnalysis();

        await Assert.ThrowsAnyAsync<OperationCanceledException>(() => run);
        Assert.False(_s.Vm.IsRunning);
        Assert.Equal(_s.L["progress.cancelled"], _s.Vm.StatusBar.Analysis);
    }

    [Fact]
    public async Task Cancelled_check_leaves_the_band_empty_and_says_so()
    {
        _s.Vm.Session.OpenJson(Examples.Read("galpao-20x18.reacao"));
        _s.Vm.RunAnalysisNow();
        Assert.True(_s.Vm.Registry.Run("design.steel"));
        await _s.Vm.LastOperation;
        var pane = _s.Vm.MemberChecks!;
        Assert.NotEmpty(pane.Rows);
        Assert.False(_s.Vm.IsRunning);

        pane.Work = new CancelledWork();
        await pane.RunAsync(_s.Vm.LastResults!, ModelBridge.ToModel(_s.Vm.Session.Document));

        Assert.Empty(pane.Rows);
        Assert.Null(pane.Colors);
        Assert.Equal(_s.L["checks.cancelled"], pane.Message);
    }

    [Fact]
    public async Task Memory_short_is_shown_instead_of_no_combination()
    {
        _s.Vm.Session.OpenJson(Examples.Read("galpao-20x18.reacao"));
        _s.Vm.RunAnalysisNow();
        Assert.True(_s.Vm.Registry.Run("design.steel"));
        await _s.Vm.LastOperation;
        var model = ModelBridge.ToModel(_s.Vm.Session.Document);
        const string text = "As 12096 combinações precisam de cerca de 9,9 GB e há 1,0 GB livres. Nada foi calculado.";
        var set = new ResultSet(1, _s.Vm.LastResults!.Model, [], [new ResultMessage(MessageSeverity.Error, "MEMORIA_INSUFICIENTE", text, [])]);

        await _s.Vm.MemberChecks!.RunAsync(set, model);

        Assert.Equal(text, _s.Vm.MemberChecks.Message);
    }
}
