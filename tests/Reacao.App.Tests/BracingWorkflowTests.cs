using Reacao.Catalogs;
using Reacao.App.ViewModels;
using Reacao.Core.Model;
using Reacao.Editor.Editing;
using Reacao.Editor.Results;
using Reacao.Editor.Scene;
using Xunit;

namespace Reacao.App.Tests;

/// <summary>Contraventamento (lote C da segunda avaliação de 05/12, ADR 0037).</summary>
public sealed class BracingWorkflowTests : IDisposable
{
    private readonly Shell _s = new();

    public void Dispose() => _s.Dispose();

    [Fact]
    public async Task With_tension_only_ties_each_combination_is_one_case_and_lone_cases_are_notes()
    {
        // As diagonais do exemplo viram tirantes. Com vento a 90° (longitudinal), em cada X uma diagonal trabalha
        // tracionada e a outra fica frouxa. Sob só gravidade as duas afrouxam e a direção longitudinal fica sem
        // carga: desde a issue #102 o motor resolve esse caso (deslocamento nulo nela), sem observação na tela.
        await _s.Vm.OpenExampleAsync();
        var ties = _s.Vm.Session.Document.Members.Values.Where(m => m.Behavior == MemberBehavior.Truss).Select(m => m.Id).ToList();
        Assert.Equal(8, ties.Count);
        _s.Vm.Session.History.Execute(MemberKinds.Set(ties, MemberKind.Bracing));

        // Os X do exemplo estão em quadros fechados (pilares, viga de beiral e apoios) e completos.
        _s.Vm.Registry.Run("analysis.verify");
        // O único aviso é o da sobrecarga do exemplo sem classe de ψ (CLASSE_PADRAO), que não é do contraventamento.
        Assert.DoesNotContain(_s.Vm.Dock.Messages!.Rows, r => r.IsWarning && !r.Text.StartsWith("Caso(s) sem classe própria", StringComparison.Ordinal));
        _s.Vm.Session.History.Execute(ModelEdits.DeleteMembers([ties[0]]));
        _s.Vm.Registry.Run("analysis.verify");
        Assert.Contains(_s.Vm.Dock.Messages!.Rows, r => r.IsWarning && r.Text.StartsWith("1 tirante(s) sem a outra diagonal do X", StringComparison.Ordinal));
        _s.Vm.Registry.Run("edit.undo");

        _s.Vm.RunAnalysisNow();
        var r = _s.Vm.LastResults;
        Assert.DoesNotContain(r.Messages, m => m.Code == "COMBINACAO_APROXIMADA");
        Assert.DoesNotContain(r.Messages, m => m.Code == "CASO_ISOLADO_SEM_SOLUCAO");

        var state = r.States.Single(s => s.Name.StartsWith("ELU 03", StringComparison.Ordinal));
        var d = _s.Vm.Session.Document;
        var n = ties.Select(id => ResultSampler.ForcesAt(state, id, d.Members[id].Length / 2)!.Value.Max.N).ToList();
        Assert.All(n, v => Assert.True(v >= -1e-6, $"diagonal comprimida: {v}"));
        Assert.Equal(4, n.Count(v => v > 0.1));
    }

    [Fact]
    public async Task Member_tool_with_tie_type_draws_tension_only_ties_and_verify_reviews_the_x()
    {
        // Avaliação de 06/12, item 4: sem comando próprio; lança com Barra escolhendo o tipo.
        await _s.Vm.OpenExampleAsync();
        var before = _s.Vm.Session.Document.Members.Count;
        _s.Vm.Registry.Run("model.member");
        var o = _s.Vm.Tools.Options;
        o.Chain = false;
        o.PickRoleCommand.Execute(o.RoleTiles.Single(t => (MemberRole)t.Value == MemberRole.Tie));
        Assert.Equal(MemberKind.Bracing, o.MemberKind!.Value);
        var plane = WorkPlane.Horizontal(0);

        // Uma só diagonal no vão do meio da parede x = 0 (y de 6 a 12): o Verificar acusa o X incompleto.
        _s.Vm.Tools.Point(new Vec3(0, 6, 0), plane);
        _s.Vm.Tools.Point(new Vec3(0, 12, 6), plane);
        var d = _s.Vm.Session.Document;
        var tie = d.Members[d.Members.Keys.Max()];
        Assert.Equal(before + 1, d.Members.Count);
        Assert.Equal(MemberRole.Tie, tie.Design!.Role);
        Assert.Equal(MemberKind.Bracing, MemberKinds.KindOf(tie));
        _s.Vm.Registry.Run("analysis.verify");
        Assert.Contains(_s.Vm.Dock.Messages!.Rows, r => r.IsWarning && r.Text.StartsWith("1 tirante(s) sem a outra diagonal do X", StringComparison.Ordinal));

        // A outra diagonal fecha o X.
        _s.Vm.Tools.Point(new Vec3(0, 12, 0), plane);
        _s.Vm.Tools.Point(new Vec3(0, 6, 6), plane);
        _s.Vm.Registry.Run("analysis.verify");
        Assert.DoesNotContain(_s.Vm.Dock.Messages!.Rows, r => r.IsWarning && r.Text.Contains("tirante", StringComparison.Ordinal));
    }

    [Fact]
    public async Task Member_tool_offers_every_steel_grade_and_any_catalog_profile_and_nodes_at_crossings()
    {
        // Tela de 06/12: escolher qualquer aço e qualquer perfil ao lançar; nó automático no cruzamento.
        var dialogs = new FakeDialogs();
        _s.Vm.Dialogs = dialogs;
        await _s.Vm.OpenExampleAsync();
        _s.Vm.Registry.Run("model.member");
        var o = _s.Vm.Tools.Options;
        Assert.Contains(o.Materials, m => m.Name == "MR250");
        Assert.Contains(o.Materials, m => m.Name == "ASTM A992");

        var tube = Reacao.Catalogs.Profiles.ProfileCatalogs.ArcelorMittalTubesAndColdFormed.Profiles.First().ToCoreSection();
        dialogs.Sections.Enqueue(tube);
        await _s.Vm.Dock.Properties.PickToolSectionCommand.ExecuteAsync(null);
        Assert.Equal(tube.Name, o.Section!.Name);
        Assert.Contains(o.Sections, x => x.Name == tube.Name);

        // Barra no meio do pórtico y = 6 cruzando a viga de beiral: com o botão ligado, nó e as duas divididas.
        o.Chain = false;
        var plane = WorkPlane.Horizontal(0);
        var before = _s.Vm.Session.Document.Members.Count;
        _s.Vm.StatusBar.Toggles.Single(t => t.Key == "status.crossNodes").IsOn = false;
        _s.Vm.Tools.Point(new Vec3(-2, 3, 6), plane);
        _s.Vm.Tools.Point(new Vec3(2, 3, 6), plane);
        Assert.Equal(before + 1, _s.Vm.Session.Document.Members.Count);
        _s.Vm.Registry.Run("edit.undo");

        _s.Vm.StatusBar.Toggles.Single(t => t.Key == "status.crossNodes").IsOn = true;
        _s.Vm.Tools.Point(new Vec3(-2, 3, 6), plane);
        _s.Vm.Tools.Point(new Vec3(2, 3, 6), plane);
        Assert.Equal(before + 3, _s.Vm.Session.Document.Members.Count); // a nova em 2 e a viga em 2
        Assert.Contains(_s.Vm.Session.Document.Nodes.Values, n => n.X == 0 && n.Y == 3 && n.Z == 6);
        _s.Vm.Registry.Run("edit.undo");
        Assert.Equal(before, _s.Vm.Session.Document.Members.Count);
    }
}
