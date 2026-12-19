using Reacao.Core.Model;
using Reacao.Editor.Document;
using Reacao.Editor.Editing;
using Reacao.Editor.Scene;
using Xunit;

namespace Reacao.Editor.Tests;

// 5.4b: mover e copiar lajes, panos e cascas com as cargas. Só geometria (translação e espelho), sem cálculo novo.
public class MoveCopySurfacesTests
{
    private static ModelDocument Make()
    {
        var m = new StructuralModel();
        var n = new[] { m.AddNode(1, 0, 0, 0), m.AddNode(2, 2, 0, 0), m.AddNode(3, 2, 2, 0), m.AddNode(4, 0, 2, 0) };
        var shell = m.AddShell(new ShellElement(1, n[0], n[1], n[2], n[3], 0.1, SampleModels.Concrete));
        Vector3[] square = [new(0, 0, 3), new(4, 0, 3), new(4, 4, 3), new(0, 4, 3)];
        m.SetPlate(new Plate(1, square, 0.12, SampleModels.Concrete, 0.5));
        m.SetLoadPanel(new LoadPanel(1, square));
        var g = new LoadCase("G");
        g.Add(new ShellPressure(shell, -2) { NodeValues = [1, 2, 3, 4] });
        g.Add(new ShellPointLoad(shell, new Vector3(1, 1, 0), new Vector3(0, 0, -5)));
        g.Add(new ShellEdgeLoad(shell, 0, new Vector3(0, 0, -1)) { ForceAtEnd = new Vector3(0, 0, -2) });
        g.Add(new PlatePressure(1, -3));
        g.Add(new PanelLoad(1, -4));
        m.AddLoadCase(g);
        return ModelBridge.FromModel(m);
    }

    private static SelectionSet All => SelectionSet.Of(plates: [1], panels: [1], shells: [1]);

    [Fact]
    public void Move_takes_slabs_panels_and_shells_with_the_shell_point_load()
    {
        var d = DrawEdits.Move(All, new Vec3(10, 0, 0)).Apply(Make());
        Assert.Equal(10, d.Plates[1].Outline[0].X);
        Assert.Equal(14, d.LoadPanels[1].Outline[1].X);
        Assert.Equal(12, d.Nodes[2].X);
        Assert.Equal(11, d.LoadCases[0].Loads.OfType<ShellPointLoad>().Single().Point.X);
        Assert.Equal(5, d.LoadCases[0].Loads.Count);
    }

    [Fact]
    public void Copy_takes_slabs_panels_and_shells_with_all_their_loads()
    {
        var d = DrawEdits.Copy(All, new Vec3(0, 10, 0)).Apply(Make());
        Assert.Equal(2, d.Plates.Count);
        Assert.Equal(10, d.Plates[2].Outline[0].Y);
        Assert.Equal(2, d.LoadPanels.Count);
        Assert.Equal(2, d.Shells.Count);
        Assert.Equal(8, d.Nodes.Count);
        var loads = d.LoadCases[0].Loads;
        Assert.Equal(10, loads.Count);
        Assert.Contains(loads, l => l is PlatePressure { Plate: 2, Value: -3 });
        Assert.Contains(loads, l => l is PanelLoad { Panel: 2, Value: -4 });
        Assert.Equal(11, loads.OfType<ShellPointLoad>().Single(l => l.Shell.Id == 2).Point.Y);
        Assert.Contains(loads, l => l is ShellEdgeLoad { Edge: 0 } e && e.Shell.Id == 2);
    }

    [Fact]
    public void Mirror_keeps_the_shell_normal_and_swaps_the_edge_ends()
    {
        // Espelho no plano x = 5: a casca copiada tem os nós em ordem inversa (normal ainda +Z).
        var d = DrawEdits.Mirror(SelectionSet.Of(shells: [1], plates: [1]), new Vec3(5, 0, 0), Vec3.UnitX).Apply(Make());
        var copy = d.Shells[2];
        Assert.Equal([10.0, 10.0, 8.0, 8.0], copy.Nodes.Select(n => d.Nodes[n.Id].X).ToArray());
        Assert.Equal([0.0, 2.0, 2.0, 0.0], copy.Nodes.Select(n => d.Nodes[n.Id].Y).ToArray());
        var a = copy.Nodes.Select(n => d.Nodes[n.Id]).ToArray();
        var normalZ = (a[1].X - a[0].X) * (a[2].Y - a[0].Y) - (a[1].Y - a[0].Y) * (a[2].X - a[0].X);
        Assert.True(normalZ > 0);

        var loads = d.LoadCases[0].Loads;
        Assert.Equal([1.0, 4.0, 3.0, 2.0], loads.OfType<ShellPressure>().Single(l => l.Shell.Id == 2).NodeValues);
        // Lado 0 (nó 1 → nó 2) da original é o lado 3 da cópia, percorrido de 2' para 1': começo e fim trocam.
        var edge = loads.OfType<ShellEdgeLoad>().Single(l => l.Shell.Id == 2);
        Assert.Equal(3, edge.Edge);
        Assert.Equal(-2, edge.Force.Z);
        Assert.Equal(-1, edge.ForceAtEnd!.Value.Z);

        var plate = d.Plates[2].Outline;
        Assert.True((plate[1].X - plate[0].X) * (plate[2].Y - plate[0].Y) - (plate[1].Y - plate[0].Y) * (plate[2].X - plate[0].X) > 0);
    }
}
