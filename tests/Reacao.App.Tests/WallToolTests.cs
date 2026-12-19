using Reacao.App.ViewModels;
using Reacao.Core.Model;
using Reacao.Editor.Scene;
using Xunit;

namespace Reacao.App.Tests;

/// <summary>Ferramenta Parede (7.1d): dois cliques por parede, encadeadas, com espessura e altura da ferramenta.</summary>
public sealed class WallToolTests : IDisposable
{
    private readonly Shell _s = new();

    public void Dispose() => _s.Dispose();

    [Fact]
    public async Task Walls_chain_from_the_end_of_the_previous_one_until_escape()
    {
        await _s.Vm.OpenExampleAsync();
        Assert.True(_s.Vm.Registry.Run("model.wall"));
        Assert.Equal(ToolMode.Wall, _s.Vm.Interaction.Tool);
        Assert.Equal(_s.L["tool.wall.prompt0"], _s.Vm.Interaction.Prompt);
        var t = _s.Vm.Tools;
        t.Options.WallThickness = 0.2;
        t.Options.WallHeight = 2.5;
        var plane = WorkPlane.Horizontal(0);

        Assert.True(t.Point(new Vec3(0, 0, 0), plane));
        Assert.Equal(_s.L["tool.wall.prompt1"], _s.Vm.Interaction.Prompt);
        Assert.False(t.Point(new Vec3(0, 0, 0), plane)); // base sem comprimento
        Assert.Equal(_s.L["wall.error.length"], t.Message);
        Assert.True(t.Point(new Vec3(5, 0, 0), plane));
        Assert.True(t.Point(new Vec3(5, 4, 0), plane)); // segue do fim da anterior

        var walls = _s.Vm.Session.Document.Plates.Values.Where(p => p.Kind == PlateKind.Wall).ToList();
        Assert.Equal(2, walls.Count);
        Assert.All(walls, w => Assert.Equal((0.2, 2.5), (w.Thickness, w.Outline.Max(p => p.Z))));
        Assert.Equal(new Vector3(5, 0, 0), walls[1].Outline[0]);

        t.Escape(); // encerra a corrente
        Assert.Equal(_s.L["tool.wall.prompt0"], _s.Vm.Interaction.Prompt);
        _s.Vm.Session.History.Undo();
        Assert.Single(_s.Vm.Session.Document.Plates.Values, p => p.Kind == PlateKind.Wall);
    }
}
