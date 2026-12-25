using System.Globalization;
using Reacao.Editor.Editing;
using Reacao.Editor.Scene;
using Xunit;

namespace Reacao.App.Tests;

// Vista de cargas: passar o mouse numa barra mostra quanto ela recebe dos panos no caso ativo. A soma das barras é a carga
// do pano: 1 kN/m² num triângulo de 20 × 6 m = 60 kN.
public sealed class PanelShareHoverTests : IDisposable
{
    private readonly Shell _s = new();

    public void Dispose() => _s.Dispose();

    [Fact]
    public async Task Hovering_a_member_shows_its_share_of_the_panel_load()
    {
        await _s.Vm.OpenExampleAsync();
        var d = _s.Vm.Session.Document;
        var eave = d.Nodes.Values.Where(n => n.X == 0 && n.Y == 0).Max(n => n.Z);
        _s.Vm.Registry.Run("loads.panel");
        _s.Vm.Tools.Options.PanelLoad = -1;
        var plane = WorkPlane.Horizontal(eave);
        foreach (var c in new Vec3[] { new(0, 0, eave), new(20, 0, eave), new(20, 6, eave) })
            _s.Vm.Tools.Point(c, plane);
        _s.Vm.Interaction.Confirm!.Invoke();
        var area = PanelEdits.Area(Assert.Single(_s.Vm.Session.Document.LoadPanels.Values));
        Assert.Equal(60, area, 6);

        var v = _s.Vm.ActiveView!;
        _s.Vm.Display.ShowLoads = true;
        v.BuildFrame(1000, 700);
        double total = 0;
        var loaded = 0;
        foreach (var id in _s.Vm.Session.Document.Members.Keys)
        {
            v.Hover = new PickHit(PickKind.Member, id);
            var text = v.HoverText;
            Assert.StartsWith($"Barra {id} · ", text, StringComparison.Ordinal);
            var at = text.IndexOf("dos panos: ", StringComparison.Ordinal);
            if (at < 0)
                continue;
            loaded++;
            total += double.Parse(text[(at + 11)..^3], CultureInfo.GetCultureInfo("pt-BR"));
        }

        Assert.True(loaded >= 2, $"{loaded} {total}");
        Assert.Equal(area, total, 0.01 * area); // perfil de 25 pontos no meio dos trechos
    }
}
