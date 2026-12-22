using System.Globalization;
using Reacao.App.Modules.Fundacoes;
using Reacao.Core.IO;
using Reacao.Core.Model;
using Reacao.Editor.Editing;
using Xunit;

namespace Reacao.App.Tests;

// O que a janela de Fundações guarda e o que ela descarta ao trocar de nó, de tipo e de modelo.
public sealed class FoundationsWindowStateTests : IDisposable
{
    private readonly Shell _s = new();

    public void Dispose() => _s.Dispose();

    private FoundationsViewModel Open()
    {
        var m = new StructuralModel();
        var concrete = new Material("C25", 24e6, 0.2, 25);
        var section = new Section("P", 0.08, 1e-3, 2.7e-4, 7e-4);
        for (var i = 0; i < 2; i++)
        {
            var foot = m.AddNode(2 * i + 1, 5 * i, 0, 0);
            m.AddMember(new Member(i + 1, foot, m.AddNode(2 * i + 2, 5 * i, 0, 3), section, concrete));
            m.AddSupport(new Support(foot, [true, true, true, true, true, true]));
        }

        var q = new LoadCase("Q");
        q.Add(new NodalLoad(m.GetNode(2), 0, 0, -100));
        q.Add(new NodalLoad(m.GetNode(4), 0, 0, -700));
        m.AddLoadCase(q);
        m.AddCombination("ELS", (q, 1.0));
        m.AddCombination("ELU", (q, 1.4));
        _s.Vm.Session.OpenJson(ModelFile.ToJson(m));
        Select(1);
        Assert.True(_s.Vm.Registry.Run("model.foundations"));
        _s.Vm.RunAnalysisNow();
        return _s.Vm.Foundations!;
    }

    private void Select(int node) => _s.Vm.Interaction.Selection = SelectionSet.Empty with { Nodes = [node] };

    [Fact]
    public void Another_node_drops_the_reactions_and_the_checks_of_the_first()
    {
        var f = Open();
        f.FromModelCommand.Execute(null);
        f.CheckCommand.Execute(null);
        Assert.NotEmpty(f.Checks);

        Select(3);
        Assert.Equal("3", f.Node);
        Assert.Empty(f.Loads); // antes, os 100 kN do nó 1 verificavam a sapata do nó 3, de 700 kN
        Assert.Empty(f.Checks);
        Assert.Equal("", f.Summary);

        // Linhas digitadas não são de nó nenhum: ficam.
        f.AddLoadCommand.Execute(null);
        f.Node = "1";
        Assert.Single(f.Loads);
    }

    [Fact]
    public void Editing_the_model_keeps_what_was_typed_in_the_window()
    {
        var f = Open();
        f.FromModelCommand.Execute(null);
        f.CheckCommand.Execute(null);
        f.SuggestBarsCommand.Execute(null);
        f.SaveCommand.Execute(null);
        Assert.Equal("", f.Error);
        Assert.All(f.Bars, b => Assert.NotNull(b.Required)); // gravar não apaga a As necessária
        Assert.NotNull(f.SelectedSaved);

        f.A = "3,3";
        _s.Vm.Session.History.Execute(PropertyEdits.AddLoadCase("X", LoadNature.Variable));
        Assert.Equal("3,3", f.A);

        f.SaveCommand.Execute(null);
        Assert.Equal(3.3, Assert.Single(_s.Vm.Session.Document.Foundations).A, 9);
        _s.Vm.Session.History.Undo();
        Assert.Equal("2", f.A); // desfazer mostra a fundação de antes
    }

    [Fact]
    public void Another_kind_starts_without_the_bars_of_the_first()
    {
        var f = Open();
        f.FromModelCommand.Execute(null);
        f.CheckCommand.Execute(null);
        Assert.Contains(f.Bars, b => b.Position == "a");
        f.Kind = f.Kinds[1];
        Assert.Empty(f.Bars);
        f.CheckCommand.Execute(null);
        Assert.Equal("tirante", Assert.Single(f.Bars).Position);
    }

    [Fact]
    public void A_new_analysis_warns_that_the_reactions_are_old()
    {
        var f = Open();
        f.FromModelCommand.Execute(null);
        f.CheckCommand.Execute(null);
        Assert.DoesNotContain(_s.L["foundations.note.oldResults"], f.Notes);
        _s.Vm.RunAnalysisNow();
        f.CheckCommand.Execute(null);
        Assert.Contains(_s.L["foundations.note.oldResults"], f.Notes);
    }

    // NBR 6118:2023, 20.1: barras da armadura de flexão a no máximo 20 cm.
    [Fact]
    public void Suggested_footing_bars_cover_the_base_at_no_more_than_20_cm()
    {
        var f = Open();
        f.FromModelCommand.Execute(null);
        f.CheckCommand.Execute(null);
        f.SuggestBarsCommand.Execute(null);
        Assert.Equal(["a", "b"], f.Bars.Select(b => b.Position).Order());
        Assert.All(f.Bars, b =>
        {
            Assert.True(b.Ok);
            Assert.InRange(double.Parse(b.Spacing, _s.L.Culture), 1, 200);
        });
        // Barras de a se repartem em b = 1,6 m com 5 cm de cobrimento: 1,5/0,2 arredondado para 8 vãos.
        Assert.True(int.Parse(f.Bars.Single(b => b.Position == "a").Count, CultureInfo.InvariantCulture) >= 9);
    }
}
