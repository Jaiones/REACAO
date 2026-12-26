using Reacao.App.ViewModels.Panes;
using Reacao.Catalogs.Slabs;
using Reacao.Core.Model;
using Reacao.Editor.Editing;
using Reacao.Editor.Scene;
using Xunit;

namespace Reacao.App.Tests;

// Tipo da laje no inspetor (achado do teste do prédio com laje mista, 22/12): antes só o assistente gravava SlabSystem.
// Os números copiados do catálogo são os da proposta do assistente (SlabSystemOp, testada no Editor).
public sealed class SlabTypeInspectorTests : IDisposable
{
    private readonly Shell _s = new();

    public void Dispose() => _s.Dispose();

    private ChoiceField Choice(string label) => _s.Vm.Dock.Properties.Fields.OfType<ChoiceField>().Single(f => f.Label == label);

    private static void Pick(ChoiceField f, string label) => f.Selected = f.Items.Single(i => i.Label == label);

    [Fact]
    public void Two_slabs_become_steel_deck_and_ribbed_in_one_undo_step_each()
    {
        var material = new Material("C30", 30e6, 0.2, 25);
        for (var i = 0; i < 2; i++)
            _s.Vm.Session.History.Execute(PlateEdits.AddPlate(
                [new Vec3(4 * i, 0, 3), new Vec3(4 * i + 4, 0, 3), new Vec3(4 * i + 4, 5, 3), new Vec3(4 * i, 5, 3)], new PlateSpec(0.12, material, 1)));
        _s.Vm.Interaction.Selection = SelectionSet.Of(plates: [1, 2]);
        Assert.Equal("Maciça", Choice("Tipo de laje").Selected!.Label);

        Pick(Choice("Tipo de laje"), "Steel deck");
        var deck = SlabCatalog.Embedded.SteelDecks[0].Designation;
        foreach (var p in _s.Vm.Session.Document.Plates.Values)
        {
            Assert.Equal(SlabType.SteelDeck, p.System!.Type);
            Assert.Equal(deck, p.System.Product);
            Assert.Equal(new Vector3(1, 0, 0), p.System.Direction);
            Assert.True(p.System.Composite);
        }

        Pick(Choice("Direção"), "Ao longo de Y");
        Assert.All(_s.Vm.Session.Document.Plates.Values, p => Assert.Equal(new Vector3(0, 1, 0), p.System!.Direction));
        var topping = _s.Vm.Dock.Properties.Fields.OfType<TextField>().Single(f => f.Label == "Capa ou mesa");
        Assert.Equal("5", topping.Text);
        topping.Text = "8";
        topping.Commit();
        Assert.All(_s.Vm.Session.Document.Plates.Values, p => Assert.Equal(0.08, p.System!.Topping!.Value, 9));

        // Armaduras da laje mista (formato 51) no inspetor; mudar a capa depois não as apaga.
        TextField Field(string label) => _s.Vm.Dock.Properties.Fields.OfType<TextField>().Single(f => f.Label == label);
        var negative = Field("Armadura negativa");
        negative.Text = "2,5";
        negative.Commit();
        Field("Armadura transversal (tela)").Text = "0,8";
        Field("Armadura transversal (tela)").Commit();
        Assert.All(_s.Vm.Session.Document.Plates.Values, p => Assert.Equal((2.5e-4, 0.8e-4), (p.System!.NegativeRebar!.Value, p.System.TransverseRebar!.Value)));
        topping = Field("Capa ou mesa");
        topping.Text = "7";
        topping.Commit();
        Assert.All(_s.Vm.Session.Document.Plates.Values, p => Assert.Equal(2.5e-4, p.System!.NegativeRebar!.Value, 12));
        Field("Armadura negativa").Text = "";
        Field("Armadura negativa").Commit();
        Assert.All(_s.Vm.Session.Document.Plates.Values, p => Assert.Null(p.System!.NegativeRebar));

        // Nervurada com cubeta: entre-eixo e nervura saem do catálogo pela altura da fôrma.
        _s.Vm.Interaction.Selection = SelectionSet.Of(plates: [2]);
        Pick(Choice("Tipo de laje"), "Nervurada");
        var form = SlabCatalog.Embedded.RibForms[0];
        var s = _s.Vm.Session.Document.Plates[2].System!;
        Assert.Equal(form.Designation, s.Filler);
        Assert.Equal(form.RibSpacing / 1000, s.RibSpacing!.Value, 9);
        Assert.Equal(form.Heights[0].RibMean / 1000, s.RibWidth!.Value, 9);

        // Altura que a cubeta não tem: não aplica e diz por quê.
        var total = _s.Vm.Dock.Properties.Fields.OfType<TextField>().Single(f => f.Label == "Altura total");
        total.Text = "13,3";
        total.Commit();
        Assert.Contains("não tem altura", total.Error, StringComparison.Ordinal);
        Assert.Equal(s, _s.Vm.Session.Document.Plates[2].System);

        Pick(Choice("Tipo de laje"), "Maciça");
        Assert.Null(_s.Vm.Session.Document.Plates[2].System);
        _s.Vm.Session.History.Undo();
        Assert.Equal(s, _s.Vm.Session.Document.Plates[2].System);
    }
}
