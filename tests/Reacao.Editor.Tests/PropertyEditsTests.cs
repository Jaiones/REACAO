using System.Collections.Immutable;
using System.Globalization;
using Reacao.Core.Model;
using Reacao.Editor.Document;
using Reacao.Editor.Editing;
using Xunit;

namespace Reacao.Editor.Tests;

// Inspetor e tabelas: regras de edição do documento (sem cálculo de engenharia).

public class PropertyEditsTests
{
    private static readonly CultureInfo Pt = CultureInfo.GetCultureInfo("pt-BR");

    private static ModelDocument Frame() => ModelBridge.FromModel(SampleModels.Frame());

    private static ModelDocument WithCases()
    {
        var d = Frame(); // caso "G"
        d = PropertyEdits.AddLoadCase("Q — sobrecarga", LoadNature.Variable).Apply(d);
        d = PropertyEdits.AddLoadCase("V0 — vento", LoadNature.Wind).Apply(d);
        return d;
    }

    [Fact]
    public void Nodes_change_only_the_given_coordinates_in_batch()
    {
        var d = PropertyEdits.SetNodes([2, 3], null, null, 4).Apply(Frame());
        Assert.Equal((0.0, 4.0), (d.Nodes[2].X, d.Nodes[2].Z));
        Assert.Equal((5.0, 4.0), (d.Nodes[3].X, d.Nodes[3].Z));
        Assert.Same(d, PropertyEdits.SetNodes([2], 0, 0, 4).Apply(d));
    }

    [Fact]
    public void Members_change_in_batch_and_keep_the_rest()
    {
        var doc = Frame();
        var change = new MemberChanges
        {
            Section = SampleModels.Wsmall,
            RollAngle = Math.PI / 2,
            ConnectionAtEnd = EndConnection.Pinned,
            Behavior = MemberBehavior.Truss,
        };
        var d = PropertyEdits.SetMembers([1, 3], change).Apply(doc);
        foreach (var id in new[] { 1, 3 })
        {
            Assert.Same(SampleModels.Wsmall, d.Members[id].Section);
            Assert.Equal(Math.PI / 2, d.Members[id].RollAngle);
            Assert.Equal(EndConnection.Pinned, d.Members[id].ConnectionAtEnd);
            Assert.Equal(EndConnection.Rigid, d.Members[id].ConnectionAtStart);
            Assert.Equal(MemberBehavior.Truss, d.Members[id].Behavior);
            Assert.Same(SampleModels.Steel, d.Members[id].Material);
        }

        Assert.Same(doc.Members[2], d.Members[2]);
        Assert.Same(d, PropertyEdits.SetMembers([1], new MemberChanges { Section = SampleModels.Wsmall }).Apply(d));
    }

    [Fact]
    public void Loads_are_replaced_and_deleted_by_position()
    {
        var doc = Frame();
        var key = doc.LoadCases[0].Key;
        var nodal = (NodalLoad)doc.LoadCases[0].Loads.Single(l => l is NodalLoad);
        var i = doc.LoadCases[0].Loads.IndexOf(nodal);
        var d = PropertyEdits.SetLoad(key, i, nodal with { Fx = 9 }).Apply(doc);
        Assert.Equal(9, ((NodalLoad)d.LoadCases[0].Loads[i]).Fx);
        d = PropertyEdits.DeleteLoads(key, [i]).Apply(d);
        Assert.Single(d.LoadCases[0].Loads);
        Assert.Same(d, PropertyEdits.SetLoad(key, 99, nodal).Apply(d));
    }

    [Fact]
    public void Cases_are_added_renamed_and_deleted_with_their_references()
    {
        var d = WithCases();
        Assert.Equal(3, d.LoadCases.Count);
        var q = d.LoadCases[1];
        Assert.Equal(LoadNature.Variable, q.Nature);
        Assert.Equal(q.Key + 2, d.NextLoadCaseKey);

        d = PropertyEdits.UpdateLoadCase(q.Key, c => c with { Name = "Q", PsiClass = "x" }).Apply(d);
        Assert.Equal("Q", d.LoadCases[1].Name);

        var g = d.LoadCases[0].Key;
        d = PropertyEdits.AddCombination("C1", [new(g, 1.25), new(q.Key, 1.5)]).Apply(d);
        d = PropertyEdits.AddCombination("C2", [new(q.Key, 1.0)]).Apply(d);
        d = PropertyEdits.DeleteLoadCase(q.Key).Apply(d);
        Assert.Equal(2, d.LoadCases.Count);
        Assert.Single(d.Combinations); // C2 ficou sem termos e saiu
        Assert.Equal([new CombinationTerm(g, 1.25)], d.Combinations[0].Terms);
        ModelBridge.ToModel(d); // consistente
    }

    [Fact]
    public void Combination_text_round_trips_with_short_names_and_comma_decimals()
    {
        var d = WithCases();
        var (terms, error) = PropertyEdits.ParseTerms("1,25 G + 1.5·q + v0", d.LoadCases);
        Assert.Null(error);
        Assert.Equal([1.25, 1.5, 1.0], terms.Select(t => t.Factor));
        Assert.Equal("1,25 G + 1,5 Q + 1 V0", PropertyEdits.FormatTerms(terms, d.LoadCases, Pt));

        Assert.Equal("2 X", PropertyEdits.ParseTerms("1 G + 2 X", d.LoadCases).Error);
        Assert.Equal(-0.9, PropertyEdits.ParseTerms("-0,9 G", d.LoadCases).Terms[0].Factor);
        Assert.NotNull(PropertyEdits.ParseTerms("", d.LoadCases).Error);
        Assert.Equal("Q", PropertyEdits.ShortName("Q — sobrecarga"));
    }

    // Os oito casos do vento têm o mesmo nome curto: a tabela mostrava "1,4 Vento" em todos, e editar qualquer fator
    // trocava o vento da combinação pelo primeiro.
    [Fact]
    public void Combination_text_keeps_the_wind_case_when_the_short_names_repeat()
    {
        var d = WithCases();
        foreach (var name in new[] { "Vento 0° Cpi +0.2", "Vento 0° Cpi -0.3", "Vento 90° Cpi +0.2" })
            d = PropertyEdits.AddLoadCase(name, LoadNature.Variable).Apply(d);
        var last = d.LoadCases[^1].Key;
        CombinationTerm[] terms = [new(d.LoadCases[0].Key, 1.25), new(last, 1.4), new(d.LoadCases[1].Key, 1.2)];
        var text = PropertyEdits.FormatTerms(terms, d.LoadCases, Pt);
        Assert.Equal("1,25 G + 1,4 Vento 90° Cpi +0.2 + 1,2 Q", text);
        Assert.Equal(terms, PropertyEdits.ParseTerms(text, d.LoadCases).Terms);
        Assert.Equal("1,4 Vento", PropertyEdits.ParseTerms("1,25 G + 1,4 Vento", d.LoadCases).Error); // qual deles?
    }

    [Fact]
    public void Editing_a_generated_combination_makes_it_the_users_and_regenerating_keeps_the_users()
    {
        var d = WithCases();
        var g = d.LoadCases[0].Key;
        var generated = new CombinationEntry("ELU 1", [new(g, 1.4)]) { Kind = CombinationKind.UltimateNormal };
        d = PropertyEdits.ReplaceGenerated([generated]).Apply(d);
        d = PropertyEdits.AddCombination("Minha", [new(g, 1)]).Apply(d);
        d = PropertyEdits.ReplaceGenerated([generated with { Name = "ELU 1b" }, generated with { Name = "ELU 2" }]).Apply(d);
        Assert.Equal(["Minha", "ELU 1b", "ELU 2"], d.Combinations.Select(c => c.Name));

        d = PropertyEdits.SetCombination(1, "ELU 1b", [new(g, 1.35)]).Apply(d);
        Assert.Equal(CombinationKind.User, d.Combinations[1].Kind);
        d = PropertyEdits.DeleteCombinations([0, 2]).Apply(d);
        Assert.Equal(["ELU 1b"], d.Combinations.Select(c => c.Name));
    }
}
