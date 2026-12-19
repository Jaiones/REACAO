using Reacao.App.Commands;
using Xunit;

namespace Reacao.App.Tests;

// 5.4i: atalhos das ferramentas e cor livre de camada.
public sealed class ShortcutsTests : IDisposable
{
    private readonly Shell _s = new();

    public void Dispose() => _s.Dispose();

    [Fact]
    public void Every_tool_has_a_unique_shortcut_shown_in_the_tooltip()
    {
        var gestures = _s.Vm.Registry.All.Where(c => c.Gesture is not null).Select(c => c.Gesture!).ToList();
        Assert.Equal(gestures.Count, gestures.Distinct(StringComparer.OrdinalIgnoreCase).Count());
        foreach (var (id, gesture) in BuiltInCommands.ToolShortcuts)
            Assert.Equal(gesture, _s.Vm.Registry.Get(id).Gesture);
        Assert.DoesNotContain("P", gestures); // fica para a perspectiva da vista 3D
        var tip = _s.Vm.Ribbon.Tabs.SelectMany(t => t.Groups).SelectMany(g => g.Items).First(b => b.Id == "model.member").Tooltip;
        Assert.Contains("(B)", tip);
    }

    [Fact]
    public void Layer_takes_any_hex_color_and_ignores_partial_text()
    {
        _s.Vm.OpenLayers();
        var layers = _s.Vm.Layers!;
        layers.AddCommand.Execute(null);
        var row = layers.Rows[^1];
        row.Color = "#1E9"; // ainda digitando
        Assert.NotEqual("#1E9", _s.Vm.Session.Document.Layers[^1].Color);
        layers.Rows[^1].Color = "#1e90ff";
        Assert.Equal("#1E90FF", _s.Vm.Session.Document.Layers[^1].Color);
    }
}
