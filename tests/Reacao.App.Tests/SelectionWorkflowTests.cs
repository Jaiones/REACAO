using Reacao.Core.Model;
using Reacao.App.ViewModels;
using Reacao.App.ViewModels.Panes;
using Reacao.Editor.Editing;
using Reacao.Editor.Scene;
using Xunit;

namespace Reacao.App.Tests;

public sealed class SelectionWorkflowTests : IDisposable
{
    private const double W = 1000, H = 700;
    private readonly Shell _s = new();

    public void Dispose() => _s.Dispose();

    /// <summary>Galpão de exemplo numa elevação do pórtico Y = 0 (colunas, tesoura e nós à vista).</summary>
    private async Task<(ViewDocumentViewModel View, Frame Frame)> Elevation()
    {
        await _s.Vm.OpenExampleAsync();
        _s.Vm.OpenView(ViewKind.Elevation);
        var v = _s.Vm.ActiveView!;
        return (v, v.BuildFrame(W, H));
    }

    private static Vec2 P(ViewDocumentViewModel v, double x, double y, double z) => v.Camera.Project(new Vec3(x, y, z), W, H).Screen;

    private InteractionState I => _s.Vm.Interaction;

    [Fact]
    public async Task Undo_and_redo_bring_back_the_selection_of_that_step()
    {
        await _s.Vm.OpenExampleAsync();
        var (m1, m2) = (_s.Vm.Session.Document.Members.Keys.First(), _s.Vm.Session.Document.Members.Keys.Last());
        I.Selection = SelectionSet.Of(members: [m1, m2]);
        Assert.True(_s.Vm.Registry.Run("edit.delete"));
        Assert.True(I.Selection.IsEmpty);

        // Desfazer o apagar volta as barras e também a seleção delas, pronta para outra ação.
        _s.Vm.Registry.Run("edit.undo");
        Assert.Equal([m1, m2], I.Selection.Members);
        _s.Vm.Registry.Run("edit.redo");
        Assert.True(I.Selection.IsEmpty);
        _s.Vm.Registry.Run("edit.undo");
        Assert.Equal([m1, m2], I.Selection.Members);

        // Outro arquivo começa sem as seleções do anterior.
        await _s.Vm.OpenExampleAsync();
        I.Selection = SelectionSet.Empty;
        _s.Vm.Registry.Run("edit.undo");
        Assert.True(I.Selection.IsEmpty);
    }

    [Fact]
    public async Task Click_selects_and_shift_and_ctrl_add_or_toggle()
    {
        var (v, f) = await Elevation();
        var (a1, b1, m1) = f.MemberAxes[0];
        var (a2, b2, m2) = f.MemberAxes[1];

        v.Click((a1 + b1) * 0.5, f, SelectionModifier.Replace);
        Assert.Equal([m1], I.Selection.Members);
        v.Click((a2 + b2) * 0.5, f, SelectionModifier.Add);
        Assert.Equal(2, I.Selection.Members.Count);
        v.Click((a1 + b1) * 0.5, f, SelectionModifier.Toggle);
        Assert.Equal([m2], I.Selection.Members);

        v.Click(new Vec2(3, 3), f, SelectionModifier.Add); // vazio com Shift: mantém
        Assert.Single(I.Selection.Members);
        v.Click(new Vec2(3, 3), f, SelectionModifier.Replace); // vazio: limpa
        Assert.True(I.Selection.IsEmpty);
    }

    [Fact]
    public async Task Window_and_crossing_from_the_drag_direction()
    {
        var (v, f) = await Elevation();
        // Retângulo em volta da coluna da esquerda (x = 0), do pé até o meio da altura.
        var low = P(v, -0.5, 0, -0.5);
        var high = P(v, 0.5, 0, 3);
        v.BoxSelect(low, high, f, SelectionModifier.Replace); // esquerda → direita: janela
        Assert.Single(I.Selection.Nodes); // só o nó da base fica inteiro dentro
        Assert.Empty(I.Selection.Members);

        v.BoxSelect(high, low, f, SelectionModifier.Replace); // direita → esquerda: cruzada
        Assert.NotEmpty(I.Selection.Members); // a coluna toca o retângulo
    }

    [Fact]
    public async Task Filter_limits_clicks_boxes_hover_and_select_all()
    {
        var (v, f) = await Elevation();
        I.FilterMembers = false;
        Assert.Equal(ElementKinds.Nodes | ElementKinds.Panels | ElementKinds.Plates | ElementKinds.Supports | ElementKinds.Shells | ElementKinds.Loads | ElementKinds.Solids | ElementKinds.Stairs, I.Filter); // panos, lajes, apoios, cascas, cargas, sólidos e escadas ficam no filtro (ADR 0031, 0036; 5.4a)
        var (a, b, _) = f.MemberAxes[0];
        v.PointerMoved((a + b) * 0.5, f);
        Assert.Null(v.Hover);
        v.BoxSelect(new Vec2(0, 0), new Vec2(W, H), f, SelectionModifier.Replace);
        Assert.Empty(I.Selection.Members);
        Assert.NotEmpty(I.Selection.Nodes);

        _s.Vm.Registry.Run("select.all");
        Assert.Equal(28, I.Selection.Count);
        I.FilterMembers = true;
        _s.Vm.Registry.Run("select.all");
        Assert.Equal(28 + 47, I.Selection.Count);
    }

    [Fact]
    public async Task Invert_same_section_escape_and_delete_with_undo()
    {
        await _s.Vm.OpenExampleAsync();
        var doc = _s.Vm.Session.Document;
        var column = doc.Members.Values.First(m => m.Section.Name.StartsWith("W 360", StringComparison.Ordinal));
        I.Selection = SelectionSet.Of(members: [column.Id]);
        Assert.True(_s.Vm.Registry.Get("select.similar").IsEnabled);
        _s.Vm.Registry.Run("select.similar");
        Assert.Equal(8, I.Selection.Members.Count); // oito colunas no galpão
        Assert.Equal("8 elementos selecionados", _s.Vm.Dock.Properties.SelectionTitle);

        _s.Vm.Registry.Run("select.invert");
        Assert.Equal(28 + 47 - 8, I.Selection.Count);

        _s.Vm.Registry.Run("select.clear");
        Assert.True(I.Selection.IsEmpty);
        Assert.False(_s.Vm.Registry.Get("edit.delete").IsEnabled);

        I.Selection = SelectionSet.Of(nodes: [1]);
        Assert.True(_s.Vm.Registry.Get("edit.delete").IsEnabled);
        var members = doc.Members.Count;
        _s.Vm.Registry.Run("edit.delete");
        Assert.False(_s.Vm.Session.Document.Nodes.ContainsKey(1));
        Assert.True(_s.Vm.Session.Document.Members.Count < members);
        Assert.True(I.Selection.IsEmpty);
        Assert.Equal("Desfazer: apagar 1 elemento(s)", _s.Vm.UndoDetail);
        _s.Vm.Registry.Run("edit.undo");
        Assert.Equal(members, _s.Vm.Session.Document.Members.Count);
    }

    [Fact]
    public async Task Selection_drops_elements_that_disappear()
    {
        await _s.Vm.OpenExampleAsync();
        I.Selection = SelectionSet.Of([1, 2], [1]);
        _s.Vm.Session.History.Execute(ModelEdits.DeleteNodes([1]));
        Assert.DoesNotContain(1, I.Selection.Nodes);
        Assert.Contains(2, I.Selection.Nodes);
    }

    [Fact]
    public async Task Properties_show_a_single_member_or_node()
    {
        await _s.Vm.OpenExampleAsync();
        var m = _s.Vm.Session.Document.Members.Values.First();
        I.Selection = SelectionSet.Of(members: [m.Id]);
        var p = _s.Vm.Dock.Properties;
        Assert.True(p.HasSelection);
        Assert.Equal($"Barra {m.Id}", p.SelectionTitle);
        Assert.Contains(p.Fields.OfType<PickerField>(), f => f.Label == "Seção" && f.Value == m.Section.Name);
        Assert.Contains(p.Fields.OfType<ReadOnlyField>(), f => f.Label == "Comprimento" && f.Value.EndsWith(" m", StringComparison.Ordinal));

        I.Selection = SelectionSet.Of(nodes: [1]);
        Assert.Equal("Nó 1", p.SelectionTitle);
        Assert.Contains(p.Fields.OfType<ChoiceField>(), f => f.Label == "Ligação no nó");
    }

    [Fact]
    public async Task Node_tool_places_nodes_on_the_grid_with_undo()
    {
        var (v, f) = await Elevation();
        _s.Vm.Registry.Run("model.node");
        Assert.Equal(ToolMode.Node, I.Tool);
        Assert.True(_s.Vm.ShowCoordinateBox);
        Assert.False(string.IsNullOrEmpty(v.ToolPrompt));

        var before = _s.Vm.Session.Document.Nodes.Count;
        // Perto do ponto (3; 0; 2) da grade do pórtico Y = 0.
        var at = P(v, 3.02, 0, 1.98);
        v.PointerMoved(at, f);
        Assert.Equal(SnapKind.Grid, v.SnapPreview!.Value.Kind);
        v.Click(at, f, SelectionModifier.Replace);

        var doc = _s.Vm.Session.Document;
        Assert.Equal(before + 1, doc.Nodes.Count);
        var node = doc.Nodes.Values.Last();
        Assert.Equal((3.0, 0.0, 2.0), (node.X, node.Y, node.Z));
        Assert.StartsWith($"Nó {node.Id} criado em X 3,00", _s.Vm.Message);

        v.Click(at, f, SelectionModifier.Replace); // no mesmo ponto: não duplica
        Assert.Equal(before + 1, _s.Vm.Session.Document.Nodes.Count);
        Assert.Equal($"Já existe o nó {node.Id} nesse ponto.", _s.Vm.Message);

        _s.Vm.Registry.Run("edit.undo");
        Assert.Equal(before, _s.Vm.Session.Document.Nodes.Count);

        _s.Vm.Registry.Run("select.clear"); // Esc sai da ferramenta
        Assert.Equal(ToolMode.Select, I.Tool);
        Assert.Equal("", v.ToolPrompt);
    }

    [Fact]
    public async Task Typed_coordinates_create_nodes_absolute_relative_and_polar()
    {
        await Elevation(); // pórtico Y = 0: dois valores são X e Z
        _s.Vm.NodeTool();
        var doc0 = _s.Vm.Session.Document.Nodes.Count;

        _s.Vm.CoordinateText = "30; 0; 0";
        _s.Vm.SubmitCoordinates();
        _s.Vm.CoordinateText = "@2; 0";
        _s.Vm.SubmitCoordinates();
        _s.Vm.CoordinateText = "@1,5<90";
        _s.Vm.SubmitCoordinates();

        var nodes = _s.Vm.Session.Document.Nodes.Values.Skip(doc0).ToList();
        Assert.Equal(3, nodes.Count);
        Assert.Equal((30.0, 0.0, 0.0), (nodes[0].X, nodes[0].Y, nodes[0].Z));
        Assert.Equal((32.0, 0.0, 0.0), (nodes[1].X, nodes[1].Y, nodes[1].Z));
        Assert.Equal((32.0, 0.0, 1.5), (nodes[2].X, nodes[2].Y, nodes[2].Z));
        Assert.Equal("", _s.Vm.CoordinateText);

        _s.Vm.CoordinateText = "abc";
        _s.Vm.SubmitCoordinates();
        Assert.Equal("Coordenada inválida: use números, separados por ponto e vírgula.", _s.Vm.Message);
        Assert.Equal("abc", _s.Vm.CoordinateText);
    }

    [Fact]
    public async Task Typed_length_goes_toward_the_cursor_like_the_cype_dimension()
    {
        await Elevation();
        _s.Vm.NodeTool();
        var doc0 = _s.Vm.Session.Document.Nodes.Count;
        _s.Vm.CoordinateText = "30; 0; 0";
        _s.Vm.SubmitCoordinates();

        // Cursor para cima do ponto: "0,859" + Enter põe o nó 0,859 m acima.
        I.CursorPoint = new Reacao.Editor.Scene.Vec3(30, 0, 5);
        _s.Vm.CoordinateText = "0,859";
        Assert.Equal("0,859", I.Typed);
        _s.Vm.SubmitCoordinates();
        var n = _s.Vm.Session.Document.Nodes.Values.Skip(doc0).Last();
        Assert.Equal((30.0, 0.0, 0.859), (n.X, n.Y, Math.Round(n.Z, 9)));
        Assert.Equal("", I.Typed);

        // Só números e separadores vão da vista para a caixa.
        Assert.True(MainWindowViewModel.IsCoordinateText("3", first: true));
        Assert.False(MainWindowViewModel.IsCoordinateText("b", first: true));
        Assert.False(MainWindowViewModel.IsCoordinateText(" ", first: true));
    }

    [Fact]
    public async Task Status_toggles_drive_snap_and_ortho()
    {
        var (v, f) = await Elevation();
        _s.Vm.ToggleStatusCommand.Execute("status.snap");
        Assert.False(I.Snap);
        _s.Vm.ToggleStatusCommand.Execute("status.ortho");
        Assert.True(I.Ortho);
        _s.Vm.ToggleStatusCommand.Execute("status.dynamicInput");
        Assert.True(_s.Vm.ShowCoordinateBox);

        _s.Vm.NodeTool();
        I.LastPoint = new Vec3(0, 0, 0);
        v.PointerMoved(P(v, 2.37, 0, 0.4), f);
        var snap = v.SnapPreview!.Value;
        Assert.Equal(SnapKind.Ortho, snap.Kind);
        Assert.Equal(0, snap.Point.Z, 9);
    }

    [Fact]
    public async Task Node_joint_sets_the_frame_ends_at_the_node_and_views_rename_copy_and_delete_from_the_tree()
    {
        // Tela de 07/12, itens 2 e 5.
        await _s.Vm.OpenExampleAsync();
        var d = _s.Vm.Session.Document;
        var node = d.Members.Values.Where(m => m.Behavior == MemberBehavior.Frame).GroupBy(m => m.End.Id).First(g => g.Count() >= 1).Key;
        _s.Vm.Interaction.Selection = SelectionSet.Of(nodes: [node]);
        var joint = Assert.IsType<ChoiceField>(_s.Vm.Dock.Properties.Fields.Single(f => f.Label == "Ligação no nó"));
        joint.Selected = joint.Items.Single(i => i.Label == "Rotulada");
        foreach (var m in _s.Vm.Session.Document.Members.Values.Where(m => m.Behavior == MemberBehavior.Frame))
        {
            if (m.Start.Id == node)
                Assert.Equal(EndConnection.Pinned, m.ConnectionAtStart);
            if (m.End.Id == node)
                Assert.Equal(EndConnection.Pinned, m.ConnectionAtEnd);
        }

        _s.Vm.Registry.Run("edit.undo");

        // Vista guardada: renomear, copiar e apagar pela lista do Projeto.
        _s.Vm.Session.History.Execute(Reacao.Editor.Editing.ViewEdits.Save(new Reacao.Core.Model.ModelView("Corte A", Reacao.Core.Model.ModelViewKind.Plan, Plane: 0)));
        var pane = _s.Vm.Dock.Project;
        var item = new ProjectItemViewModel("Corte A", "cut", "", key: ProjectPaneViewModel.SavedViewPrefix + "Corte A");
        Assert.True(item.IsSavedView);
        pane.StartRenameCommand.Execute(item);
        Assert.True(item.IsRenaming);
        item.RenameText = "Corte B";
        pane.CommitRenameCommand.Execute(item);
        Assert.False(item.IsRenaming);
        Assert.Equal(["Corte B"], _s.Vm.Session.Document.Views.Select(v => v.Name));
        pane.CopySavedViewCommand.Execute(new ProjectItemViewModel("Corte B", "cut", "", key: ProjectPaneViewModel.SavedViewPrefix + "Corte B"));
        Assert.Equal(2, _s.Vm.Session.Document.Views.Count);
        pane.DeleteSavedViewCommand.Execute(new ProjectItemViewModel("Corte B", "cut", "", key: ProjectPaneViewModel.SavedViewPrefix + "Corte B"));
        Assert.Single(_s.Vm.Session.Document.Views);

        // Explicação de como a barra trabalha aplica à seleção.
        var ids = _s.Vm.Session.Document.Members.Keys.Take(2).ToList();
        _s.Vm.Interaction.Selection = SelectionSet.Of(members: ids);
        _s.Vm.Dock.Properties.ShowBehaviorHelpCommand.Execute(null);
        var help = _s.Vm.BehaviorHelp!;
        Assert.Equal(4, help.Cards.Count);
        help.ApplyCommand.Execute(help.Cards.Single(c => c.Kind == Reacao.Editor.Editing.MemberKind.Strut));
        Assert.All(ids, id => Assert.Equal(AxialLimit.CompressionOnly, _s.Vm.Session.Document.Members[id].AxialLimit));
    }
}
