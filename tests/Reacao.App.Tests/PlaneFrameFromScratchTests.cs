using Reacao.App.ViewModels;
using Reacao.App.ViewModels.Panes;
using Reacao.Core.Model;
using Reacao.Editor.Editing;
using Xunit;

namespace Reacao.App.Tests;

// Teste de usuário novo (22/12): o pórtico desenhado do zero no plano XZ, num projeto espacial, não calculava ("nó 4 sem
// rigidez em Rx") e nada dizia como resolver. Verificar e Calcular agora explicam, e a Configuração > Análise troca o modelo.
public sealed class PlaneFrameFromScratchTests : IDisposable
{
    private readonly Shell _s = new();

    public void Dispose() => _s.Dispose();

    private void Type(string text)
    {
        _s.Vm.CoordinateText = text;
        _s.Vm.SubmitCoordinates();
    }

    [Fact]
    public async Task Portal_drawn_in_xz_warns_and_runs_once_the_model_is_plane()
    {
        var vm = _s.Vm;
        vm.Registry.Run("file.new");
        vm.Registry.Run("model.member");
        Type("0; 0; 0");
        Type("0; 0; 4");
        Type("6; 0; 4");
        Type("6; 0; 0");
        vm.Escape();
        vm.Escape();
        vm.Interaction.Selection = SelectionSet.Of(nodes: vm.Session.Document.Nodes.Values.Where(n => n.Z == 0).Select(n => n.Id));
        vm.Registry.Run("model.support");
        vm.Escape();
        Assert.Equal(2, vm.Session.Document.Supports.Count);

        vm.Registry.Run("analysis.verify");
        Assert.Contains(vm.Dock.Messages!.Rows, r => r.IsWarning && r.Text == _s.L["scan.planarIn3d"]);
        await vm.RunAnalysisAsync();
        Assert.False(vm.HasResults);
        Assert.EndsWith(_s.L["scan.planarIn3d"], vm.Message, StringComparison.Ordinal);

        // Configuração > Análise > Modelo: pórtico plano XZ, e o mesmo desenho calcula.
        vm.Registry.Run("criteria.analysis");
        var space = (ChoiceField)vm.Criteria!.AnalysisFields.First(f => f.Label == _s.L["analysis.space"]);
        space.Selected = space.Items.Single(c => (ModelSpace)c.Value == ModelSpace.PlaneXZ);
        Assert.Equal(ModelSpace.PlaneXZ, vm.Session.Document.Space);
        vm.Registry.Run("analysis.verify");
        Assert.DoesNotContain(vm.Dock.Messages!.Rows, r => r.Text == _s.L["scan.planarIn3d"]);
        await vm.RunAnalysisAsync();
        Assert.True(vm.HasResults);

        // Nó fora de Y = 0: o plano é recusado com o motivo, sem fechar nada.
        vm.Registry.Run("edit.undo");
        Assert.Equal(ModelSpace.Space, vm.Session.Document.Space);
        vm.Session.History.Execute(Reacao.Editor.Editing.ModelEdits.AddNode(0, 3, 0));
        space = (ChoiceField)vm.Criteria!.AnalysisFields.First(f => f.Label == _s.L["analysis.space"]);
        space.Selected = space.Items.Single(c => (ModelSpace)c.Value == ModelSpace.PlaneXZ);
        Assert.Equal(ModelSpace.Space, vm.Session.Document.Space);
        Assert.Contains("Y = 0", vm.Message);
    }
}
