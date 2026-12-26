using Reacao.App.ViewModels;
using Reacao.App.ViewModels.Panes;
using Reacao.Core.Model;
using Reacao.Editor.Editing;
using Xunit;

namespace Reacao.App.Tests;

/// <summary>
/// Editar carga já lançada pelo inspetor: valor, direção e caso, várias de uma vez, cada mudança um passo do desfazer.
/// Antes só dava para apagar e lançar de novo.
/// </summary>
public sealed class LoadEditTests : IDisposable
{
    private readonly Shell _s = new();

    public void Dispose() => _s.Dispose();

    [Fact]
    public async Task Cargas_ja_lancadas_mudam_de_valor_direcao_e_caso_varias_de_uma_vez()
    {
        await _s.Vm.OpenExampleAsync();
        var vm = _s.Vm;
        var d0 = vm.Session.Document;
        var bars = d0.Members.Keys.Take(3).ToList();
        var (g, q) = (d0.LoadCases[0].Key, d0.LoadCases[1].Key);
        vm.Session.History.Execute(DrawEdits.AddMemberLoads(g, bars, LoadDirection.GlobalZ, -5));
        var before = vm.Session.Document;
        var mine = before.LoadCases[0].Loads.OfType<MemberUniformLoad>().Where(l => bars.Contains(l.Member.Id) && l.Value == -5).ToList();
        Assert.Equal(3, mine.Count);

        // Barras com carga: o inspetor oferece selecionar as cargas delas para editar.
        vm.Interaction.Selection = SelectionSet.Empty with { Loads = SelectionSet.LoadSet(mine) };

        TextField Value() => vm.Dock.Properties.Fields.OfType<TextField>().Single(f => f.Label == _s.L["properties.load.value"]);
        ChoiceField Choice(string key) => vm.Dock.Properties.Fields.OfType<ChoiceField>().Single(f => f.Label == _s.L[key]);
        var value = Value();
        Assert.Equal("-5", value.Text);
        value.Text = "-7,5";
        value.Commit();
        IEnumerable<MemberUniformLoad> Picked() => vm.Interaction.Selection.Loads.Cast<MemberUniformLoad>();
        Assert.Equal(3, Picked().Count());
        Assert.All(Picked(), l => Assert.Equal(-7.5, l.Value));
        Assert.All(Picked(), l => Assert.Contains(l, vm.Session.Document.LoadCases[0].Loads));

        var dir = Choice("properties.load.direction");
        dir.Selected = dir.Items.Single(c => Equals(c.Value, LoadDirection.GlobalY));
        Assert.All(Picked(), l => Assert.Equal(LoadDirection.GlobalY, l.Direction));

        var @case = Choice("properties.load.case");
        @case.Selected = @case.Items.Single(c => Equals(c.Value, q));
        var d = vm.Session.Document;
        Assert.All(Picked(), l => Assert.DoesNotContain(l, d.LoadCases[0].Loads));
        Assert.All(Picked(), l => Assert.Contains(l, d.LoadCases[1].Loads));
        Assert.Equal(before.LoadCases[0].Loads.Count - 3, d.LoadCases[0].Loads.Count);

        // Três mudanças, três Ctrl+Z.
        vm.Session.History.Undo();
        vm.Session.History.Undo();
        vm.Session.History.Undo();
        Assert.Same(before, vm.Session.Document);
    }

    [Fact]
    public async Task Elementos_com_carga_levam_as_cargas_para_o_inspetor()
    {
        await _s.Vm.OpenExampleAsync();
        var vm = _s.Vm;
        var d0 = vm.Session.Document;
        var node = d0.Nodes.Keys.First();
        vm.Session.History.Execute(LoadEdits.AddNodal(d0.LoadCases[0].Key, [node], 0, 0, -10));
        vm.Interaction.Selection = SelectionSet.Of(nodes: [node]);
        var select = vm.Dock.Properties.Fields.OfType<ActionField>().Single(f => f.Label == _s.L["properties.loads.on"]);
        select.RunCommand.Execute(null);
        Assert.NotEmpty(vm.Interaction.Selection.Loads);

        var fz = vm.Dock.Properties.Fields.OfType<TextField>().Single(f => f.Label == "Fz");
        fz.Text = "-12";
        fz.Commit();
        Assert.Contains(vm.Session.Document.LoadCases[0].Loads.OfType<NodalLoad>(), l => l.Node.Id == node && l.Fz == -12);
    }
}
