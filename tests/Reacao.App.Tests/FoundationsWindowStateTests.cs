using System.Globalization;
using Reacao.App.Modules.Fundacoes;
using Reacao.App.ViewModels;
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
        // Antes, os 100 kN do nó 1 verificavam a sapata do nó 3, de 700 kN; agora vêm as reações do nó 3 (25/12).
        Assert.NotEmpty(f.Loads);
        Assert.All(f.Loads, l => Assert.True(double.Parse(l.N.Replace(',', '.'), System.Globalization.CultureInfo.InvariantCulture) > 500, l.N));
        Assert.Empty(f.Checks);
        Assert.Equal("", f.Summary);
    }

    [Fact]
    public void Typed_rows_belong_to_no_node_and_stay()
    {
        var f = Open();
        f.Loads.Clear();
        f.AddLoadCommand.Execute(null);
        f.Node = "3";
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

    // Gravar a sapata não muda o que o cálculo lê: os resultados seguem na tela e a modal ainda se junta a eles.
    [Fact]
    public async Task Saving_a_foundation_keeps_the_results()
    {
        var f = Open();
        f.FromModelCommand.Execute(null);
        f.SaveCommand.Execute(null);
        Assert.Single(_s.Vm.Session.Document.Foundations);
        Assert.Equal(ResultsState.Available, _s.Vm.Results);
        Assert.True(_s.Vm.HasResults);

        var states = _s.Vm.LastResults.States.Count;
        await _s.Vm.RunModeAnalysisAsync(Reacao.Editor.Results.ResultKind.Buckling);
        Assert.True(_s.Vm.LastResults.States.Count > states);

        _s.Vm.Session.History.Execute(ModelEdits.MoveNodes([1], 0.5, 0, 0));
        Assert.Equal(ResultsState.Outdated, _s.Vm.Results);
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
        // Quatro estacas: duas filas de tirantes em cada direção, sem as barras da sapata.
        Assert.Equal(["a", "b"], f.Bars.Select(b => b.Position));
        Assert.All(f.Bars, b => Assert.Equal("", b.Count));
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

    // Três estacas com momento: as barras de cima e a suspensão são sugeridas mesmo com os tirantes em volta (22.7.4.1.1 e
    // 22.7.4.1.3), e o que a tela sugere passa na verificação.
    [Fact]
    public void Suggested_cap_extras_cover_the_tension_pile_and_the_suspension()
    {
        var f = Open();
        f.Kind = f.Kinds[1];
        (f.Piles, f.Spacing, f.PileDiameter, f.PileCapacity, f.H, f.A, f.B) = ("3", "2,0", "0,4", "900", "0,65", "3,0", "3,0");
        f.Loads.Clear();
        f.Loads.Add(new FootingLoadRow("ELS", "600", "0", "0", false));
        f.Loads.Add(new FootingLoadRow("ELU", "300", "600", "0", true));
        f.CheckCommand.Execute(null);
        f.SuggestBarsCommand.Execute(null);
        foreach (var position in new[] { "superior a", "superior b", "suspensão" })
        {
            var row = f.Bars.Single(b => b.Position == position);
            Assert.True(row.Required > 0 && int.Parse(row.Count, CultureInfo.InvariantCulture) > 0, position);
        }

        Assert.Equal(0, int.Parse(f.Bars.Single(b => b.Position == "suspensão").Count, CultureInfo.InvariantCulture) % 3);
        f.CheckCommand.Execute(null);
        Assert.Equal(3, f.Checks.Count(c => c.Item is "Barras de cima em a" or "Barras de cima em b" or "Estribos de suspensão"));
        Assert.All(f.Checks.Where(c => c.Item is "Barras de cima em a" or "Barras de cima em b" or "Estribos de suspensão"), c => Assert.True(c.Ok, c.Item));
    }

    // Bloco de uma estaca: os estribos horizontais do fendilhamento são sugeridos, conferidos, e a pendência some.
    [Fact]
    public void Hoops_of_a_cap_on_one_pile_are_suggested_and_checked()
    {
        var f = Open();
        f.Kind = f.Kinds[1];
        (f.Piles, f.PileDiameter, f.PileCapacity, f.H, f.A, f.B, f.Ap, f.Bp) = ("1", "0,4", "900", "0,55", "0,6", "0,6", "0,2", "0,3");
        f.Loads.Clear();
        f.Loads.Add(new FootingLoadRow("ELS", "400", "0", "0", false));
        f.Loads.Add(new FootingLoadRow("ELU", "560", "0", "0", true));
        f.CheckCommand.Execute(null);
        Assert.Contains(f.Notes, n => n.Contains("estribo horizontal", StringComparison.Ordinal));
        f.SuggestBarsCommand.Execute(null);
        Assert.Equal(("6,3", "4"), (f.Bars.Single(b => b.Position == "estribo horizontal").Diameter, f.Bars.Single(b => b.Position == "estribo horizontal").Count));
        f.CheckCommand.Execute(null);
        Assert.True(f.Checks.Single(c => c.Item == "Estribos horizontais do bloco").Ok);
        Assert.DoesNotContain(f.Notes, n => n.Contains("estribo horizontal", StringComparison.Ordinal));
    }

    // Sapata com o pilar tracionado: o concreto simples da face de cima costuma bastar; quem põe a posição a tem sugerida como malha e conferida.
    [Fact]
    public void Top_bars_of_a_footing_in_tension_are_suggested_and_checked()
    {
        var f = Open();
        f.Kind = f.Kinds[0];
        (f.A, f.B, f.H, f.FillHeight) = ("2,0", "2,0", "0,6", "1,0");
        f.Loads.Clear();
        f.Loads.Add(new FootingLoadRow("ELS", "300", "0", "0", false));
        f.Loads.Add(new FootingLoadRow("ELU", "420", "0", "0", true));
        f.Loads.Add(new FootingLoadRow("VENTO", "-60", "0", "0", true));
        f.CheckCommand.Execute(null);
        Assert.DoesNotContain(f.Bars, b => b.Position == "superior a");
        f.Bars.Add(new FootingBarRow("superior a", "10", "1", ""));
        f.CheckCommand.Execute(null);
        f.SuggestBarsCommand.Execute(null);
        var row = f.Bars.Single(b => b.Position == "superior a");
        Assert.True(row.Required > 0 && int.Parse(row.Count, CultureInfo.InvariantCulture) >= 10, row.Count); // 1,9 m a no máximo 20 cm
        f.CheckCommand.Execute(null);
        Assert.True(f.Checks.Single(c => c.Item == "Barras de cima em a").Ok);

        // Na piramidal também, com uma chamada só para a malha que acompanha a rampa.
        (f.EdgeHeight, f.TopMargin) = ("0,3", "0,05");
        f.CheckCommand.Execute(null);
        f.SuggestBarsCommand.Execute(null);
        f.CheckCommand.Execute(null);
        Assert.True(f.Checks.Single(c => c.Item == "Barras de cima em a").Ok);
        Assert.NotNull(f.Detail);
        Assert.Contains(f.Detail.Labels.Values, x => x.Contains('–'));
    }

    // Base que descola com fck acima de 40 MPa (sem concreto simples, 24.3): a malha de cima aparece sozinha, e sugerida tira a pendência.
    [Fact]
    public void Top_mesh_of_a_lifted_base_is_suggested()
    {
        var f = Open();
        f.Kind = f.Kinds[0];
        (f.A, f.B, f.H, f.FillHeight, f.Ap, f.Bp, f.Fck) = ("2,0", "1,2", "0,6", "1,4", "0,3", "0,2", "45");
        f.Loads.Clear();
        f.Loads.Add(new FootingLoadRow("ELS", "30", "0", "0", false));
        f.Loads.Add(new FootingLoadRow("ELU", "40", "85", "0", true));
        f.CheckCommand.Execute(null);
        Assert.Contains(f.Notes, n => n.Contains("A base descola", StringComparison.Ordinal));
        f.SuggestBarsCommand.Execute(null);
        Assert.True(int.Parse(f.Bars.Single(b => b.Position == "superior a").Count, CultureInfo.InvariantCulture) >= 7);
        f.CheckCommand.Execute(null);
        Assert.True(f.Checks.Single(c => c.Item == "Barras de cima em a").Ok);
        Assert.DoesNotContain(f.Notes, n => n.Contains("A base descola", StringComparison.Ordinal));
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
            Assert.InRange(double.Parse(b.Spacing, _s.L.Culture), 100, 200);
            // Antes a bitola saía sem olhar o espaçamento (10 φ 25 = 49 cm² para 9,7 necessários).
            var (phi, n) = (double.Parse(b.Diameter, _s.L.Culture) / 10, int.Parse(b.Count, CultureInfo.InvariantCulture));
            Assert.InRange(n * Math.PI * phi * phi / 4, b.Required!.Value, Math.Max(1.3 * b.Required!.Value, n * Math.PI * 0.16 + 1e-9));
        });
        // Barras de a se repartem em b = 1,6 m com 5 cm de cobrimento: 1,5/0,2 arredondado para 8 vãos.
        Assert.True(int.Parse(f.Bars.Single(b => b.Position == "a").Count, CultureInfo.InvariantCulture) >= 9);
    }
}
