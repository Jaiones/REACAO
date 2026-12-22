using Reacao.App.ViewModels.Panes;
using Reacao.Core.IO;
using Reacao.Core.Model;
using Reacao.Editor.Editing;
using Xunit;

namespace Reacao.App.Tests;

// Ligações pintadas no 3D pelo aproveitamento (pendência da Interface B): mesmo pórtico do ConnectionResultsTests; o nó da
// ligação ganha a cor da faixa da verificação das barras, e fechar a lista tira a cor.
public sealed class ConnectionColorsTests : IDisposable
{
    private readonly Shell _s = new();

    public void Dispose() => _s.Dispose();

    [Fact]
    public async Task Connection_node_takes_the_check_color_until_the_list_closes()
    {
        var model = ModelFile.FromJson(ConnectionsModuleTests.Frame());
        model.AddSupport(new Support(model.GetNode(3), [true, true, true, true, true, true]));
        model.AddSupport(new Support(model.GetNode(2), [true, true, true, true, false, false]));
        var q = new LoadCase("Q");
        q.Add(new MemberUniformLoad(model.GetMember(2), LoadDirection.GlobalZ, -20));
        model.AddLoadCase(q);
        model.AddCombination("ELU", (q, 1.4));
        _s.Vm.Session.OpenJson(ModelFile.ToJson(model));
        _s.Vm.Interaction.Selection = SelectionSet.Empty with { Members = [2, 1] };
        Assert.True(_s.Vm.Registry.Run("model.connections"));
        _s.Vm.Connections!.CreateCommand.Execute(null);
        _s.Vm.RunAnalysisNow();

        Assert.True(_s.Vm.Registry.Run("design.connections"));
        await _s.Vm.LastOperation;
        var row = Assert.Single(_s.Vm.ConnectionChecks!.Rows);
        var colors = _s.Vm.Display.NodeColorOverride;
        Assert.NotNull(colors);
        var mark = Assert.Single(colors);
        Assert.Equal(1, mark.Key);
        Assert.Equal(MemberChecksViewModel.BandOf(row.Utilization!.Value), mark.Value);

        _s.Vm.Dock.CloseDockable(_s.Vm.ConnectionChecks!);
        Assert.Null(_s.Vm.Display.NodeColorOverride);
    }
}
