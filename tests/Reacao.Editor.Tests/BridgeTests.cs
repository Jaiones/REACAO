using Reacao.Core.IO;
using Reacao.Core.Model;
using Reacao.Editor.Document;
using Reacao.Editor.Editing;
using Xunit;

namespace Reacao.Editor.Tests;

public class BridgeTests
{
    // ADR 0020, decisão 5, proteção (a): ida e volta sem perda.
    [Fact]
    public void Round_trip_of_every_entity_and_load_type_is_lossless()
    {
        var model = SampleModels.Everything();
        var expected = ModelFile.ToJson(model);
        var doc = ModelBridge.FromModel(model);
        Assert.Equal(expected, ModelFile.ToJson(ModelBridge.ToModel(doc)));
    }

    [Fact]
    public void Round_trip_through_the_file_text_is_lossless()
    {
        var json = ModelFile.ToJson(SampleModels.Everything());
        var doc = ModelBridge.FromModel(ModelFile.FromJson(json));
        Assert.Equal(json, ModelFile.ToJson(ModelBridge.ToModel(doc)));
    }

    [Fact]
    public void Plane_model_keeps_its_space()
    {
        var m = StructuralModel.Plane();
        m.AddPlaneNode(1, 0, 0);
        var back = ModelBridge.ToModel(ModelBridge.FromModel(m));
        Assert.Equal(ModelSpace.PlaneXZ, back.Space);
    }

    [Fact]
    public void Moving_a_node_relinks_members_supports_and_loads()
    {
        var doc = ModelBridge.FromModel(SampleModels.Frame());
        doc = ModelEdits.MoveNodes([2], 0, 0, 1).Apply(doc);
        var model = ModelBridge.ToModel(doc);
        var node = model.GetNode(2);
        Assert.Equal(4, node.Z);
        Assert.Same(node, model.GetMember(1).End);
        Assert.Same(node, model.GetMember(2).Start);
        Assert.Same(node, model.LoadCases[0].NodalLoads[0].Node);
        Assert.Same(model.GetMember(2), model.LoadCases[0].UniformLoads[0].Member);
        Assert.Equal(4.0, model.GetMember(1).Length, 12);
    }

    [Fact]
    public void Combinations_follow_the_case_key_not_the_name_or_position()
    {
        var doc = ModelBridge.FromModel(SampleModels.Everything());
        var keyOfFirstQ = doc.LoadCases.First(c => c.Name == "Q").Key;
        doc = ModelEdits.RenameLoadCase(keyOfFirstQ, "Sobrecarga").Apply(doc);
        var model = ModelBridge.ToModel(doc);
        var elu = model.Combinations.Single(c => c.Name == "ELU 1");
        Assert.Equal("Sobrecarga", elu.Terms[1].Case.Name);
        Assert.Equal(2, model.LoadCases[2].NodalLoads.Count);
    }

    [Fact]
    public void Dangling_reference_is_reported()
    {
        var doc = ModelBridge.FromModel(SampleModels.Frame());
        doc = doc with { Nodes = doc.Nodes.Remove(4) };
        var e = Assert.Throws<InvalidOperationException>(() => ModelBridge.ToModel(doc));
        Assert.Contains("nó 4", e.Message);
    }

    [Fact]
    public void Document_summary_lists_sections_and_materials_in_use()
    {
        var doc = ModelBridge.FromModel(SampleModels.Everything());
        Assert.Equal(2, doc.SectionsInUse.Count);
        Assert.Equal(2, doc.MaterialsInUse.Count);
        Assert.Equal(28, doc.NextNodeId);
        Assert.Equal(8, doc.NextMemberId);
        Assert.Equal(5, doc.NextLoadCaseKey);
    }
}
