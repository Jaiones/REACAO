using Avalonia.Headless.XUnit;
using Xunit;

namespace Reacao.App.Tests;

// Edificações vizinhas (formato 41) na tela de vento: acrescentar, listar, tirar e desfazer.
public sealed class WindNeighborTests : IDisposable
{
    private readonly Shell _s = new();

    public void Dispose() => _s.Dispose();

    [AvaloniaFact]
    public void Neighbor_is_added_listed_and_removed()
    {
        _s.Vm.Session.OpenJson(WindAssistantTests.Shed());
        Assert.True(_s.Vm.Registry.Run("loads.wind"));
        var w = _s.Vm.Wind!;
        var z = _s.Vm.Session.Document.Nodes.Values.Select(n => n.Z).DefaultIfEmpty(0).Min(); // terreno do modelo

        w.NeighborX = "30"; w.NeighborY = "-5"; w.NeighborWidth = "12"; w.NeighborDepth = "8"; w.NeighborHeight = "abc";
        w.AddNeighborCommand.Execute(null);
        Assert.NotEmpty(w.NeighborError);
        Assert.Empty(_s.Vm.Session.Document.NeighborBuildings);

        w.NeighborHeight = "15";
        w.AddNeighborCommand.Execute(null);
        Assert.Empty(w.NeighborError);
        var b = Assert.Single(_s.Vm.Session.Document.NeighborBuildings);
        Assert.Equal(15, b.Height);
        Assert.Equal(new Reacao.Core.Model.Vector3(42, 3, z), b.Footprint[2]);
        Assert.Empty(b.Validate());
        Assert.Contains("12", Assert.Single(w.Neighbors).Text);

        w.RemoveNeighborCommand.Execute(0);
        Assert.Empty(_s.Vm.Session.Document.NeighborBuildings);
        Assert.Empty(w.Neighbors);
        _s.Vm.Registry.Run("edit.undo");
        Assert.Single(_s.Vm.Session.Document.NeighborBuildings);
        Assert.Single(w.Neighbors);
    }
}
