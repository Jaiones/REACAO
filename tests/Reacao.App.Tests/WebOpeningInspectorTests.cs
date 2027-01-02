using Reacao.App.ViewModels.Panes;
using Reacao.Codes.Design;
using Reacao.Core.Model;
using Reacao.Editor.Editing;
using Xunit;

namespace Reacao.App.Tests;

// Furos na alma pelo inspetor da barra (formato 47, ADR 0271): a tela grava o registro, a conferência das medidas é a dele
// (MemberWebOpening.Problem) e a verificação do aço confere o furo (NBR 8800, Anexo F). Sem conta nova aqui.
public sealed class WebOpeningInspectorTests : IDisposable
{
    private readonly Shell _s = new();

    public void Dispose() => _s.Dispose();

    private IEnumerable<InspectorField> Fields => _s.Vm.Dock.Properties.Fields;

    private TextField Text(string label) => Fields.OfType<TextField>().Single(f => f.Label == label);

    [Fact]
    public async Task Beam_gets_a_round_then_rectangular_web_opening_and_the_steel_check_covers_it()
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
        dia.Text = "100";
        dia.Commit();
        Assert.Equal("", dia.Error);
        Assert.Equal((0.10, 0.10), (_s.Vm.Session.Document.Members[beam.Id].WebOpenings[0].Width, _s.Vm.Session.Document.Members[beam.Id].WebOpenings[0].Height));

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
        Assert.DoesNotContain(row.Result.Notes, n => n.Id == PendingChecks.WebOpeningsNote);
        var bare = row.Result.Checks.Single(k => k.Id == "FURO.nbr8800").Utilization;

        // Reforço dos dois lados: entra no registro e alivia o furo.
        var bars = Fields.OfType<ChoiceField>().Single(f => f.Label == "Barras de reforço");
        bars.Selected = bars.Items.Single(i => i.Label == "Dos dois lados da alma");
        var thickness = Text("Espessura da barra");
        thickness.Text = "6";
        thickness.Commit();
        Assert.Equal(new WebOpeningReinforcement(0.05, 0.006, 0.15, true), _s.Vm.Session.Document.Members[beam.Id].WebOpenings[0].Reinforcement);
        await _s.Vm.RunAnalysisAsync();
        await _s.Vm.OpenMemberChecksAsync();
        Assert.True(_s.Vm.MemberChecks!.Rows.Single(r => r.Member == beam.Id).Result.Checks.Single(k => k.Id == "FURO.nbr8800").Utilization < bare);

        Fields.OfType<ActionField>().Single(f => f.Action == "Tirar").RunCommand.Execute(null);
        Assert.Empty(_s.Vm.Session.Document.Members[beam.Id].WebOpenings);
        _s.Vm.Registry.Run("edit.undo");
        Assert.Single(_s.Vm.Session.Document.Members[beam.Id].WebOpenings);
    }
}

// Furo na alma da viga de concreto (verificação pela NBR 6118, 13.2.5.1, no #1234): lançar em várias vigas de uma vez pelo
// inspetor, ver o aviso de que a verificação do concreto confere, e o furo de h/3 no meio do vão sair dispensado.
public sealed class ConcreteWebOpeningTests : IDisposable
{
    private readonly Shell _s = new();

    public void Dispose() => _s.Dispose();

    private IEnumerable<InspectorField> Fields => _s.Vm.Dock.Properties.Fields;

    [Fact]
    public async Task Openings_go_into_several_concrete_beams_at_once_and_the_concrete_check_covers_them()
    {
        var vm = _s.Vm;
        vm.Registry.Run("file.new");
        var p = vm.Assistant.Submit("teste", "dois pórticos", [
            new Reacao.Editor.Assistant.AddMemberOp(0, 0, 0, 0, 0, 3, "Ret 20x30", "C25", Funcao: "pilar"),
            new Reacao.Editor.Assistant.AddMemberOp(5, 0, 0, 5, 0, 3, "Ret 20x30", "C25", Funcao: "pilar"),
            new Reacao.Editor.Assistant.AddMemberOp(10, 0, 0, 10, 0, 3, "Ret 20x30", "C25", Funcao: "pilar"),
            new Reacao.Editor.Assistant.AddMemberOp(0, 0, 3, 5, 0, 3, "Ret 15x45", "C25", Funcao: "viga"),
            new Reacao.Editor.Assistant.AddMemberOp(5, 0, 3, 10, 0, 3, "Ret 15x45", "C25", Funcao: "viga"),
            new Reacao.Editor.Assistant.SetSupportOp([[0, 0, 0], [5, 0, 0], [10, 0, 0]], "engaste"),
        ]);
        Assert.True(vm.Assistant.Approve(p.Id, [0, 1, 2, 3, 4, 5]));
        var d = vm.Session.Document;
        var beams = d.Members.Values.Where(m => m.Start.Z == m.End.Z).Select(m => m.Id).ToList();
        Assert.Equal(2, beams.Count);

        vm.Interaction.Selection = SelectionSet.Of(members: beams);
        Fields.OfType<ActionField>().Single(f => f.Action == "Acrescentar furo").RunCommand.Execute(null);
        foreach (var id in beams)
        {
            // h = 45 cm: furo de 12 cm (mín(12 cm; h/3), condição b da 13.2.5.1), no meio do vão de 5 m, no eixo da seção.
            var o = Assert.Single(vm.Session.Document.Members[id].WebOpenings);
            Assert.Equal((2.5, 0.12, WebOpeningShape.Circle, 0.0), (o.Position, o.Width, o.Shape, o.Offset));
        }

        vm.Registry.Run("edit.undo"); // um passo só para as duas
        Assert.All(beams, id => Assert.Empty(vm.Session.Document.Members[id].WebOpenings));
        vm.Registry.Run("edit.redo");

        vm.Interaction.Selection = SelectionSet.Of(members: [beams[0]]);
        Assert.Contains(Fields, f => f is ReadOnlyField r && r.Value.Contains("13.2.5.1", StringComparison.Ordinal));

        var perm = vm.Session.Document.LoadCases.First(c => c.Nature == LoadNature.Permanent).Name;
        var loads = vm.Assistant.Submit("teste", "carga", [new Reacao.Editor.Assistant.AddMemberLoadOp(perm, beams, -10)]);
        Assert.True(vm.Assistant.Approve(loads.Id, [0]));
        await vm.RunAnalysisAsync();
        Assert.True(vm.HasResults, vm.Message);
        Assert.True(vm.Registry.Run("design.concrete"));
        await vm.LastOperation;
        var row = vm.ConcreteChecks!.Rows.Single(r => r.Member == beams[0]);
        // O furo no eixo cumpre a distância à face (16,5 cm ≥ 5 cm) e a medida (b), mas não está na zona tracionada (a): os banzos
        // são verificados e as barras deles saem no detalhamento.
        Assert.Contains(row.Result.Checks, c => c.Id == "FURO_BANZOS.nbr6118" && c.Ok);
        Assert.Contains(row.Result.Notes, n => n.Id == "FURO_FLECHA");
        Assert.DoesNotContain(row.Result.Checks, c => c.Id == "FURO.nbr6118" && !c.Ok);
    }
}
