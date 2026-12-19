using Reacao.Editor.Document;
using Reacao.Editor.Editing;
using Reacao.Editor.Scene;
using Xunit;

namespace Reacao.Editor.Tests;

// 5.4a parte 3: cascas selecionáveis. Geometria na tela e edição do documento, sem cálculo de engenharia.
public class ShellSelectionTests
{
    private static Vec2[] Square(double x0, double y0, double x1, double y1) => [new(x0, y0), new(x1, y0), new(x1, y1), new(x0, y1)];

    [Fact]
    public void Click_inside_the_shell_face_picks_it_and_window_takes_whole_shells()
    {
        var f = new Frame
        {
            Width = 400,
            Height = 300,
            Options = new DisplayOptions(),
            Body = [new FacePrim(Square(100, 100, 200, 200), 0.5, FaceKind.Shell, 4, 10)],
        };
        Assert.Equal(new PickHit(PickKind.Shell, 4), f.Pick(new Vec2(150, 150)));
        Assert.Equal([4], f.SelectInRect(new Vec2(90, 90), new Vec2(210, 210), crossing: false).Shells);
        Assert.Empty(f.SelectInRect(new Vec2(90, 90), new Vec2(150, 210), crossing: false).Shells);
        Assert.Equal([4], f.SelectInRect(new Vec2(90, 90), new Vec2(150, 210), crossing: true).Shells);
        Assert.Empty(f.SelectInRect(new Vec2(90, 90), new Vec2(210, 210), false, ElementKinds.Nodes).Shells);
    }

    [Fact]
    public void Deleting_selected_shells_keeps_their_nodes_and_drops_their_loads()
    {
        var d = ModelBridge.FromModel(SampleModels.Everything());
        Assert.True(d.Shells.ContainsKey(1));
        var all = SelectionSet.All(d);
        Assert.Equal(d.Shells.Keys.ToList(), all.Shells.ToList());

        var next = ModelEdits.DeleteSelection(SelectionSet.Of(shells: [1])).Apply(d);
        Assert.False(next.Shells.ContainsKey(1));
        Assert.True(next.Shells.ContainsKey(2));
        Assert.Equal(d.Nodes.Count, next.Nodes.Count);
        Assert.DoesNotContain(next.LoadCases.SelectMany(c => c.Loads), l => l is Core.Model.ShellPointLoad or Core.Model.ShellEdgeLoad);
        Assert.Contains(next.LoadCases.SelectMany(c => c.Loads), l => l is Core.Model.ShellPressure);
        Assert.True(SelectionSet.Of(shells: [1, 2]).Prune(next).Shells.SequenceEqual([2]));
    }
}

// 5.4a parte 4: cargas selecionáveis pela seta, comparadas por referência.
public class LoadSelectionTests
{
    [Fact]
    public void Click_on_an_arrow_picks_its_load_and_window_needs_every_arrow_inside()
    {
        object uniform = new object(), nodal = new object();
        var f = new Frame
        {
            Width = 400,
            Height = 300,
            Options = new DisplayOptions(),
            Arrows =
            [
                new ArrowPrim(new Vec2(0, 20), new Vec2(0, 50), 1, false, uniform),
                new ArrowPrim(new Vec2(100, 20), new Vec2(100, 50), 1, false, uniform),
                new ArrowPrim(new Vec2(300, 20), new Vec2(300, 50), 5, true, nodal),
                new ArrowPrim(new Vec2(200, 20), new Vec2(200, 50), 2, false), // do pano: não se seleciona
            ],
        };
        var hit = f.Pick(new Vec2(101, 30));
        Assert.Equal(PickKind.Load, hit!.Value.Kind);
        Assert.Same(uniform, hit.Value.Load);
        Assert.Null(f.Pick(new Vec2(201, 30)));

        var half = f.SelectInRect(new Vec2(-10, 10), new Vec2(50, 60), crossing: false);
        Assert.Empty(half.Loads);
        Assert.Same(uniform, Assert.Single(f.SelectInRect(new Vec2(-10, 10), new Vec2(50, 60), crossing: true).Loads));
        Assert.Equal(2, f.SelectInRect(new Vec2(-10, 10), new Vec2(350, 60), crossing: false).Loads.Count);
        Assert.Empty(f.SelectInRect(new Vec2(-10, 10), new Vec2(350, 60), false, ElementKinds.Nodes).Loads);
    }

    [Fact]
    public void Deleting_a_selected_load_removes_only_that_one_even_with_an_equal_twin()
    {
        var d = ModelBridge.FromModel(SampleModels.Everything());
        var g = d.LoadCases[0];
        var twin = g.Loads.OfType<Core.Model.NodalLoad>().First();
        var copy = twin with { };
        d = d with { LoadCases = d.LoadCases.SetItem(0, g with { Loads = g.Loads.Add(copy) }) };
        var before = d.LoadCases[0].Loads.Count;

        var selection = SelectionSet.Empty with { Loads = SelectionSet.LoadSet([copy]) };
        var next = ModelEdits.DeleteSelection(selection).Apply(d);
        Assert.Equal(before - 1, next.LoadCases[0].Loads.Count);
        Assert.Contains(next.LoadCases[0].Loads, l => ReferenceEquals(l, twin));
        Assert.Empty(selection.Prune(next).Loads);
        Assert.Single(selection.Prune(d).Loads);
    }
}
