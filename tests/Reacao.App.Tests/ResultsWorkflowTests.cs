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
        // Primeiro o tipo, depois o caso ou a combinação daquele tipo (avaliação de 05/12, item 1).
        Assert.Equal(["Casos isolados", "ELU", "ELS", "Envoltória"], R.Groups.Select(g => g.Label));
        Assert.Equal(4, R.States.Count);
        Assert.Equal("G — permanente", R.States[0].Label);
        R.SelectedGroup = R.Groups[1];
        Assert.Equal("ELU 01 — 1,25 G + 1,5 Q", R.States[0].Label);
        Assert.Equal(4, R.SelectedState!.Value);
        Assert.All(R.States, st => Assert.StartsWith("ELU", st.Label));
        R.SelectedGroup = R.Groups[2];
        Assert.All(R.States, st => Assert.StartsWith("ELS", st.Label));
        R.SelectedGroup = R.Groups[3];
        Assert.Equal("Envoltória das combinações", Assert.Single(R.States).Label);
        R.SelectedGroup = R.Groups[0];
        Assert.True(R.IsActive);
        Assert.NotEmpty(R.Overlay!.Deformed);
        Assert.True(_s.Vm.Registry.Get("results.deformed").IsEnabled);
        Assert.Equal(Reacao.App.Commands.RibbonTab.Results, _s.Vm.Ribbon.SelectedTab!.Tab);
        Assert.StartsWith("9 estados calculados (Reação ", _s.Vm.StatusBar.Analysis, StringComparison.Ordinal);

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

        R.SelectState(R.Set.States.Count - 1); // envoltória
        Assert.Equal(ResultGroup.Envelope, R.SelectedGroup!.Value);
        Assert.All(R.Overlay!.Diagrams, d => Assert.NotNull(d.Lower));
        Assert.Empty(R.Overlay.Deformed); // envoltória não tem deformada

        _s.Vm.Registry.Run("results.extremes");
        Assert.StartsWith("My: máx ", _s.Vm.Message);
        Assert.NotEmpty(_s.Vm.Interaction.Selection.Members);
    }

    [Fact]
    public async Task Escape_leaves_deformed_diagrams_and_reactions_back_to_the_plain_model()
    {
        await _s.Vm.OpenExampleAsync();
        _s.Vm.RunAnalysisNow();
        _s.Vm.Registry.Run("results.diagrams");
        _s.Vm.Registry.Run("results.reactions");
        _s.Vm.Interaction.Selection = SelectionSet.Of(members: [1]);

        _s.Vm.Escape();
        Assert.True(_s.Vm.Interaction.Selection.IsEmpty);
        Assert.False(R.ShowDeformed);
        Assert.False(R.ShowReactions);
        Assert.Equal(DiagramQuantity.None, R.Quantity!.Value);
        var frame = _s.Vm.Views[0].BuildFrame(1000, 700);
        Assert.Empty(frame.DeformedLines);
        Assert.Empty(frame.DiagramFills);
        Assert.Empty(frame.ReactionArrows);

        _s.Vm.Registry.Run("results.deformed");
        Assert.True(R.ShowDeformed);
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
        // Marcado em vermelho (erro) por cima do desenho, com os mesmos nós e barras; some quando a seleção muda.
        var flagged = Assert.IsType<FlaggedElements>(_s.Vm.Interaction.Flagged);
        Assert.True(flagged.IsError);
        Assert.Equal(_s.Vm.Interaction.Selection.Nodes.Count, flagged.Points.Count);
        Assert.Equal(_s.Vm.Interaction.Selection.Members.Count, flagged.Segments.Count);
        _s.Vm.Interaction.Selection = SelectionSet.Empty;
        Assert.Null(_s.Vm.Interaction.Flagged);
        messages.ActivateCommand.Execute(row);
        Assert.Contains("erro", messages.Title);

        _s.Vm.Registry.Run("edit.undo");
        _s.Vm.Registry.Run("analysis.verify");
        // Pode sobrar só o aviso da sobrecarga do exemplo sem classe de ψ (CLASSE_PADRAO), que não é erro de verificação.
        Assert.StartsWith($"Verificação concluída: {ModelScan.Checks.Count - 1} grupo(s) ", _s.Vm.Message);
        Assert.DoesNotContain(_s.Vm.Dock.Messages!.Rows, r => r.IsError || r.IsWarning && !r.Text.StartsWith("Caso(s) sem classe própria", StringComparison.Ordinal));
    }
}
