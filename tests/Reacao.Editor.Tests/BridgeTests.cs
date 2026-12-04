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

    // Formato 3 (ADR 0046, issues #28 e #25): eixos, níveis e orientação da seção precisam passar pela ponte; sem
    // isso, desfazer e salvar apagariam esses dados (como aconteceu no PR #26).
    [Fact]
    public void Round_trip_keeps_grid_axes_levels_and_section_orientation()
    {
        var model = ModelWithDrawingReferences();
        var expected = ModelFile.ToJson(model);
        var doc = ModelBridge.FromModel(model);
        Assert.Equal(2, doc.GridAxes.Count);
        Assert.Equal(2, doc.Levels.Count);
        Assert.Equal("Pórtico de teste", doc.Project.Work);
        Assert.Equal(expected, ModelFile.ToJson(ModelBridge.ToModel(doc)));

        // Editar a barra (troca de nó) mantém a seção com a orientação.
        var moved = ModelEdits.MoveNodes([2], 0, 0, 1).Apply(doc);
        var section = ModelBridge.ToModel(moved).GetMember(1).Section;
        Assert.Equal(SectionAxis.Y, section.AxisOnLocalY);
        Assert.Equal("W 310 x 32,7", section.Profile!.Designation);

        // Trocar só as propriedades da seção preserva orientação e referência.
        var stiffer = section.WithSection(inertiaY: 1e-4);
        Assert.Equal((SectionAxis.Y, section.Profile, 1e-4), (stiffer.AxisOnLocalY!.Value, stiffer.Profile, stiffer.InertiaY));
    }

    [Fact]
    public void Edit_undo_and_save_keep_grid_axes_levels_and_section_orientation()
    {
        var json = ModelFile.ToJson(ModelWithDrawingReferences());
        var path = Path.Combine(Path.GetTempPath(), $"reacao-formato3-{Guid.NewGuid():N}.reacao");
        try
        {
            var session = new Reacao.Editor.Session.DocumentSession();
            session.OpenJson(json);
            Assert.True(session.History.Execute(ModelEdits.MoveNodes([2], 0, 0, 1)));
            session.Save(path);
            var edited = ModelFile.Load(path);
            Assert.Equal(2, edited.GridAxes.Count);
            Assert.Equal("CREA-PA 0000", edited.Project.Registration);
            Assert.Equal(SectionAxis.Y, edited.GetMember(1).Section.AxisOnLocalY);

            Assert.True(session.History.Undo());
            session.Save(path);
            Assert.Equal(json, File.ReadAllText(path));
        }
        finally
        {
            File.Delete(path);
        }
    }

    private static StructuralModel ModelWithDrawingReferences()
    {
        var model = SampleModels.Frame();
        var oriented = model.GetMember(1).Section with
        {
            AxisOnLocalY = SectionAxis.Y,
            Profile = new CatalogReference("Gerdau", "W 310 x 32,7"),
        };
        var rebuilt = ModelBridge.FromModel(model);
        rebuilt = rebuilt with { Members = rebuilt.Members.SetItem(1, rebuilt.Members[1].With(section: oriented)) };
        model = ModelBridge.ToModel(rebuilt);
        model.AddGridAxis(new GridAxis("A", 0, -1, 0, 1));
        model.AddGridAxis(new GridAxis("1", -1, 0, 7, 0) { MinZ = 0, MaxZ = 3 });
        model.AddLevel(new Level("Térreo", 0));
        model.AddLevel(new Level("Cobertura", 3));
        model.Project = new ProjectInfo { Work = "Pórtico de teste", Engineer = "Eng. Fulano", Registration = "CREA-PA 0000", Revision = "R00" };
        return model;
    }

    // Formato 5 (ADR 0048, issue #55): o motor oficial é do projeto e precisa passar pela ponte; sem isso, desfazer
    // e salvar o trocariam de volta para o Reação.
    [Theory]
    [InlineData(AnalysisEngine.OpenSees)]
    [InlineData(AnalysisEngine.Comparison)]
    public void Round_trip_and_edit_undo_save_keep_the_official_engine(AnalysisEngine engine)
    {
        var model = SampleModels.Everything();
        model.Analysis = new AnalysisSettings { Engine = engine };
        var json = ModelFile.ToJson(model);
        var doc = ModelBridge.FromModel(model);
        Assert.Equal(engine, doc.Analysis.Engine);
        Assert.Equal(json, ModelFile.ToJson(ModelBridge.ToModel(doc)));

        var path = Path.Combine(Path.GetTempPath(), $"reacao-formato5-{Guid.NewGuid():N}.reacao");
        try
        {
            var session = new Reacao.Editor.Session.DocumentSession();
            session.OpenJson(json);
            Assert.True(session.History.Execute(ModelEdits.MoveNodes([2], 0, 0, 1)));
            session.Save(path);
            Assert.Equal(engine, ModelFile.Load(path).Analysis.Engine);
            Assert.True(session.History.Undo());
            session.Save(path);
            Assert.Equal(json, File.ReadAllText(path));
        }
        finally
        {
            File.Delete(path);
        }
    }

    // Formato 6 (ADR 0049): tipo do material, descrição do caso e camadas precisam passar pela ponte; sem isso,
    // desfazer e salvar os apagariam (falha do PR #26). As camadas ficam fora das entidades: mover o nó, que recria
    // o nó e as barras ligadas a ele, não tira ninguém da camada.
    [Fact]
    public void Round_trip_and_edit_undo_save_keep_material_kind_case_description_and_layers()
    {
        var model = SampleModels.Everything();
        model.LoadCases[0].Description = "Peso próprio e revestimentos";
        model.AddLayer(new Layer("Estrutura", "#3366CC"));
        model.AddLayer(new Layer("Oculta", Visible: false));
        model.SetLayer(LayerTarget.Node, 2, "Estrutura");
        model.SetLayer(LayerTarget.Member, 1, "Estrutura");
        model.SetLayer(LayerTarget.Member, 2, "Oculta");
        model.SetLayer(LayerTarget.Support, model.Supports.First().Node.Id, "Oculta");
        var typed = new Material("aço tipado", 200e6, 77.8) { Kind = MaterialKind.Steel };
        var member = model.GetMember(1);
        model.RemoveMember(1);
        model.AddMember(new Member(1, member.Start, member.End, member.Section, typed));

        var json = ModelFile.ToJson(model);
        Assert.Contains("\"kind\": \"Steel\"", json);
        Assert.Contains("\"layers\"", json);
        var doc = ModelBridge.FromModel(model);
        Assert.Equal("Peso próprio e revestimentos", doc.LoadCases[0].Description);
        Assert.Equal(2, doc.Layers.Count);
        Assert.Equal("Oculta", doc.LayerAssignments[(LayerTarget.Member, 2)]);
        Assert.Equal(json, ModelFile.ToJson(ModelBridge.ToModel(doc)));

        var path = Path.Combine(Path.GetTempPath(), $"reacao-formato6-{Guid.NewGuid():N}.reacao");
        try
        {
            var session = new Reacao.Editor.Session.DocumentSession();
            session.OpenJson(json);
            Assert.True(session.History.Execute(ModelEdits.MoveNodes([2], 0, 0, 1)));
            session.Save(path);
            var saved = ModelFile.Load(path);
            Assert.Equal("Estrutura", saved.LayerOf(LayerTarget.Node, 2));
            Assert.Equal("Estrutura", saved.LayerOf(LayerTarget.Member, 1));
            Assert.Equal(MaterialKind.Steel, saved.GetMember(1).Material.Kind);
            Assert.Equal("Peso próprio e revestimentos", saved.LoadCases[0].Description);
            Assert.True(session.History.Undo());
            session.Save(path);
            Assert.Equal(json, File.ReadAllText(path));
        }
        finally
        {
            File.Delete(path);
        }
    }

    // Formato 7 (ADR 0050): propriedades de projeto e disposição da barra, grupos de flecha, placas, panos e cargas
    // deles, e configurações de análise com casos citados (pela chave no documento). Mover um nó recria as barras
    // ligadas a ele: o CoreCopy precisa levar o projeto e a disposição, senão desfazer e salvar os apagam.
    [Fact]
    public void Round_trip_and_edit_undo_save_keep_format_7_data()
    {
        var model = SampleModels.Everything();
        var member = model.GetMember(1);
        model.RemoveMember(1);
        model.AddMember(new Member(1, member.Start, member.End, member.Section with { Bounds = new SectionBounds(-0.1, 0.1, -0.2, 0.2) }, member.Material)
        {
            Design = new MemberDesign
            {
                Role = MemberRole.Column,
                BucklingY = BucklingAxis.WithFactor(2.0),
                LateralBuckling = new LateralBuckling { Top = new FlangeBracing { UnbracedLength = 1.5 } },
                ExcludeFromDesign = true,
            },
            Placement = new SectionPlacement { Point = InsertionPoint.BottomLeft, GlobalOffsetAtEnd = new Vector3(0.1, 0, 0) },
        });
        var outline = new[] { new Vector3(0, 0, 10), new Vector3(3, 0, 10), new Vector3(3, 3, 10), new Vector3(0, 3, 10) };
        model.SetPlate(new Plate(5, outline, 0.15, member.Material, 0.5) { Name = "L1" });
        model.SetLoadPanel(new LoadPanel(7, outline, PanelDistribution.OneWay) { SpanDirection = new Vector3(1, 0, 0) });
        model.SetDeflectionGroup(new DeflectionGroup("V1", new[] { 1 }, new DeflectionLimits { Total = new DeflectionLimit(250) }));
        model.LoadCases[0].Add(new PlatePressure(5, -4.0));
        model.LoadCases[0].Add(new PanelLoad(7, -1.0));
        model.Analysis = model.Analysis with
        {
            PDelta = new PDeltaSettings { Enabled = true },
            Modal = new ModalSettings { Modes = 4, MassFromLoads = new[] { new CaseFactor(model.LoadCases[0], 1.0) }, StiffnessCase = model.LoadCases[0] },
            Buckling = new BucklingSettings { Case = model.LoadCases[^1], Modes = 2 },
        };

        var json = ModelFile.ToJson(model);
        var doc = ModelBridge.FromModel(model);
        Assert.Single(doc.Plates);
        Assert.Single(doc.LoadPanels);
        Assert.Empty(doc.Analysis.Modal.MassFromLoads);
        Assert.Equal(doc.LoadCases[0].Key, doc.AnalysisCases.ModalMass.Single().CaseKey);
        Assert.Equal(doc.LoadCases[^1].Key, doc.AnalysisCases.BucklingCaseKey);
        Assert.Contains(doc.LoadCases[0].Loads, l => l is PlatePressure);
        Assert.Equal(json, ModelFile.ToJson(ModelBridge.ToModel(doc)));

        var path = Path.Combine(Path.GetTempPath(), $"reacao-formato7-{Guid.NewGuid():N}.reacao");
        try
        {
            var session = new Reacao.Editor.Session.DocumentSession();
            session.OpenJson(json);
            Assert.True(session.History.Execute(ModelEdits.MoveNodes([member.Start.Id], 0, 0, 0.5)));
            session.Save(path);
            var saved = ModelFile.Load(path);
            Assert.Equal(MemberRole.Column, saved.GetMember(1).Design!.Role);
            Assert.Equal(InsertionPoint.BottomLeft, saved.GetMember(1).Placement!.Point);
            Assert.Same(saved.LoadCases[0], saved.Analysis.Modal.StiffnessCase);
            Assert.Equal("L1", saved.FindPlate(5)!.Name);
            Assert.True(session.History.Undo());
            session.Save(path);
            Assert.Equal(json, File.ReadAllText(path));
        }
        finally
        {
            File.Delete(path);
        }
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
