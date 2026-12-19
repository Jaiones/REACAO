using Reacao.Core.Meshing;
using Reacao.Core.Model;
using Reacao.Editor.Document;
using Reacao.Editor.Editing;
using Reacao.Editor.Scene;
using Xunit;

namespace Reacao.Editor.Tests;

// Sólidos na tela: faces externas desenhadas, clique e janela selecionam o sólido, Delete tira o sólido e as cargas
// das faces dele. Geometria e edição do documento, sem cálculo de engenharia.
public sealed class SolidSelectionTests
{
    private static ModelDocument Column()
    {
        var m = new StructuralModel();
        SolidMesher.Box(m, new Vector3(0, 0, 0), new Vector3(0.5, 0.5, 4), 1, 1, 4, new Material("iso", 30e6, 0, 15e6));
        var lc = new LoadCase("p");
        lc.Add(new SolidFaceLoad(m.Solids.Last(), 1, new Vector3(0, 0, -800)));
        m.AddLoadCase(lc);
        return ModelBridge.FromModel(m);
    }

    private static Vec2[] Square(double x0, double y0, double x1, double y1) => [new(x0, y0), new(x1, y0), new(x1, y1), new(x0, y1)];

    [Fact]
    public void Scene_draws_only_the_external_faces()
    {
        var scene = SceneModel.Build(Column());
        // 4 hexaedros × 6 faces − 3 faces internas × 2 lados = 18.
        Assert.Equal(18, scene.SolidFaces.Count);
        Assert.All(scene.SolidFaces, f => Assert.Equal(4, f.Corners.Count));
    }

    [Fact]
    public void Click_picks_the_solid_and_window_needs_all_its_faces_inside()
    {
        var f = new Frame
        {
            Width = 400,
            Height = 300,
            Options = new DisplayOptions(),
            Body = [new FacePrim(Square(100, 100, 200, 200), 0.5, FaceKind.Solid, 3, 10), new FacePrim(Square(200, 100, 260, 200), 0.5, FaceKind.Solid, 3, 9)],
        };
        Assert.Equal(new PickHit(PickKind.Solid, 3), f.Pick(new Vec2(150, 150)));
        Assert.Equal([3], f.SelectInRect(new Vec2(90, 90), new Vec2(270, 210), crossing: false).Solids);
        Assert.Empty(f.SelectInRect(new Vec2(90, 90), new Vec2(210, 210), crossing: false).Solids);
        Assert.Equal([3], f.SelectInRect(new Vec2(90, 90), new Vec2(210, 210), crossing: true).Solids);
        Assert.Empty(f.SelectInRect(new Vec2(90, 90), new Vec2(270, 210), false, ElementKinds.Nodes).Solids);
    }

    [Fact]
    public void Deleting_selected_solids_keeps_their_nodes_and_drops_their_face_loads()
    {
        var d = Column();
        Assert.Equal(d.Solids.Keys.ToList(), SelectionSet.All(d).Solids.ToList());
        var top = d.Solids.Keys.Max();

        var next = ModelEdits.DeleteSelection(SelectionSet.Of(solids: [top])).Apply(d);
        Assert.Equal(d.Solids.Count - 1, next.Solids.Count);
        Assert.Equal(d.Nodes.Count, next.Nodes.Count);
        Assert.Empty(next.LoadCases.Single().Loads);
        Assert.True(SelectionSet.Of(solids: [1, top]).Prune(next).Solids.SequenceEqual([1]));
    }
}
