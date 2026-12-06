using Reacao.App.ViewModels;
using Reacao.App.ViewModels.Panes;
using Reacao.Editor.Editing;
using Reacao.Editor.Scene;
using Xunit;

namespace Reacao.App.Tests;

/// <summary>Vistas como no CYPE 3D (avaliação de 06/12, ADR 0038).</summary>
public sealed class ViewsWorkflowTests : IDisposable
{
    private readonly Shell _s = new();

    public void Dispose() => _s.Dispose();

    private static HashSet<int> Drawn(ViewDocumentViewModel v) =>
        v.BuildFrame(800, 600).MemberAxes.Select(a => a.Id).ToHashSet(); // barras desenhadas inteiras (no plano da vista)

    private ProjectItemViewModel Row(string key) => _s.Vm.Dock.Project.Sections.SelectMany(x => x.Items).Single(i => i.Key == key);

    [Fact]
    public async Task Project_lists_a_plan_per_level_and_a_view_per_axis_and_opens_each_once()
    {
        await _s.Vm.OpenExampleAsync();
        var d = _s.Vm.Session.Document;
        _s.Vm.Session.History.Execute(ReferenceGenerator.SetReferences(
            ReferenceGenerator.Axes(true, [0, 20], -1, 19, NamingStyle.Numbers, "1").Concat(ReferenceGenerator.Axes(false, [0, 6], -1, 21, NamingStyle.Letters, "A")).ToList(),
            ReferenceGenerator.Levels([0, 6], NamingStyle.Numbers, "1", groundName: "Térreo")));

        var pane = _s.Vm.Dock.Project;
        pane.SelectedSegment = pane.Segments[1]; // Vistas
        foreach (var g in new[] { "planViews", "axisViews" })
            pane.Toggle(pane.Sections.SelectMany(x => x.Items).Single(i => i.Group == g));
        Assert.Equal("Térreo (+0,00)", Row("view:plan:0").Label);
        Assert.Equal("Corte do eixo 2", Row("view:sect:20").Label);
        Assert.Equal("Elevação do eixo B", Row("view:elev:6").Label);

        var before = _s.Vm.Dock.Views!.VisibleDockables!.Count;
        _s.Vm.ActivateProjectItem("view:plan:6");
        var plan = _s.Vm.ActiveView!;
        Assert.Equal((ViewKind.Plan, 6.0), (plan.Kind, plan.SelectedPlane!.Value));
        _s.Vm.ActivateProjectItem("view:3d");
        _s.Vm.ActivateProjectItem("view:plan:6");
        Assert.Same(plan, _s.Vm.ActiveView);
        Assert.Equal(before + 1, _s.Vm.Dock.Views!.VisibleDockables!.Count);

        _s.Vm.ActivateProjectItem("view:elev:6");
        Assert.Equal((ViewKind.Elevation, 6.0), (_s.Vm.ActiveView!.Kind, _s.Vm.ActiveView.SelectedPlane!.Value));
    }

    [Fact]
    public async Task Section_by_two_points_and_plane_by_three_points_show_only_their_plane()
    {
        await _s.Vm.OpenExampleAsync();
        var d = _s.Vm.Session.Document;
        bool InPlane(WorkPlane p, int memberId) =>
            new[] { d.Members[memberId].Start, d.Members[memberId].End }.All(n => Math.Abs(Vec3.Dot(new Vec3(n.X, n.Y, n.Z) - p.Origin, p.Normal)) < 1e-6);

        // Corte pela linha do pórtico y = 6, clicada em planta.
        _s.Vm.Registry.Get("view.new").Menu.Single(m => m.LabelKey == "cmd.view.new.section").Run();
        Assert.Equal(ToolMode.ViewSection, _s.Vm.Interaction.Tool);
        var ground = WorkPlane.Horizontal(0);
        _s.Vm.Tools.Point(new Vec3(0, 6, 0), ground);
        _s.Vm.Tools.Point(new Vec3(20, 6, 0), ground);
        var cut = _s.Vm.ActiveView!;
        Assert.Equal("Corte 1", cut.Title);
        Assert.False(cut.HasPlanes);
        Assert.Equal(ToolMode.Select, _s.Vm.Interaction.Tool);
        var shown = Drawn(cut);
        Assert.NotEmpty(shown);
        Assert.All(shown, id => Assert.True(InPlane(cut.CustomPlane!, id), $"barra {id} fora do corte"));
        Assert.Equal(-Math.PI / 2, cut.Camera.Yaw, 9); // de frente, x para a direita

        // Água do telhado (x de 0 a 10) por três nós.
        _s.Vm.Registry.Run("view.new"); // o botão abre o corte; troca para o plano pelo menu
        _s.Vm.Registry.Get("view.new").Menu.Single(m => m.LabelKey == "cmd.view.new.plane").Run();
        foreach (var p in new[] { new Vec3(0, 0, 6), new Vec3(0, 18, 6), new Vec3(10, 0, 7.8) })
            _s.Vm.Tools.Point(p, ground);
        var roof = _s.Vm.ActiveView!;
        Assert.Equal("Plano 1", roof.Title);
        var onRoof = Drawn(roof);
        Assert.NotEmpty(onRoof);
        Assert.All(onRoof, id => Assert.True(InPlane(roof.CustomPlane!, id), $"barra {id} fora da água"));

        // As duas ficam guardadas no arquivo e aparecem em Projeto › Vistas › Vistas salvas.
        Assert.Equal(["Corte 1", "Plano 1"], _s.Vm.Session.Document.Views.Select(v => v.Name));
        Assert.Equal(new Reacao.Core.Model.CutLine(0, 6, 20, 6, 0), _s.Vm.Session.Document.Views[0].CutLine);
        var pane = _s.Vm.Dock.Project;
        pane.SelectedSegment = pane.Segments[1];
        pane.Toggle(pane.Sections.SelectMany(x => x.Items).Single(i => i.Group == "customViews"));
        Assert.Equal(["Corte 1", "Plano 1"], pane.Sections.SelectMany(x => x.Items).Where(i => i.Key.StartsWith("view:saved:", StringComparison.Ordinal)).Select(i => i.Label));
    }

    [Fact]
    public async Task Selection_view_shows_only_the_selected_members_and_new_ones()
    {
        await _s.Vm.OpenExampleAsync();
        _s.Vm.Registry.Get("view.new").Menu.Single(m => m.LabelKey == "cmd.view.new.selection").Run();
        Assert.Equal("Selecione os elementos antes: a vista 3D mostra só eles (e o que for criado nela).", _s.Vm.Message);

        _s.Vm.Interaction.Selection = SelectionSet.Of(members: [1, 2, 3]);
        _s.Vm.OpenSelectionView();
        var v = _s.Vm.ActiveView!;
        Assert.Equal(("3D seleção 1", ViewKind.ThreeD), (v.Title, v.Kind));
        Assert.Equal([1, 2, 3], Drawn(v).Order().ToList());

        // Barra nova (desenhada em qualquer vista) aparece também aqui.
        var spec = _s.Vm.Tools.Options;
        _s.Vm.Session.History.Execute(DrawEdits.AddMember(new Vec3(0, 0, 3), new Vec3(20, 0, 3), spec.Section!, spec.Material!));
        Assert.Contains(_s.Vm.Session.Document.Members.Keys.Max(), Drawn(v));
        Assert.Equal(4, Drawn(v).Count);
    }

    [Fact]
    public async Task Saved_views_go_to_the_file_with_camera_and_can_be_renamed_deleted_and_undone()
    {
        // Formato 9 (ADR 0039; issue #95): salvar a vista ativa com nome, renomear, apagar, desfazer e reabrir do arquivo.
        await _s.Vm.OpenExampleAsync();
        var p = _s.Vm.Dock.Properties;
        _s.Vm.OpenView(ViewKind.Elevation);
        var elevation = _s.Vm.ActiveView!;
        elevation.SelectedPlane = elevation.Planes.First(x => x.Value is { } y && Math.Abs(y - 6) < 1e-6);
        elevation.Camera.ViewHeight = 9.5;
        Assert.False(p.IsSavedView);

        p.ViewName = "Pórtico B";
        p.SaveActiveViewCommand.Execute(null);
        Assert.Equal("Vista \"Pórtico B\" salva no arquivo.", p.ViewMessage);
        Assert.True(p.IsSavedView);
        var saved = Assert.Single(_s.Vm.Session.Document.Views);
        Assert.Equal((Reacao.Core.Model.ModelViewKind.Elevation, 6.0, 9.5), (saved.Kind, saved.Plane!.Value, saved.Camera!.Height));
        Assert.Equal("Pórtico B", elevation.Title);

        // Nome repetido é recusado; renomear pelo mesmo campo.
        _s.Vm.OpenView(ViewKind.Plan);
        p.ViewName = "pórtico b";
        p.SaveActiveViewCommand.Execute(null);
        Assert.Equal("Já existe uma vista com esse nome.", p.ViewMessage);
        _s.Vm.Dock.ActivateView(elevation);
        _s.Vm.ActiveView = elevation;
        p.ViewName = "Elevação do pórtico B";
        p.SaveActiveViewCommand.Execute(null);
        Assert.Equal(["Elevação do pórtico B"], _s.Vm.Session.Document.Views.Select(v => v.Name));

        // Gravar e reabrir: a vista volta pelo painel, no plano e com a câmera guardados.
        var path = Path.Combine(Path.GetTempPath(), $"reacao-vistas-{Guid.NewGuid():N}.reacao");
        try
        {
            Reacao.Core.IO.ModelFile.Save(Reacao.Editor.Document.ModelBridge.ToModel(_s.Vm.Session.Document), path);
            using var other = new Shell();
            other.Vm.Session.Open(path);
            other.Vm.ActivateProjectItem("view:saved:Elevação do pórtico B");
            var reopened = other.Vm.ActiveView!;
            Assert.Equal((ViewKind.Elevation, 6.0, 9.5, "Elevação do pórtico B"),
                (reopened.Kind, reopened.SelectedPlane!.Value!.Value, reopened.Camera.ViewHeight, reopened.Title));
        }
        finally
        {
            File.Delete(path);
        }

        // Apagar e desfazer.
        p.DeleteActiveViewCommand.Execute(null);
        Assert.Empty(_s.Vm.Session.Document.Views);
        Assert.False(p.IsSavedView);
        _s.Vm.Registry.Run("edit.undo");
        Assert.Single(_s.Vm.Session.Document.Views);
        _s.Vm.Registry.Run("edit.undo");
        Assert.Equal("Pórtico B", Assert.Single(_s.Vm.Session.Document.Views).Name);
    }
}
