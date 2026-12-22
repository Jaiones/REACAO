using Reacao.App.ViewModels;
using Reacao.App.ViewModels.Panes;
using Reacao.Core.Model;
using Reacao.Editor.Editing;
using Reacao.Editor.Scene;
using Xunit;

namespace Reacao.App.Tests;

public sealed class ToolWorkflowTests : IDisposable
{
    private readonly Shell _s = new();

    public void Dispose() => _s.Dispose();

    private InteractionState I => _s.Vm.Interaction;

    private ToolRunner T => _s.Vm.Tools;

    private void Type(string text)
    {
        _s.Vm.CoordinateText = text;
        _s.Vm.SubmitCoordinates();
    }

    private static readonly WorkPlane Front = WorkPlane.FrontAt(0);

    [Fact]
    public void Members_are_drawn_chained_from_typed_points()
    {
        _s.Vm.Registry.Run("model.member");
        Assert.Equal(ToolMode.Member, I.Tool);
        Assert.Equal("Barra: clique no primeiro ponto ou digite as coordenadas · Esc sai", I.Prompt);
        Assert.True(_s.Vm.Dock.Properties.IsMemberTool);
        Assert.NotNull(T.Options.Section); // perfis comuns do catálogo num projeto vazio
        Assert.Equal("ASTM A572 Grau 50", T.Options.Material!.Name);

        Type("0; 0; 0");
        Type("0; 0; 3");
        Type("@5; 0; 0");
        var d = _s.Vm.Session.Document;
        Assert.Equal(3, d.Nodes.Count);
        Assert.Equal(2, d.Members.Count);
        Assert.StartsWith("Barra 2 criada", _s.Vm.Message);

        _s.Vm.Escape(); // termina a sequência
        Assert.Equal(ToolMode.Member, I.Tool);
        Assert.Equal(0, T.Step);
        _s.Vm.Escape(); // sai da ferramenta
        Assert.Equal(ToolMode.Select, I.Tool);

        _s.Vm.Registry.Run("edit.undo");
        Assert.Single(_s.Vm.Session.Document.Members);
    }

    [Fact]
    public async Task Support_tool_applies_to_the_selected_nodes_and_to_clicks()
    {
        await _s.Vm.OpenExampleAsync();
        var free = _s.Vm.Session.Document.Nodes.Keys.First(k => !_s.Vm.Session.Document.Supports.ContainsKey(k));
        I.Selection = SelectionSet.Of(nodes: [free]);
        T.Options.Refresh(_s.Vm.Session.Document, _s.L);
        T.Options.SupportType = T.Options.SupportTypes.First(c => c.Value == SupportType.Fixed);
        _s.Vm.StartTool(ToolMode.Support);
        Assert.Equal(SupportKind.Fixed, SceneModel.KindOf(_s.Vm.Session.Document.Supports[free]));

        T.Options.SupportType = T.Options.SupportTypes.First(c => c.Value == SupportType.None);
        T.Pick(SelectionSet.Of(nodes: [free], members: [1]));
        Assert.False(_s.Vm.Session.Document.Supports.ContainsKey(free));
        Assert.Equal("Sem apoio em 1 nó(s)", _s.Vm.Message);
    }

    [Fact]
    public async Task Load_tools_need_a_case_and_draw_on_the_active_one()
    {
        _s.Vm.StartTool(ToolMode.NodalLoad);
        Assert.Equal(ToolMode.Select, I.Tool);
        Assert.Equal("Crie um caso de carga antes de aplicar cargas.", _s.Vm.Message);

        await _s.Vm.OpenExampleAsync();
        var project = _s.Vm.Dock.Project;
        Assert.Equal(4, project.Cases.Count);
        project.SelectedCase = project.Cases[1]; // Q
        var q = project.Cases[1].Value;
        _s.Vm.StartTool(ToolMode.NodalLoad);
        Assert.True(_s.Vm.Display.ShowLoads); // as cargas passam a aparecer
        T.Options.Fz = -7.5;
        T.Pick(SelectionSet.Of(nodes: [3, 4]));
        var lc = _s.Vm.Session.Document.LoadCases.First(c => c.Key == q);
        Assert.Equal(2, lc.Loads.OfType<NodalLoad>().Count(l => l.Fz == -7.5));

        _s.Vm.StartTool(ToolMode.MemberLoad);
        T.Options.LineLoad = -2;
        T.Pick(SelectionSet.Of(members: [1]));
        Assert.Equal(lc.Loads.Count + 1, _s.Vm.Session.Document.LoadCases.First(c => c.Key == q).Loads.Count);

        _s.Vm.StartTool(ToolMode.Member);
        Assert.Equal("W 410 x 46,1", T.Options.Section!.Name); // a mais usada no galpão
        _s.Vm.Escape();

        var view = _s.Vm.Views[0];
        var frame = view.BuildFrame(1000, 700);
        Assert.Contains(frame.LoadLabels, l => l.IsNodal && l.Value == 7.5);
        Assert.Contains(view.Scene.MemberLoads, l => l.MemberId == 1 && l.StartValue == -2);

        project.SelectedCase = project.Cases[0]; // G: as cargas nodais de Q somem da cena
        Assert.DoesNotContain(view.Scene.NodalLoads, l => l.Force.Z == -7.5);
    }

    [Fact]
    public async Task Move_copy_and_array_use_base_and_destination()
    {
        await _s.Vm.OpenExampleAsync();
        Assert.False(_s.Vm.Registry.Get("edit.move").IsEnabled);
        _s.Vm.StartTool(ToolMode.Move);
        Assert.Equal(ToolMode.Select, I.Tool);
        Assert.Equal("Selecione primeiro os elementos.", _s.Vm.Message);

        var doc = _s.Vm.Session.Document;
        var m = doc.Members.Values.First();
        var start = doc.Nodes[m.Start.Id];
        I.Selection = SelectionSet.Of(members: [m.Id]);
        Assert.True(_s.Vm.Registry.Get("edit.move").IsEnabled);

        _s.Vm.Registry.Run("edit.move");
        Assert.Equal("Mover: ponto base", I.Prompt);
        T.Point(new Vec3(0, 0, 0), Front);
        Assert.Equal("Mover: ponto de destino (ou @dx; dy; dz)", I.Prompt);
        Type("@0; 0; 0,5");
        Assert.Equal(ToolMode.Select, I.Tool);
        Assert.Equal(start.Z + 0.5, _s.Vm.Session.Document.Nodes[m.Start.Id].Z, 9);
        _s.Vm.Registry.Run("edit.undo");

        var members = _s.Vm.Session.Document.Members.Count;
        _s.Vm.Registry.Run("edit.copy");
        T.Point(new Vec3(0, 0, 0), Front);
        T.Point(new Vec3(0, 30, 0), Front);
        Assert.Equal(members + 1, _s.Vm.Session.Document.Members.Count);
        Assert.Single(I.Selection.Members); // a cópia fica selecionada
        Assert.DoesNotContain(m.Id, I.Selection.Members);

        T.Options.ArrayCount = 3;
        _s.Vm.Registry.Run("edit.array");
        Assert.True(_s.Vm.Dock.Properties.IsArrayTool);
        T.Point(new Vec3(0, 0, 0), Front);
        T.Point(new Vec3(0, 2, 0), Front);
        Assert.Equal(members + 1 + 3, _s.Vm.Session.Document.Members.Count);
        Assert.Equal("Desfazer: matriz de 3 cópia(s)", _s.Vm.UndoDetail);

        // Matriz retangular (5.4b): 3 cópias no vetor clicado (y) e 1 na perpendicular do plano frontal, a 4 m.
        members = _s.Vm.Session.Document.Members.Count;
        I.Selection = SelectionSet.Of(members: [m.Id]);
        T.Options.ArrayCount = 2;
        T.Options.ArrayKind = 2;
        T.Options.ArrayRows = 1;
        T.Options.ArrayRowSpacing = 4;
        _s.Vm.Registry.Run("edit.array");
        T.Point(new Vec3(0, 0, 0), Front);
        T.Point(new Vec3(0, 0, 10), Front);
        Assert.Equal(members + 5, _s.Vm.Session.Document.Members.Count);
        Assert.Equal("Desfazer: matriz retangular de 5 cópia(s)", _s.Vm.UndoDetail);

        // Matriz polar: um clique no centro, eixo normal ao plano frontal (Y).
        members = _s.Vm.Session.Document.Members.Count;
        I.Selection = SelectionSet.Of(members: [m.Id]);
        T.Options.ArrayKind = 1;
        T.Options.ArrayCount = 3;
        T.Options.ArrayAngle = 90;
        _s.Vm.Registry.Run("edit.array");
        Assert.Equal("Matriz polar: centro do giro (eixo normal ao plano da vista)", I.Prompt);
        T.Point(new Vec3(-20, 0, 0), Front);
        Assert.Equal(members + 3, _s.Vm.Session.Document.Members.Count);
        Assert.Equal("Desfazer: matriz polar de 3 cópia(s)", _s.Vm.UndoDetail);
        Assert.Equal(ToolMode.Select, I.Tool);
    }

    [Fact]
    public async Task Mirror_uses_an_axis_on_the_view_plane_and_measure_reports_the_distance()
    {
        await _s.Vm.OpenExampleAsync();
        var doc = _s.Vm.Session.Document;
        var column = doc.Members.Values.First(m => doc.Nodes[m.Start.Id].X == 0 && doc.Nodes[m.End.Id].X == 0 && doc.Nodes[m.Start.Id].Y == 0);
        I.Selection = SelectionSet.Of(members: [column.Id]);
        _s.Vm.StartTool(ToolMode.Mirror);
        // Eixo vertical x = 30 no pórtico Y = 0: a coluna em x = 0 aparece em x = 60.
        T.Point(new Vec3(30, 0, 0), Front);
        T.Point(new Vec3(30, 0, 5), Front);
        var after = _s.Vm.Session.Document;
        var copy = after.Members[I.Selection.Members.Single()];
        Assert.Equal(60, after.Nodes[copy.Start.Id].X, 9);
        Assert.Equal(ToolMode.Select, I.Tool);

        _s.Vm.Registry.Run("edit.measure");
        T.Point(new Vec3(0, 0, 0), Front);
        T.Point(new Vec3(3, 0, 4), Front);
        Assert.Equal("Distância 5,000 m · ΔX 3,000 · ΔY 0,000 · ΔZ 4,000", _s.Vm.Message);
        Assert.Equal(ToolMode.Measure, I.Tool); // continua medindo
        Assert.Equal((new Vec3(0, 0, 0), new Vec3(3, 0, 4)), I.Measured); // a cota fica na vista
        _s.Vm.StartTool(ToolMode.Select);
        Assert.Null(I.Measured);
    }

    [Fact]
    public async Task Clicks_in_the_view_feed_the_tools()
    {
        await _s.Vm.OpenExampleAsync();
        _s.Vm.OpenView(ViewKind.Elevation);
        var v = _s.Vm.ActiveView!;
        var f = v.BuildFrame(1000, 700);
        Vec2 P(double x, double z) => v.Camera.Project(new Vec3(x, 0, z), 1000, 700).Screen;

        _s.Vm.StartTool(ToolMode.Member);
        v.Click(P(3.01, 2.0), f, SelectionModifier.Replace);
        v.Click(P(7.0, 2.01), f, SelectionModifier.Replace);
        var m = _s.Vm.Session.Document.Members.Values.Last();
        var a = _s.Vm.Session.Document.Nodes[m.Start.Id];
        var b = _s.Vm.Session.Document.Nodes[m.End.Id];
        Assert.Equal((3.0, 2.0, 7.0, 2.0), (a.X, a.Z, b.X, b.Z)); // atraídos à grade de 1 m

        // Ferramenta de clique: o retângulo aplica o apoio a todos os nós da base do pórtico.
        _s.Vm.Escape();
        _s.Vm.Escape();
        _s.Vm.StartTool(ToolMode.Support);
        T.Options.SupportType = T.Options.SupportTypes.First(c => c.Value == SupportType.Fixed);
        f = v.BuildFrame(1000, 700);
        v.BoxSelect(P(-1, -0.5), P(21, 0.5), f, SelectionModifier.Replace);
        Assert.Equal(2, _s.Vm.Session.Document.Supports.Values.Count(s => SceneModel.KindOf(s) == SupportKind.Fixed));
    }
}
