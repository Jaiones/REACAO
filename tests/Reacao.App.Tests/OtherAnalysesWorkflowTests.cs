using Reacao.App.ViewModels;
using Reacao.App.ViewModels.Panes;
using Xunit;

namespace Reacao.App.Tests;

/// <summary>Botões P-Delta, Modal e Flambagem da aba Análise, com as configurações da aba Configuração.</summary>
public sealed class OtherAnalysesWorkflowTests : IDisposable
{
    private readonly Shell _s = new();

    public void Dispose() => _s.Dispose();

    private ResultsDisplay R => _s.Vm.ResultsView;

    [Fact]
    public async Task Modal_and_buckling_join_the_static_results_and_show_their_modes()
    {
        await _s.Vm.OpenExampleAsync();
        Assert.True(_s.Vm.Registry.Get("analysis.modal").IsEnabled);
        await _s.Vm.RunAnalysisAsync();
        var statics = _s.Vm.LastResults.States.Count;

        // Configuração: 3 modos de vibração e 2 de flambagem.
        _s.Vm.Registry.Run("criteria.analysis");
        var modes = _s.Vm.Criteria!.AnalysisFields.OfType<TextField>().First(f => f.Label == "Número de modos");
        modes.Text = "3";
        modes.CommitCommand.Execute(null);
        Assert.Equal(3, _s.Vm.Session.Document.Analysis.Modal.Modes);
        var bModes = _s.Vm.Criteria!.AnalysisFields.OfType<TextField>().Last(f => f.Label == "Número de modos");
        bModes.Text = "2";
        bModes.CommitCommand.Execute(null);
        Assert.Equal(2, _s.Vm.Session.Document.Analysis.Buckling.Modes);

        // Calcular de novo (o documento mudou) e juntar a modal.
        await _s.Vm.RunAnalysisAsync();
        await _s.Vm.RunModeAnalysisAsync(Reacao.Editor.Results.ResultKind.Mode);
        Assert.Equal(statics + 3, _s.Vm.LastResults.States.Count);
        Assert.Equal("Modos de vibração", R.SelectedGroup!.Label);
        Assert.Equal(3, R.States.Count);
        Assert.Matches(@"^Modo 1 — [\d,]+ Hz \(T = [\d,]+ s, massa \d+%\)$", R.States[0].Label);
        Assert.NotEmpty(R.Overlay!.Deformed);

        await _s.Vm.RunModeAnalysisAsync(Reacao.Editor.Results.ResultKind.Buckling);
        Assert.Equal("Flambagem", R.SelectedGroup!.Label);
        Assert.Matches(@"^Modo 1 — λ = [\d,]+$", R.States[0].Label);
        Assert.Contains("Modos de vibração", R.Groups.Select(g => g.Label)); // a modal continua lá
    }

    [Fact]
    public async Task PDelta_button_runs_the_combinations_in_second_order()
    {
        await _s.Vm.OpenExampleAsync();
        await _s.Vm.RunAnalysisAsync(secondOrder: true);
        // O galpão de exemplo perde rigidez em 2ª ordem em algumas combinações: a mensagem diz qual.
        Assert.Contains(_s.Vm.LastResults.Messages, m => m.Text.Contains("2ª ordem"));
        Assert.Contains(_s.Vm.LastResults.States, s => s.Kind == Reacao.Editor.Results.ResultKind.Combination
            && s.State is Reacao.Solver.AnalysisResult);
    }
}
