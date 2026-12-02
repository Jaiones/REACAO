using System.Collections.Immutable;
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

    // Frente de normas (PR #24, .reacao versão 2): natureza, ocorrência, classes de γ e ψ, imperfeição, grupos,
    // combinação gerada e critérios precisam sobreviver à ida e volta; sem isso, desfazer apagaria esses dados.
    [Fact]
    public void Round_trip_keeps_load_classification_groups_imperfections_and_criteria()
    {
        var model = SampleModels.Everything();
        var g = model.LoadCases[0];
        g.Nature = LoadNature.Permanent;
        g.GammaClass = "pp-metalica";
        var q = model.LoadCases.First(c => c.Name == "Q");
        q.Nature = LoadNature.Variable;
        q.Occurrence = LoadOccurrence.SpecialOrConstruction;
        q.PsiClass = "uso-sem-predominancia";
        var q2 = model.AddLoadCase(new LoadCase("Q2") { Nature = LoadNature.Variable, Occurrence = LoadOccurrence.SpecialOrConstruction });
        model.AddLoadGroup("Sobrecargas", LoadGroupRelation.Alternative, q, q2);
        // a imperfeição vem antes do caso de origem na lista, para testar a religação em segunda passagem
        var imp = new LoadCase("Imperfeição de G") { Nature = LoadNature.Permanent };
        imp.Imperfection = new ImperfectionLink(g, LoadDirection.GlobalX, 1.0 / 300);
        model.AddLoadCase(imp);
        model.AddCombination(new LoadCombination("ELU gerada", [(g, 1.25), (q, 1.5), (q2, 1.5 * 0.7)])
        {
            Kind = CombinationKind.UltimateSpecial,
            Description = "Combinação gerada para o teste",
        });
        model.Criteria = new ProjectCriteria { Code = "NBR 8681:2025", Level = CriteriaLevel.Expert };
        model.Criteria.Options["construcao"] = "metalica";
        model.Criteria.Overrides.Add(new CoefficientOverride("gamma:pp-metalica", 1.30, "Teste de desvio"));

        var expected = ModelFile.ToJson(model);
        var doc = ModelBridge.FromModel(model);
        Assert.Equal(expected, ModelFile.ToJson(ModelBridge.ToModel(doc)));

        // imperfeição antes da origem na lista do documento: a ponte religa mesmo assim
        var reordered = doc with { LoadCases = doc.LoadCases.Reverse().ToImmutableList() };
        var back = ModelBridge.ToModel(reordered);
        var link = back.LoadCases.Single(c => c.Name == "Imperfeição de G").Imperfection!;
        Assert.Same(back.LoadCases.Single(c => c.Name == g.Name), link.Source);

        // o documento não compartilha os critérios mutáveis com o modelo de origem nem com o modelo montado
        model.Criteria.Options["construcao"] = "concreto";
        Assert.Equal("metalica", doc.Criteria!.Options["construcao"]);
        back.Criteria!.Options["construcao"] = "madeira";
        Assert.Equal("metalica", doc.Criteria.Options["construcao"]);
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
