using Reacao.App.ViewModels.Panes;
using Reacao.Core.IO;
using Reacao.Core.Model;
using Reacao.Editor.Editing;
using Xunit;

namespace Reacao.App.Tests;

// Vigota biapoiada (formato 54, ADR 00200) no inspetor da laje: a laje nova de treliçada nasce biapoiada (escolha do
// coordenador, 26/12); a contínua mostra o aviso da armadura negativa no apoio; mudar outro campo não troca o apoio.
public sealed class PinnedJoistScreenTests : IDisposable
{
    private readonly Shell _s = new();

    public void Dispose() => _s.Dispose();

    [Fact]
    public void Lattice_slab_is_born_pinned_and_continuous_warns()
    {
        var c30 = new Material("C30", 26_838_405, 25, 26_838_405 / 2.4) { Kind = MaterialKind.CastInPlaceConcrete };
        var m = new StructuralModel();
        m.SetPlate(new Plate(1, [new Vector3(0, 0, 3), new Vector3(4, 0, 3), new Vector3(4, 5, 3), new Vector3(0, 5, 3)], 0.12, c30, 0.5));
        var vm = _s.Vm;
        vm.Session.OpenJson(ModelFile.ToJson(m));
        vm.Interaction.Selection = SelectionSet.Of(plates: [1]);
        ChoiceField Choice(string key) => vm.Dock.Properties.Fields.OfType<ChoiceField>().Single(f => f.Label == _s.L[key]);
        bool Hint() => vm.Dock.Properties.Fields.OfType<ReadOnlyField>().Any(f => f.Value == _s.L["plate.ribSupport.continuousHint"]);

        var type = Choice("plate.slabType");
        type.Selected = type.Items.Single(i => i.Label == _s.L["plate.slabType.Lattice"]);
        Assert.True(vm.Session.Document.Plates[1].System!.PinnedRibs);
        Assert.Equal(_s.L["plate.ribSupport.pinned"], Choice("plate.ribSupport").Selected!.Label);
        Assert.False(Hint());

        var support = Choice("plate.ribSupport");
        support.Selected = support.Items.Single(i => i.Label == _s.L["plate.ribSupport.continuous"]);
        Assert.False(vm.Session.Document.Plates[1].System!.PinnedRibs);
        Assert.True(Hint());

        var direction = Choice("plate.slabDirection");
        direction.Selected = direction.Items.Single(i => i.Label == _s.L["plate.slabDirection.y"]);
        Assert.False(vm.Session.Document.Plates[1].System!.PinnedRibs); // a contínua fica contínua

        vm.Session.History.Undo();
        vm.Session.History.Undo();
        Assert.True(vm.Session.Document.Plates[1].System!.PinnedRibs);
    }
}
