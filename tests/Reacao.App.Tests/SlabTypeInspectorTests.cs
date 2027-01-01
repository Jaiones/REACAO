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

    // Casa lançada do zero pela tela (01/01/2027): a treliçada escolhida no inspetor ficava sem entre-eixo, nervura e altura,
    // a verificação dizia "Faltam o entre-eixo..." e a tela não tinha onde informar. Valores iniciais 42/10 cm (os dos testes
    // de treliçada do repositório) e altura = treliça + capa; todos editáveis. Depois, com TB 8L (13 cm) no vão de 4 m, as 8 lajes
    // reprovavam na flecha (51 mm contra 16, conferido à mão: elástica 7,0 mm, Branson ×3,7, fluência ×2,3).
    [Fact]
    public void Lattice_slab_from_the_inspector_has_editable_rib_geometry()
    {
        _s.Vm.Session.History.Execute(PlateEdits.AddPlate(
            [new Vec3(0, 0, 3), new Vec3(4, 0, 3), new Vec3(4, 3.5, 3), new Vec3(0, 3.5, 3)], new PlateSpec(0.12, new Material("C25", 28e6, 0.2, 25), 1)));
        _s.Vm.Interaction.Selection = SelectionSet.Of(plates: [1]);
        Pick(Choice("Tipo de laje"), "Treliçada");
        var s = _s.Vm.Session.Document.Plates[1].System!;
        var truss = (LatticeGirder)SlabCatalog.Embedded.Find(s.Product!)!;
        Assert.Equal((0.42, 0.10, truss.Height / 1000 + 0.05), (s.RibSpacing!.Value, s.RibWidth!.Value, s.TotalHeight!.Value));
        Assert.True(s.RibWidth < s.RibSpacing && s.Topping < s.TotalHeight);
        // Vigotas no menor vão (3,5 m, Y) e altura ≥ ℓ/25 = 14 cm: TB 12M + 5 cm de capa.
        Assert.Equal(new Vector3(0, 1, 0), s.Direction);
        Assert.Equal("TB 12M", s.Product);
        Assert.Equal(0.17, s.TotalHeight!.Value, 9);

        TextField Field(string label) => _s.Vm.Dock.Properties.Fields.OfType<TextField>().Single(f => f.Label == label);
        Assert.Equal("42", Field("Entre-eixo das vigotas").Text);
        Field("Entre-eixo das vigotas").Text = "50";
        Field("Entre-eixo das vigotas").Commit();
        Field("Largura da nervura").Text = "9";
        Field("Largura da nervura").Commit();
        Field("Altura total").Text = "16";
        Field("Altura total").Commit();
        s = _s.Vm.Session.Document.Plates[1].System!;
        Assert.Equal((0.50, 0.09, 0.16), (s.RibSpacing!.Value, s.RibWidth!.Value, s.TotalHeight!.Value));
    }

    // Na mesma casa, vigas e pilares C25 e a ferramenta de laje oferecia C30 sem avisar.
    [Fact]
    public void Slab_tool_offers_the_concrete_the_frame_already_uses()
    {
        var sec = new Section("20x20", 0.04, 1.333e-4, 1.333e-4, 2.25e-4) { Bounds = new(-0.1, 0.1, -0.1, 0.1) };
        _s.Vm.Session.History.Execute(DrawEdits.AddMember(new Vec3(0, 0, 0), new Vec3(0, 0, 2.8), sec, new Material("C25", 28e6, 25, 11.7e6), role: MemberRole.Column));
        _s.Vm.Registry.Run("model.slab");
        Assert.Equal("C25", _s.Vm.Tools.Options.PlateMaterial!.Name);
    }
}
