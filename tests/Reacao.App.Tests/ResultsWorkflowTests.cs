using Reacao.App.ViewModels;
using Reacao.App.ViewModels.Panes;
using Reacao.Editor.Editing;
using Reacao.Editor.Results;
using Reacao.Editor.Scene;
using Xunit;

namespace Reacao.App.Tests;

public sealed class ResultsWorkflowTests : IDisposable
{
    private readonly Shell _s = new();

    public void Dispose() => _s.Dispose();

    private ResultsDisplay R => _s.Vm.ResultsView;

    [Fact]
    public async Task Running_the_example_shows_cases_combinations_and_envelope()
    {
        await _s.Vm.OpenExampleAsync();
        Assert.False(_s.Vm.Registry.Get("results.deformed").IsEnabled);
        await _s.Vm.RunAnalysisAsync();

        Assert.Equal(ResultsState.Available, _s.Vm.Results);
        Assert.Equal("Resultados: disponíveis", _s.Vm.ResultsText);
        Assert.Equal(3 + 3 + 1, R.States.Count);
        Assert.Equal(["Caso: G — permanente", "Combinação: ELU 01 — 1,25 G + 1,5 Q", "Envoltória das combinações"],
            new[] { R.States[0].Label, R.States[3].Label, R.States[6].Label });
        Assert.True(R.IsActive);
        Assert.NotEmpty(R.Overlay!.Deformed);
        Assert.True(_s.Vm.Registry.Get("results.deformed").IsEnabled);
        Assert.Equal(Reacao.App.Commands.RibbonTab.Results, _s.Vm.Ribbon.SelectedTab!.Tab);
        Assert.StartsWith("7 estados calculados (Reação ", _s.Vm.StatusBar.Analysis, StringComparison.Ordinal);

        var frame = _s.Vm.Views[0].BuildFrame(1000, 700);
        Assert.NotEmpty(frame.DeformedLines);
    }

    [Fact]
    public async Task Diagrams_envelope_reactions_and_extremes()
    {
        await _s.Vm.OpenExampleAsync();
        _s.Vm.RunAnalysisNow();
        _s.Vm.Registry.Run("results.diagrams");
        Assert.Equal(DiagramQuantity.My, R.Quantity!.Value);
        _s.Vm.Registry.Run("results.reactions");
        Assert.True(R.ShowReactions);
        var frame = _s.Vm.Views[0].BuildFrame(1000, 700);
        Assert.NotEmpty(frame.DiagramFills);
        Assert.True(frame.ReactionArrows.Count >= 8); // ao menos a vertical em cada um dos 8 apoios
        Assert.Contains(frame.ResultLabels, l => l.Unit == "kN·m");

        R.SelectedState = R.States[^1]; // envoltória
        Assert.All(R.Overlay!.Diagrams, d => Assert.NotNull(d.Lower));
        Assert.Empty(R.Overlay.Deformed); // envoltória não tem deformada

        _s.Vm.Registry.Run("results.extremes");
        Assert.StartsWith("My: máx ", _s.Vm.Message);
        Assert.NotEmpty(_s.Vm.Interaction.Selection.Members);
    }

    [Fact]
    public async Task Editing_after_the_analysis_marks_results_outdated_and_undo_brings_them_back()
    {
        await _s.Vm.OpenExampleAsync();
        _s.Vm.RunAnalysisNow();
        _s.Vm.Session.History.Execute(ModelEdits.MoveNodes([1], 0.5, 0, 0));
        Assert.Equal(ResultsState.Outdated, _s.Vm.Results);
        Assert.False(R.IsActive);
        Assert.Empty(_s.Vm.Views[0].BuildFrame(1000, 700).DeformedLines);
        Assert.False(_s.Vm.Registry.Get("results.deformed").IsEnabled);

        _s.Vm.Registry.Run("edit.undo");
        Assert.Equal(ResultsState.Available, _s.Vm.Results);
        Assert.True(R.IsActive);
    }

    [Fact]
    public async Task Probe_shows_forces_along_the_member_under_the_cursor()
    {
        await _s.Vm.OpenExampleAsync();
        _s.Vm.RunAnalysisNow();
        _s.Vm.OpenView(ViewKind.Elevation);
        var v = _s.Vm.ActiveView!;
        var f = v.BuildFrame(1000, 700);
        var (a, b, id) = f.MemberAxes.OrderByDescending(m => (m.B - m.A).Length).First();
        v.PointerMoved(a + (b - a) * 0.25, f);
        Assert.StartsWith($"Barra {id}, x = ", _s.Vm.StatusBar.Cursor);
        Assert.Contains("My ", _s.Vm.StatusBar.Cursor);
        Assert.Contains(" · |u| ", _s.Vm.StatusBar.Cursor); // o deslocamento do ponto vem junto com os esforços
        Assert.Null(v.DeformedProbe); // no eixo original vale a sonda de esforços, não a da deformada

        var node = f.Nodes.First(n => n.InRange);
        v.PointerMoved(node.P, f);
        Assert.StartsWith($"Nó {node.Id}: Ux ", _s.Vm.StatusBar.Cursor);

        _s.Vm.Registry.Run("results.probe");
        Assert.False(R.Probe);
    }

    [Fact]
    public async Task Errors_and_checks_go_to_the_messages_pane_and_select_the_elements()
    {
        await _s.Vm.OpenExampleAsync();
        // Todos os apoios móveis (só Z travado): a estrutura desliza no plano → mecanismo.
        var doc = _s.Vm.Session.Document;
        _s.Vm.Session.History.Execute(DrawEdits.SetSupports(doc.Supports.Keys.ToList(), SupportType.RollerZ));
        _s.Vm.RunAnalysisNow();
        Assert.Equal(ResultsState.None, _s.Vm.Results);
        var messages = _s.Vm.Dock.Messages!;
        Assert.NotEmpty(messages.Rows);
        Assert.StartsWith("O cálculo não rodou", _s.Vm.Message);
        var row = messages.Rows.First(r => r.IsError && r.HasEntities);
        messages.ActivateCommand.Execute(row);
        Assert.False(_s.Vm.Interaction.Selection.IsEmpty);
        Assert.Contains("erro", messages.Title);

        _s.Vm.Registry.Run("edit.undo");
        _s.Vm.Registry.Run("analysis.verify");
        Assert.Equal($"Verificação concluída: {ModelScan.Checks.Count} grupo(s) de verificações sem problemas.", _s.Vm.Message);
        Assert.DoesNotContain(_s.Vm.Dock.Messages!.Rows, r => r.IsError || r.IsWarning);
    }
}
