using Reacao.App.ViewModels.Panes;
using Reacao.Catalogs;
using Reacao.Catalogs.Materials;
using Reacao.Core.Model;
using Reacao.Editor.Editing;
using Reacao.Editor.Scene;
using Xunit;

namespace Reacao.App.Tests;

// Laje protendida montada só pela tela: tipo "Protendida" no inspetor, cabos lançados pelo botão (TendonEdits, conferido
// em forma fechada no Editor), caso criado e cálculo com o cabo dentro (sem o aviso "o cabo ficou fora do cálculo").
public sealed class TendonInspectorTests : IDisposable
{
    private readonly Shell _s = new();

    public void Dispose() => _s.Dispose();

    private IEnumerable<InspectorField> Fields => _s.Vm.Dock.Properties.Fields;

    [Fact]
    public void Post_tensioned_slab_gets_tendons_from_the_inspector_and_analyses()
    {
        _s.Vm.Registry.Run("file.new");
        var c30 = Concrete.FromFck(30).ToCoreMaterial();
        Assert.True(_s.Vm.Session.History.Execute(GeneratorEdits.SpaceFrame(new Vec3(0, 0, 0), [6, 6], [6], [3],
            new Reacao.Catalogs.Sections.RectangleSection(0.30, 0.30).ToCoreSection(), new Reacao.Catalogs.Sections.RectangleSection(0.20, 0.40).ToCoreSection(),
            c30, SupportType.Fixed, loadPanels: false)));
        Assert.True(_s.Vm.Session.History.Execute(PlateEdits.AddPlate([new(0, 0, 3), new(12, 0, 3), new(12, 6, 3), new(0, 6, 3)], new PlateSpec(0.20, c30, 1.0))));
        var plate = _s.Vm.Session.Document.Plates.Keys.Single();
        _s.Vm.Interaction.Selection = SelectionSet.Of(plates: [plate]);
        var type = Fields.OfType<ChoiceField>().Single(f => f.Label == "Tipo de laje");
        type.Selected = type.Items.Single(i => i.Label == "Protendida (cabos)");
        Assert.Equal(SlabType.PostTensioned, _s.Vm.Session.Document.Plates[plate].System!.Type);

        var spacing = Fields.OfType<TextField>().Single(f => f.Label == "Espaçamento entre cabos");
        spacing.Text = "2";
        spacing.Commit();
        Assert.Equal("", spacing.Error);
        var force = Fields.OfType<TextField>().Single(f => f.Label == "Força no macaco por cabo");
        force.Text = "abc";
        force.Commit();
        Assert.NotEqual("", force.Error);
        Fields.OfType<ActionField>().Single(f => f.Label == "Lançar cabos").RunCommand.Execute(null);

        var tendons = _s.Vm.Session.Document.Plates[plate].Tendons!;
        Assert.Equal(3, tendons.Count); // y = 1, 3 e 5
        Assert.All(tendons, t => Assert.Equal(150, t.JackingForce));
        Assert.Equal("3", Fields.OfType<ReadOnlyField>().Single(f => f.Label == "Cabos na laje").Value);
        Assert.Single(_s.Vm.Session.Document.LoadCases, c => c.Name == "Protensão");

        _s.Vm.RunAnalysisNow();
        var set = _s.Vm.ResultsView.Set;
        Assert.True(set.HasResults);
        Assert.DoesNotContain(set.Messages, m => m.Text.Contains("cabo", StringComparison.OrdinalIgnoreCase));

        _s.Vm.Registry.Run("edit.undo");
        Assert.Null(_s.Vm.Session.Document.Plates[plate].Tendons);
        Assert.DoesNotContain(_s.Vm.Session.Document.LoadCases, c => c.Name == "Protensão");
    }
}
