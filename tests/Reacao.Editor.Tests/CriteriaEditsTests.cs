using Reacao.Core.Model;
using Reacao.Editor.Document;
using Reacao.Editor.Editing;
using Reacao.Editor.Session;
using Xunit;

namespace Reacao.Editor.Tests;

// Critérios e dados gerais do projeto: regras de edição e de gravação (sem cálculo de engenharia).

public class CriteriaEditsTests
{
    private static ModelDocument Frame() => ModelBridge.FromModel(SampleModels.Frame());

    [Fact]
    public void Criteria_are_created_on_first_edit_and_options_go_back_to_default_when_cleared()
    {
        var d = CriteriaEdits.SetOption("estrutura", "metalica").Apply(Frame());
        Assert.Equal(CriteriaEdits.DefaultCode, d.Criteria!.Code);
        Assert.Equal("metalica", d.Criteria.Options["estrutura"]);

        var back = CriteriaEdits.SetOption("estrutura", null).Apply(d);
        Assert.False(back.Criteria!.Options.ContainsKey("estrutura"));
        Assert.Equal("metalica", d.Criteria.Options["estrutura"]); // o documento anterior não muda (cópia)
        Assert.Same(back, CriteriaEdits.SetOption("estrutura", null).Apply(back));
    }

    [Fact]
    public void Overrides_need_expert_and_leave_when_the_level_goes_down_or_the_code_changes()
    {
        var d = CriteriaEdits.SetLevel(CriteriaLevel.Expert).Apply(Frame());
        d = CriteriaEdits.SetOverride("psi0:vento", 0.5, "vento de projeto").Apply(d);
        Assert.Equal(new CoefficientOverride("psi0:vento", 0.5, "vento de projeto"), Assert.Single(d.Criteria!.Overrides));
        d = CriteriaEdits.SetOverride("psi0:vento", 0.55, "vento de projeto").Apply(d);
        Assert.Equal(0.55, Assert.Single(d.Criteria!.Overrides).Value);
        Assert.Empty(CriteriaEdits.SetOverride("psi0:vento", null).Apply(d).Criteria!.Overrides);

        Assert.Empty(CriteriaEdits.SetLevel(CriteriaLevel.Advanced).Apply(d).Criteria!.Overrides);
        var other = CriteriaEdits.SetOption("estrutura", "metalica").Apply(d);
        var switched = CriteriaEdits.SetCode("EN1990:2002").Apply(other);
        Assert.Empty(switched.Criteria!.Options);
        Assert.Empty(switched.Criteria.Overrides);
    }

    // Formato 4 (ADR 0047): os dados gerais são do núcleo e vão no campo "project" do arquivo, não mais no bloco
    // provisório "projeto" da ADR 0021.
    [Fact]
    public void Project_data_round_trips_through_the_core_file_and_is_undoable()
    {
        var info = new ProjectInfo { Work = "Galpão industrial", Client = "Sardo", Engineer = "Eng. Fulano", Registration = "CREA-PA 0000", Revision = "R01" };
        var h = new DocumentHistory(Frame());
        Assert.True(h.Execute(CriteriaEdits.SetProject(info)));
        Assert.False(h.Execute(CriteriaEdits.SetProject(info)));

        var json = Reacao.Core.IO.ModelFile.ToJson(ModelBridge.ToModel(h.Current));
        Assert.Contains("\"project\"", json);
        Assert.DoesNotContain("\"projeto\"", json);
        var back = ModelBridge.FromModel(Reacao.Core.IO.ModelFile.FromJson(json));
        Assert.Equal(info, back.Project);
        Assert.Equal(h.Current.Nodes.Count, back.Nodes.Count);

        h.Undo();
        Assert.True(h.Current.Project.IsEmpty);
        Assert.DoesNotContain("\"project\"", Reacao.Core.IO.ModelFile.ToJson(ModelBridge.ToModel(h.Current))); // sem dados, o campo não aparece
    }

    // Arquivo gravado com o bloco provisório "projeto" (ADR 0021): a sessão abre, os dados chegam ao documento e,
    // depois de editar, desfazer e salvar, o arquivo sai no formato atual com os dados no campo do núcleo.
    [Fact]
    public void File_with_the_provisional_block_is_migrated_on_open_and_saved_in_the_current_format()
    {
        var info = new ProjectInfo { Work = "Galpão", Client = "Sardo", Engineer = "Eng. Fulano", Registration = "CREA-PA 0000", Date = "02/12/2026" };
        var root = System.Text.Json.Nodes.JsonNode.Parse(Reacao.Core.IO.ModelFile.ToJson(ModelBridge.ToModel(Frame())))!.AsObject();
        root["format"] = 3;
        root["projeto"] = new System.Text.Json.Nodes.JsonObject
        {
            ["obra"] = info.Work, ["cliente"] = info.Client, ["responsavel"] = info.Engineer, ["registro"] = info.Registration, ["data"] = info.Date,
        };
        var path = Path.Combine(Path.GetTempPath(), $"reacao-formato4-{Guid.NewGuid():N}.reacao");
        try
        {
            File.WriteAllText(path, root.ToJsonString());
            var session = new DocumentSession();
            session.Open(path);
            Assert.Equal(info, session.Document.Project);

            Assert.True(session.History.Execute(CriteriaEdits.SetProject(info with { Revision = "R02" })));
            Assert.True(session.History.Undo());
            session.Save();
            var saved = File.ReadAllText(path);
            Assert.Contains($"\"format\": {Reacao.Core.IO.ModelFile.FormatVersion}", saved);
            Assert.DoesNotContain("\"projeto\"", saved);
            Assert.Equal(info, Reacao.Core.IO.ModelFile.FromJson(saved).Project);
        }
        finally
        {
            File.Delete(path);
        }
    }

    [Fact]
    public void Engine_edit_changes_the_document_and_undoes()
    {
        var h = new DocumentHistory(Frame());
        Assert.False(h.Execute(CriteriaEdits.SetEngine(Reacao.Core.Model.AnalysisEngine.Reacao))); // já é o padrão
        Assert.True(h.Execute(CriteriaEdits.SetEngine(Reacao.Core.Model.AnalysisEngine.OpenSees)));
        Assert.Equal(Reacao.Core.Model.AnalysisEngine.OpenSees, h.Current.Analysis.Engine);
        Assert.Equal(Reacao.Core.Model.AnalysisEngine.OpenSees, ModelBridge.ToModel(h.Current).Analysis.Engine);
        Assert.True(h.Undo());
        Assert.Equal(Reacao.Core.Model.AnalysisEngine.Reacao, h.Current.Analysis.Engine);
    }
}
