using Reacao.Core.Model;
using Reacao.Editor.Document;
using Reacao.Editor.Scene;
using Xunit;

namespace Reacao.Editor.Tests;

/// <summary>
/// Vista 3D (pedido do João, 19/12): a viga longa não some atrás da malha da laje ou da parede. As faces laterais vão
/// em trechos, cada um ordenado pela própria profundidade, com aresta só no contorno; barra de concreto tem cor própria.
/// </summary>
public sealed class MemberFaceSegmentsTests
{
    private static (SceneModel Scene, Camera Camera) Beam(Material material)
    {
        var m = new StructuralModel();
        m.AddNode(1, 0, 0, 3);
        m.AddNode(2, 8, 0, 3);
        m.AddMember(new Member(1, m.GetNode(1), m.GetNode(2), new Section("V 20x50", 0.1, 2.08e-3, 3.3e-4, 1e-3), material));
        var scene = SceneModel.Build(ModelBridge.FromModel(m));
        var cam = new Camera();
        cam.SetOrientation(ViewOrientation.Isometric);
        cam.Fit(scene.Bounds, 800, 600);
        return (scene, cam);
    }

    [Fact]
    public void Long_side_faces_are_split_with_edges_only_outside()
    {
        var (scene, cam) = Beam(SampleModels.Concrete with { Kind = MaterialKind.CastInPlaceConcrete });
        var faces = FrameBuilder.Build(scene, cam, 800, 600).Body.OfType<FacePrim>().Where(f => f.Id == 1).ToList();
        var sides = faces.Where(f => f.Edges is not null).ToList();
        Assert.True(sides.Count >= 6, $"{sides.Count} trechos"); // pelo menos três faces visíveis, cada uma em dois trechos ou mais
        Assert.All(sides, f => Assert.True(f.Edges![1] && f.Edges[3])); // arestas ao longo da barra sempre
        Assert.True(sides.Count(f => f.Edges![0]) < sides.Count); // a aresta de corte só no primeiro trecho de cada face
        Assert.All(faces, f => Assert.True(f.Concrete));
        Assert.True(faces.Select(f => f.Depth).Distinct().Count() > 3); // profundidades próprias de cada trecho
    }

    [Fact]
    public void Steel_members_keep_the_steel_color()
    {
        var (scene, cam) = Beam(SampleModels.Steel with { Kind = MaterialKind.Steel });
        Assert.All(FrameBuilder.Build(scene, cam, 800, 600).Body.OfType<FacePrim>(), f => Assert.False(f.Concrete));
    }
}
