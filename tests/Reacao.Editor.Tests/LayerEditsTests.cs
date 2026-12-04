using Reacao.Core.Model;
using Reacao.Editor.Document;
using Reacao.Editor.Editing;
using Reacao.Editor.Scene;
using Xunit;

namespace Reacao.Editor.Tests;

/// <summary>Camadas no editor (ADR 0026, sobre o formato 6 da ADR 0049). Só organização de tela; nada de cálculo.</summary>
public sealed class LayerEditsTests
{
    private static DocumentHistory Portico() => new(ModelBridge.FromModel(SampleModels.Frame()));

    [Fact]
    public void Create_assign_hide_and_color_by_layer()
    {
        var h = Portico();
        Assert.Equal("Camada 1", LayerEdits.NextName(h.Current));
        Assert.True(h.Execute(LayerEdits.Add("Pilares", "#e5383b")));
        Assert.Equal("#E5383B", h.Current.Layers.Single().Color);
        Assert.Throws<InvalidOperationException>(() => h.Execute(LayerEdits.Add("pilares")));
        Assert.Throws<InvalidOperationException>(() => h.Execute(LayerEdits.Add("Vigas", "vermelho")));

        // Os dois pilares e o nó do pé esquerdo (com apoio): o apoio vai junto.
        Assert.True(h.Execute(LayerEdits.Assign(SelectionSet.Of([1], [1, 3]), "Pilares")));
        Assert.Equal("Pilares", LayerEdits.LayerOf(h.Current, LayerTarget.Support, 1));
        Assert.Equal((1, 2, 0, 1), LayerEdits.Count(h.Current, "Pilares"));
        Assert.Equal([1, 3], LayerEdits.Objects(h.Current, "Pilares").Members);
        Assert.Equal("Pilares", LayerEdits.CommonLayer(h.Current, SelectionSet.Of(members: [1, 3])));
        Assert.Equal("*", LayerEdits.CommonLayer(h.Current, SelectionSet.Of(members: [1, 2])));

        var scene = SceneModel.Build(h.Current);
        Assert.Equal(0xFFE5383Bu, scene.MemberColors[1]);
        Assert.False(scene.MemberColors.ContainsKey(2)); // viga sem camada: cor do tema

        Assert.True(h.Execute(LayerEdits.SetVisible("Pilares", false)));
        scene = SceneModel.Build(h.Current);
        Assert.Equal([2], scene.Members.Select(m => m.Id));
        Assert.DoesNotContain(scene.Nodes, n => n.Id == 1);
        Assert.Equal([4], scene.Supports.Select(s => s.NodeId)); // o apoio do nó 1 some com a camada

        // Esconder é uma edição: desfaz.
        h.Undo();
        Assert.Equal(3, SceneModel.Build(h.Current).Members.Count);
    }

    [Fact]
    public void Rename_keeps_objects_delete_frees_them_and_deleted_objects_leave_the_layer()
    {
        var h = Portico();
        h.Execute(LayerEdits.Add("Vigas"));
        h.Execute(LayerEdits.Assign(SelectionSet.Of(members: [2]), "Vigas"));
        h.Execute(LayerEdits.Rename("Vigas", "Vigas de cobertura"));
        Assert.Equal("Vigas de cobertura", LayerEdits.LayerOf(h.Current, LayerTarget.Member, 2));
        Assert.Throws<InvalidOperationException>(() => h.Execute(LayerEdits.Rename("Vigas de cobertura", " ")));

        // Apagar a barra tira a ligação; uma barra nova com o mesmo número nasce sem camada.
        h.Execute(ModelEdits.DeleteMembers([2]));
        Assert.Empty(h.Current.LayerAssignments);
        h.Undo();
        Assert.Equal("Vigas de cobertura", LayerEdits.LayerOf(h.Current, LayerTarget.Member, 2));

        // Apagar a camada deixa a barra no modelo, sem camada.
        h.Execute(LayerEdits.Delete("Vigas de cobertura"));
        Assert.Empty(h.Current.Layers);
        Assert.Empty(h.Current.LayerAssignments);
        Assert.True(h.Current.Members.ContainsKey(2));

        // Tirar da camada (nulo).
        h.Undo();
        Assert.True(h.Execute(LayerEdits.Assign(SelectionSet.Of(members: [2]), null)));
        Assert.Null(LayerEdits.LayerOf(h.Current, LayerTarget.Member, 2));
    }

    [Fact]
    public void Layers_go_to_the_core_model_and_back()
    {
        var h = Portico();
        h.Execute(LayerEdits.Add("Pilares", "#2B4BD8"));
        h.Execute(LayerEdits.Assign(SelectionSet.Of([4], [3]), "Pilares"));
        h.Execute(LayerEdits.SetVisible("Pilares", false));

        var model = ModelBridge.ToModel(h.Current);
        Assert.Equal(new Layer("Pilares", "#2B4BD8", false), model.Layers.Single());
        Assert.Equal("Pilares", model.LayerOf(LayerTarget.Support, 4));
        var back = ModelBridge.FromModel(model);
        Assert.Equal(h.Current.LayerAssignments.OrderBy(kv => kv.Key).ToList(), back.LayerAssignments.OrderBy(kv => kv.Key).ToList());

        var frame = FrameBuilder.Build(SceneModel.Build(back), new Camera(), 800, 600,
            new DisplayOptions { ShowLayerColors = false });
        Assert.Empty(frame.MemberColors);
    }
}
