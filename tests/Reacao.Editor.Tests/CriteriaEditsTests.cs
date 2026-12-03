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

    [Fact]
    public void Project_data_round_trips_through_the_file_block_and_is_undoable()
    {
        var info = new ProjectInfo { Work = "Galpão industrial", Client = "Sardo", Engineer = "Eng. Fulano", Registration = "CREA-PA 0000", Revision = "R01" };
        var h = new DocumentHistory(Frame());
        Assert.True(h.Execute(CriteriaEdits.SetProject(info)));
        Assert.False(h.Execute(CriteriaEdits.SetProject(info)));

        var json = DocumentSession.Write(h.Current);
        Assert.Contains("\"projeto\"", json);
        var back = DocumentSession.Read(json);
        Assert.Equal(info, back.Project);
        Assert.Equal(h.Current.Nodes.Count, back.Nodes.Count);

        h.Undo();
        Assert.True(h.Current.Project.IsEmpty);
        Assert.DoesNotContain("\"projeto\"", DocumentSession.Write(h.Current)); // sem dados, o arquivo fica igual ao do núcleo
        Assert.Equal(Reacao.Core.IO.ModelFile.ToJson(ModelBridge.ToModel(h.Current)), DocumentSession.Write(h.Current));
    }
}
