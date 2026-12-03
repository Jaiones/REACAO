using Reacao.App.ViewModels;
using Reacao.Editor.Editing;
using Xunit;

namespace Reacao.App.Tests;

// Item 21 da avaliação: apoios por botões com desenho e o apoio personalizado (livre, fixo ou elástico).
public sealed class SupportsVisualTests : IDisposable
{
    private readonly Shell _s = new();

    public void Dispose() => _s.Dispose();

    private ToolOptions O => _s.Vm.Tools.Options;

    [Fact]
    public async Task Preset_buttons_and_custom_degrees_of_freedom()
    {
        await _s.Vm.OpenExampleAsync();
        _s.Vm.StartTool(ToolMode.Support);
        Assert.Equal(Enum.GetValues<SupportType>().Length + 1, O.SupportTiles.Count);
        var node = _s.Vm.Session.Document.Supports.Keys.First();

        O.PickSupportTileCommand.Execute(O.SupportTiles.Single(t => Equals(t.Value, SupportType.RollerX)));
        Assert.True(O.SupportTiles.Single(t => Equals(t.Value, SupportType.RollerX)).IsSelected);
        _s.Vm.Tools.Pick(SelectionSet.Of(nodes: [node]));
        Assert.Equal(SupportType.RollerX, Classification.SupportKind(_s.Vm.Session.Document.Supports[node]));

        // Personalizado: parte do último pronto (Dx livre) e deixa Dz elástico.
        O.PickSupportTileCommand.Execute(O.SupportTiles.Last());
        Assert.True(O.CustomSupport);
        Assert.True(O.Dofs[0].IsFree);
        O.Dofs[2].IsElastic = true;
        O.Dofs[2].Stiffness = 25000;
        _s.Vm.Tools.Pick(SelectionSet.Of(nodes: [node]));
        var s = _s.Vm.Session.Document.Supports[node];
        Assert.False(s.Fixes[2]);
        Assert.Equal(25000, s.Springs[2]);
        Assert.True(s.Fixes[1]);
        Assert.Null(Classification.SupportKind(s)); // mola: "outros" no painel
    }
}
