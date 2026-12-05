using Reacao.App.ViewModels;
using Reacao.Core.Model;
using Reacao.Editor.Editing;
using Reacao.Editor.Results;
using Reacao.Editor.Scene;
using Xunit;

namespace Reacao.App.Tests;

/// <summary>Contraventamento (lote C da segunda avaliação de 05/12, ADR 0037).</summary>
public sealed class BracingWorkflowTests : IDisposable
{
    private readonly Shell _s = new();

    public void Dispose() => _s.Dispose();

    [Fact]
    public async Task With_tension_only_ties_each_combination_is_one_case_and_lone_cases_are_notes()
    {
        // As diagonais do exemplo viram tirantes. Com vento a 90° (longitudinal), em cada X uma diagonal trabalha
        // tracionada e a outra fica frouxa. Sob só gravidade, hoje o motor acusa mecanismo na direção sem carga
        // (issue #102); a tela mostra o caso isolado como observação e calcula as combinações com vento.
        await _s.Vm.OpenExampleAsync();
        var ties = _s.Vm.Session.Document.Members.Values.Where(m => m.Behavior == MemberBehavior.Truss).Select(m => m.Id).ToList();
        Assert.Equal(8, ties.Count);
        _s.Vm.Session.History.Execute(MemberKinds.Set(ties, MemberKind.Bracing));

        // Os X do exemplo estão em quadros fechados (pilares, viga de beiral e apoios) e completos.
        _s.Vm.Registry.Run("analysis.verify");
        Assert.DoesNotContain(_s.Vm.Dock.Messages!.Rows, r => r.IsWarning);
        _s.Vm.Session.History.Execute(ModelEdits.DeleteMembers([ties[0]]));
        _s.Vm.Registry.Run("analysis.verify");
        Assert.Contains(_s.Vm.Dock.Messages!.Rows, r => r.IsWarning && r.Text.StartsWith("1 tirante(s) sem a outra diagonal do X", StringComparison.Ordinal));
        _s.Vm.Registry.Run("edit.undo");

        _s.Vm.RunAnalysisNow();
        var r = _s.Vm.LastResults;
        Assert.DoesNotContain(r.Messages, m => m.Code == "COMBINACAO_APROXIMADA");
        Assert.Contains(r.Messages, m => m.Code == "CASO_ISOLADO_SEM_SOLUCAO" && m.Severity == MessageSeverity.Note);

        var state = r.States.Single(s => s.Name.StartsWith("ELU 03", StringComparison.Ordinal));
        var d = _s.Vm.Session.Document;
        var n = ties.Select(id => ResultSampler.ForcesAt(state, id, d.Members[id].Length / 2)!.Value.Max.N).ToList();
        Assert.All(n, v => Assert.True(v >= -1e-6, $"diagonal comprimida: {v}"));
        Assert.Equal(4, n.Count(v => v > 0.1));
    }

    [Fact]
    public async Task Bracing_tool_closes_an_x_in_a_frame_and_the_model_still_runs()
    {
        await _s.Vm.OpenExampleAsync();
        var before = _s.Vm.Session.Document.Members.Count;
        _s.Vm.Registry.Run("model.bracing");
        Assert.Equal(ToolMode.Bracing, _s.Vm.Interaction.Tool);
        Assert.True(_s.Vm.Dock.Properties.IsBracingTool);
        var plane = WorkPlane.Horizontal(0);

        // Vão do meio da parede x = 0 (y de 6 a 12).
        _s.Vm.Tools.Point(new Vec3(0, 6, 0), plane);
        _s.Vm.Tools.Point(new Vec3(0, 12, 6), plane);
        Assert.StartsWith("Contraventamento criado: 2 barra(s)", _s.Vm.Tools.Message, StringComparison.Ordinal);
        Assert.Equal(before + 2, _s.Vm.Session.Document.Members.Count);

        // Segundo clique fora de nó.
        _s.Vm.Tools.Point(new Vec3(0, 6, 0), plane);
        _s.Vm.Tools.Point(new Vec3(3, 9, 2), plane);
        Assert.Equal("Os dois cliques precisam cair em nós (cantos do quadro).", _s.Vm.Tools.Message);

        // Com vento longitudinal a combinação calcula (só gravidade ainda esbarra no #102).
        _s.Vm.RunAnalysisNow();
        Assert.Contains(_s.Vm.LastResults.States, st => st.Name.StartsWith("ELU 03", StringComparison.Ordinal));
        _s.Vm.Registry.Run("edit.undo");
        Assert.Equal(before, _s.Vm.Session.Document.Members.Count);
    }
}
