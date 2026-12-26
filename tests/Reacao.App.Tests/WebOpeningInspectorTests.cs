using Reacao.App.ViewModels.Panes;
using Reacao.Codes.Design;
using Reacao.Core.Model;
using Reacao.Editor.Editing;
using Xunit;

namespace Reacao.App.Tests;

// Furos na alma pelo inspetor da barra (formato 47, ADR 0271): a tela grava o registro, a conferência das medidas é a dele
// (MemberWebOpening.Problem) e a verificação marca a barra como pendente. Sem conta nova aqui.
public sealed class WebOpeningInspectorTests : IDisposable
{
    private readonly Shell _s = new();

    public void Dispose() => _s.Dispose();

    private IEnumerable<InspectorField> Fields => _s.Vm.Dock.Properties.Fields;

    private TextField Text(string label) => Fields.OfType<TextField>().Single(f => f.Label == label);

    [Fact]
    public async Task Beam_gets_a_round_then_rectangular_web_opening_and_the_check_flags_it()
    {
        _s.Vm.Registry.Run("file.new");
        _s.Vm.Registry.Run("model.generators");
        var g = _s.Vm.Generators!;
        g.SpansText = "6";
        g.HeightsText = "3";
        Assert.True(g.Generate(), g.Summary);
        var d = _s.Vm.Session.Document;
        var beam = d.Members.Values.Single(m => Math.Abs(m.Start.Z - m.End.Z) < 1e-9);
        _s.Vm.Interaction.Selection = SelectionSet.Of(members: [beam.Id]);
        Assert.Contains(Fields, f => f.Label == "Furos na alma (0)");

        Fields.OfType<ActionField>().Single(f => f.Action == "Acrescentar furo").RunCommand.Execute(null);
        var o = Assert.Single(_s.Vm.Session.Document.Members[beam.Id].WebOpenings);
        Assert.Equal((3.0, WebOpeningShape.Circle, 0.0), (o.Position, o.Shape, o.Offset));
        Assert.Contains(Fields, f => f.Label == "Furos na alma (1)");

        var dia = Text("Diâmetro");
        dia.Text = "150";
        dia.Commit();
        Assert.Equal("", dia.Error);
        Assert.Equal((0.15, 0.15), (_s.Vm.Session.Document.Members[beam.Id].WebOpenings[0].Width, _s.Vm.Session.Document.Members[beam.Id].WebOpenings[0].Height));

        var shape = Fields.OfType<ChoiceField>().Single(f => f.Label == "Forma");
        shape.Selected = shape.Items.Single(i => i.Label == "Retangular");
        Assert.Equal(WebOpeningShape.Rectangle, _s.Vm.Session.Document.Members[beam.Id].WebOpenings[0].Shape);
        var height = Text("Altura");
        height.Text = "5000"; // mais alto que a seção: a conferência do registro recusa
        height.Commit();
        Assert.Contains("mais alto que a seção", height.Error, StringComparison.Ordinal);
        var pos = Text("Posição do centro (do início)");
        pos.Text = "7";
        pos.Commit();
        Assert.Contains("sai da barra", pos.Error, StringComparison.Ordinal);

        await _s.Vm.RunAnalysisAsync();
        await _s.Vm.OpenMemberChecksAsync();
        var row = _s.Vm.MemberChecks!.Rows.Single(r => r.Member == beam.Id);
        Assert.Contains(row.Result.Notes, n => n.Id == PendingChecks.WebOpeningsNote);

        Fields.OfType<ActionField>().Single(f => f.Action == "Tirar").RunCommand.Execute(null);
        Assert.Empty(_s.Vm.Session.Document.Members[beam.Id].WebOpenings);
        _s.Vm.Registry.Run("edit.undo");
        Assert.Single(_s.Vm.Session.Document.Members[beam.Id].WebOpenings);
    }
}
