using Reacao.App.ViewModels;
using Reacao.App.ViewModels.Panes;
using Reacao.Core.Model;
using Reacao.Editor.Editing;
using Reacao.Editor.Results;
using Reacao.Editor.Scene;
using Xunit;

namespace Reacao.App.Tests;

/// <summary>Itens 1, 2 e 5 da avaliação de 03/12 (ADR 0027): tipo de barra, materiais do modelo e a varredura do Verificar.</summary>
public sealed class MembersMaterialsScanTests : IDisposable
{
    private readonly Shell _s = new();

    public void Dispose() => _s.Dispose();

    private List<int> Diagonals() =>
        _s.Vm.Session.Document.Members.Values.Where(m => m.Behavior == MemberBehavior.Truss).Select(m => m.Id).ToList();

    [Fact]
    public async Task Bracing_from_the_inspector_the_tool_and_the_project_pane()
    {
        await _s.Vm.OpenExampleAsync();
        var d = _s.Vm.Session.Document;
        var ids = d.Members.Keys.Take(2).ToList();

        // Inspetor: "Como trabalha" > contraventamento (só tração) grava no núcleo e desfaz.
        _s.Vm.Interaction.Selection = SelectionSet.Of(members: ids);
        var axial = Assert.IsType<ChoiceField>(_s.Vm.Dock.Properties.Fields.Single(f => f.Label == "Como trabalha"));
        Assert.Equal(MemberKind.Frame, axial.Selected!.Value);
        axial.Selected = axial.Items.Single(i => Equals(i.Value, MemberKind.Bracing));
        Assert.All(ids, id => Assert.Equal(AxialLimit.TensionOnly, _s.Vm.Session.Document.Members[id].AxialLimit));
        Assert.Equal(AxialLimit.TensionOnly, Reacao.Editor.Document.ModelBridge.ToModel(_s.Vm.Session.Document).Members.First(m => m.Id == ids[0]).AxialLimit);
        _s.Vm.Registry.Run("edit.undo");
        Assert.All(ids, id => Assert.Equal(AxialLimit.None, _s.Vm.Session.Document.Members[id].AxialLimit));

        // Tipo pronto: contraventamento = treliça só tração, num passo só.
        _s.Vm.Session.History.Execute(MemberKinds.Set(ids, MemberKind.Bracing));
        Assert.All(ids, id => Assert.Equal(MemberKind.Bracing, MemberKinds.KindOf(_s.Vm.Session.Document.Members[id])));
        _s.Vm.Registry.Run("edit.undo");
        Assert.All(ids, id => Assert.Equal(MemberKind.Frame, MemberKinds.KindOf(_s.Vm.Session.Document.Members[id])));

        // Ferramenta Barra com o tipo escolhido.
        _s.Vm.Registry.Run("model.member");
        var options = _s.Vm.Tools.Options;
        Assert.Equal(MemberKind.Frame, options.MemberKind!.Value);
        options.MemberKind = options.MemberKindChoices.Single(c => c.Value == MemberKind.Bracing);
        var plane = WorkPlane.Horizontal(0);
        var tools = _s.Vm.Tools;
        tools.Point(new Vec3(100, 100, 0), plane);
        tools.Point(new Vec3(104, 103, 0), plane);
        var created = _s.Vm.Session.Document.Members.Values.MaxBy(m => m.Id)!;
        Assert.Equal((MemberBehavior.Truss, AxialLimit.TensionOnly), (created.Behavior, created.AxialLimit));

        // Painel Projeto: barras por tipo, com o grupo Contraventamento.
        var pane = _s.Vm.Dock.Project;
        pane.Toggle(pane.Sections.SelectMany(x => x.Items).First(i => i.Group == "members"));
        var row = pane.Sections.SelectMany(x => x.Items).Single(i => i.Key == "select:kind:Bracing");
        Assert.Equal("Contraventamento (só tração)", row.Label);
        Assert.Equal("9", row.Count); // as 8 diagonais de tirante do exemplo e a nova
        _s.Vm.ActivateProjectItem(row.Key);
        Assert.Contains(created.Id, _s.Vm.Interaction.Selection.Members);
        Assert.Equal(9, _s.Vm.Interaction.Selection.Members.Count);
    }

    [Fact]
    public async Task Model_materials_page_sets_the_type_with_undo_and_no_duplicate_list()
    {
        await _s.Vm.OpenExampleAsync();
        _s.Vm.Registry.Run("model.material");
        var c = _s.Vm.Criteria!;
        Assert.Equal(_s.Vm.Session.Document.MaterialsInUse.Count, c.ModelMaterials.Count);
        var row = c.ModelMaterials.First(r => r.Name == "ASTM A36");
        Assert.Equal(MaterialKind.Unspecified, row.Kind!.Value);
        Assert.Equal("sugestão: Aço", row.Suggestion);
        var users = _s.Vm.Session.Document.Members.Values.Count(m => m.Material.Name == "ASTM A36");

        row.Kind = row.Kinds.Single(k => k.Value == MaterialKind.Steel);
        Assert.Equal(users, _s.Vm.Session.Document.Members.Values.Count(m => m.Material.Name == "ASTM A36" && m.Material.Kind == MaterialKind.Steel));
        Assert.Equal(MaterialKind.Steel, c.ModelMaterials.First(r => r.Name == "ASTM A36").Kind!.Value);
        _s.Vm.Registry.Run("edit.undo");
        Assert.All(_s.Vm.Session.Document.MaterialsInUse, m => Assert.Equal(MaterialKind.Unspecified, m.Kind));
    }

    [Fact]
    public async Task Model_materials_page_sets_the_strengths_of_formats_37_and_48_with_undo()
    {
        await _s.Vm.OpenExampleAsync();
        _s.Vm.Registry.Run("model.material");
        var c = _s.Vm.Criteria!;
        var row = c.ModelMaterials.First(r => r.Name == "ASTM A36");
        Assert.False(row.HasGrade); // aço pelo nome: "fy; fu"
        row.Strength = "250; 200"; // fu abaixo de fy não grava
        Assert.NotEqual("", row.StrengthError);
        Assert.All(_s.Vm.Session.Document.MaterialsInUse, m => Assert.Null(m.Fy));

        row.Strength = "345; 450";
        var a36 = _s.Vm.Session.Document.Members.Values.Select(m => m.Material).Where(m => m.Name == "ASTM A36").Distinct().Single();
        Assert.Equal((345000.0, 450000.0), (a36.Fy!.Value, a36.Fu!.Value));
        Assert.Equal("345; 450", c.ModelMaterials.First(r => r.Name == "ASTM A36").Strength);
        _s.Vm.Registry.Run("edit.undo");
        Assert.All(_s.Vm.Session.Document.MaterialsInUse, m => Assert.Null(m.Fy));
    }

    [Fact]
    public async Task Verify_lists_what_was_checked_with_ok_rows_and_notes()
    {
        await _s.Vm.OpenExampleAsync();
        _s.Vm.Registry.Run("analysis.verify");
        var rows = _s.Vm.Dock.Messages!.Rows;
        Assert.Equal(ModelScan.Checks.Count - 1, rows.Count(r => r.IsOk)); // a do modelo plano não vale no 3D
        Assert.Contains(rows, r => r.IsOk && r.Text == "Nós coincidentes (28)"); // título da lista oficial do Motor (#70)
        Assert.Contains(rows, r => r.IsNote && r.Text.Contains("está sem tipo", StringComparison.Ordinal));
        Assert.Contains(rows, r => r.IsNote && r.Text.StartsWith("Mecanismos", StringComparison.Ordinal));

        // Com um problema: o grupo sai da lista de ✓ e o problema aparece com os elementos.
        var d = _s.Vm.Session.Document;
        _s.Vm.Session.History.Execute(ModelEdits.AddNode(500, 500, 500));
        _s.Vm.Session.History.Execute(MemberKinds.Set([d.Members.Keys.First()], MemberKind.Bracing));
        _s.Vm.Registry.Run("analysis.verify");
        Assert.DoesNotContain(rows, r => r.IsOk && r.Text.StartsWith("Nós sem elemento", StringComparison.Ordinal));
        Assert.Contains(rows, r => (r.IsWarning || r.IsError) && r.HasEntities);
        Assert.Contains(rows, r => r.IsNote && r.Text.StartsWith("9 barra(s) só tração", StringComparison.Ordinal));
        Assert.Contains("ok", _s.Vm.Message);
    }

    // Teste de usuário novo (22/12): sem casos de carga, Verificar dizia "sem problemas" e o cálculo recusava em seguida.
    [Fact]
    public void Verify_flags_a_model_without_load_cases_before_the_run_does()
    {
        _s.Vm.Registry.Run("file.new");
        while (_s.Vm.Session.Document.LoadCases.Count > 0)
            _s.Vm.Session.History.Execute(PropertyEdits.DeleteLoadCase(_s.Vm.Session.Document.LoadCases[0].Key));
        _s.Vm.Registry.Run("analysis.verify");
        Assert.Contains(_s.Vm.Dock.Messages!.Rows, r => r.IsError && r.Text == _s.L["messages.noCases"]);
        Assert.DoesNotContain("sem problemas", _s.Vm.Message, StringComparison.Ordinal);
    }
}
