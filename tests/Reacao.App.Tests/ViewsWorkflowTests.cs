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
        _s.Vm.Tools.Enter(); // terceiro passo: sem profundidade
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
            await other.Vm.OpenProjectAsync(path);

            // A vista salva abre sozinha com o arquivo; o 3D fica na frente.
            Assert.Same(other.Vm.Dock.View3D, other.Vm.ActiveView);
            Assert.Contains(other.Vm.Dock.Views!.VisibleDockables!.OfType<ViewDocumentViewModel>(), v => v.Title == "Elevação do pórtico B");
            other.Vm.ActivateProjectItem("view:saved:Elevação do pórtico B");
            Assert.Equal(1, other.Vm.Dock.Views!.VisibleDockables!.OfType<ViewDocumentViewModel>().Count(v => v.Title == "Elevação do pórtico B"));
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

    [Fact]
    public async Task Cut_depth_shows_what_lies_behind_the_cut_and_is_saved()
    {
        // Corte pela linha do pórtico y = 6, olhando de −Y: com 6 m de profundidade aparece também o pórtico y = 12.
        await _s.Vm.OpenExampleAsync();
        var d = _s.Vm.Session.Document;
        var ground = WorkPlane.Horizontal(0);
        _s.Vm.Registry.Run("view.new");
        _s.Vm.Tools.Point(new Vec3(0, 6, 0), ground);
        _s.Vm.Tools.Point(new Vec3(20, 6, 0), ground);
        _s.Vm.Tools.Enter(); // terceiro passo: sem profundidade
        var cut = _s.Vm.ActiveView!;
        var p = _s.Vm.Dock.Properties;
        Assert.True(p.HasCutDepth);
        Assert.Equal("0", p.ViewDepth);
        double[] Ys() => Drawn(cut).SelectMany(id => new[] { d.Members[id].Start.Y, d.Members[id].End.Y }).Distinct().Order().ToArray();
        Assert.Equal([6.0], Ys());

        p.ViewDepth = "6";
        Assert.Equal([6.0, 12.0], Ys());
        p.SaveActiveViewCommand.Execute(null);
        Assert.Equal(6, _s.Vm.Session.Document.Views.Single().CutLine!.Depth);

        // Planta de "todos os níveis" não tem profundidade; num nível só, tem.
        _s.Vm.OpenView(ViewKind.Plan);
        var plan = _s.Vm.ActiveView!;
        Assert.False(p.HasCutDepth);
        plan.SelectedPlane = plan.Planes.First(x => x.Value is { } z && Math.Abs(z - 6) < 1e-6);
        Assert.True(p.HasCutDepth);

        // Elevação em y = 0 com 6 m: aparece também o pórtico y = 6, atrás dela; salva e volta com a profundidade.
        _s.Vm.OpenView(ViewKind.Elevation);
        var elevation = _s.Vm.ActiveView!;
        elevation.SelectedPlane = elevation.Planes.First(x => x.Value is { } y && Math.Abs(y) < 1e-6);
        double[] ElevYs() => Drawn(elevation).SelectMany(id => new[] { d.Members[id].Start.Y, d.Members[id].End.Y }).Distinct().Order().ToArray();
        Assert.Equal([0.0], ElevYs());
        p.ViewDepth = "6";
        Assert.Equal([0.0, 6.0], ElevYs());
        p.ViewName = "Pórtico A e B";
        p.SaveActiveViewCommand.Execute(null);
        Assert.Equal(6, _s.Vm.Session.Document.Views.Single(v => v.Name == "Pórtico A e B").Depth);

        // Plano por três pontos também tem profundidade.
        _s.Vm.Registry.Get("view.new").Menu.Single(m => m.LabelKey == "cmd.view.new.plane").Run();
        foreach (var q in new[] { new Vec3(0, 0, 0), new Vec3(20, 0, 0), new Vec3(0, 0, 6) })
            _s.Vm.Tools.Point(q, ground);
        Assert.True(p.HasCutDepth);
    }

    [Fact]
    public async Task Opening_a_project_closes_the_previous_tabs_and_opens_its_saved_views()
    {
        await _s.Vm.OpenExampleAsync();
        _s.Vm.OpenView(ViewKind.Plan);
        _s.Vm.OpenView(ViewKind.Elevation);
        _s.Vm.Dock.Properties.ViewName = "Elevação guardada";
        _s.Vm.Dock.Properties.SaveActiveViewCommand.Execute(null);
        var path = Path.Combine(Path.GetTempPath(), $"reacao-abas-{Guid.NewGuid():N}.reacao");
        try
        {
            Reacao.Core.IO.ModelFile.Save(Reacao.Editor.Document.ModelBridge.ToModel(_s.Vm.Session.Document), path);

            var dialogs = new FakeDialogs();
            dialogs.Answers.Enqueue(Reacao.App.Services.SaveChoice.Discard);
            _s.Vm.Dialogs = dialogs;

            // Projeto novo: sobra só o 3D.
            await _s.Vm.NewProjectAsync();
            Assert.Equal([_s.Vm.Dock.View3D], _s.Vm.Dock.Views!.VisibleDockables!.OfType<ViewDocumentViewModel>());

            // Reabrir: o 3D e a vista guardada, nada das abas soltas de antes.
            await _s.Vm.OpenProjectAsync(path);
            Assert.Equal(["3D", "Elevação guardada"], _s.Vm.Dock.Views!.VisibleDockables!.OfType<ViewDocumentViewModel>().Select(v => v.Title));
        }
        finally
        {
            File.Delete(path);
        }
    }

    [Fact]
    public async Task Section_drawn_in_plan_like_revit_with_side_depth_marks_and_flip()
    {
        // ADR 0038: dois pontos da linha e o terceiro do lado e na distância da profundidade, como no Revit.
        await _s.Vm.OpenExampleAsync();
        var ground = WorkPlane.Horizontal(0);
        _s.Vm.Registry.Run("view.new");
        _s.Vm.Tools.Point(new Vec3(0, 6, 0), ground);
        _s.Vm.Tools.Point(new Vec3(20, 6, 0), ground);
        Assert.Equal(ToolMode.ViewSection, _s.Vm.Interaction.Tool); // ainda falta o lado
        _s.Vm.Tools.Point(new Vec3(10, 2, 0), ground); // lado −Y, 4 m
        var cut = _s.Vm.ActiveView!;
        var saved = _s.Vm.Session.Document.Views.Single();
        // Olhar para −Y é olhar para a esquerda de (20,6)→(0,6): a linha fica invertida.
        Assert.Equal(new Reacao.Core.Model.CutLine(20, 6, 0, 6, 4), saved.CutLine);
        Assert.Equal(Math.PI / 2, cut.Camera.Yaw, 9); // olho em +Y
        var d = _s.Vm.Session.Document;
        var drawn = Drawn(cut);
        Assert.NotEmpty(drawn);
        Assert.All(drawn.SelectMany(id => new[] { d.Members[id].Start.Y, d.Members[id].End.Y }), y => Assert.InRange(y, 2 - 1e-6, 6 + 1e-6));

        // Na planta e no 3D aparece a marca; o próprio corte não se marca.
        Assert.Empty(cut.BuildFrame(800, 600).SectionMarks);
        _s.Vm.OpenView(ViewKind.Plan);
        var plan = _s.Vm.ActiveView!;
        var pf = plan.BuildFrame(800, 600);
        var mark = Assert.Single(pf.SectionMarks);
        Assert.Equal(("Corte 1", 4, (Vec2[]?)null), (mark.Name, mark.Box.Length, mark.Plane));
        var f3 = _s.Vm.Dock.View3D.BuildFrame(800, 600);
        Assert.NotNull(Assert.Single(f3.SectionMarks).Plane);
        _s.Vm.OpenView(ViewKind.Elevation);
        Assert.Empty(_s.Vm.ActiveView!.BuildFrame(800, 600).SectionMarks);

        // Clicar na marca, na planta, abre o corte.
        _s.Vm.Dock.ActivateView(plan);
        _s.Vm.ActiveView = plan;
        var mid = new Vec2((mark.A.X + mark.B.X) / 2, (mark.A.Y + mark.B.Y) / 2);
        plan.Click(mid, pf, SelectionModifier.Replace);
        Assert.Same(cut, _s.Vm.ActiveView);

        // Inverter sentido troca as pontas e guarda de novo; desfazer volta.
        _s.Vm.Dock.Properties.FlipActiveCutCommand.Execute(null);
        Assert.Equal(new Reacao.Core.Model.CutLine(0, 6, 20, 6, 4), _s.Vm.Session.Document.Views.Single().CutLine);
        Assert.Equal(-Math.PI / 2, cut.Camera.Yaw, 9);
        _s.Vm.Registry.Run("edit.undo");
        Assert.Equal(new Reacao.Core.Model.CutLine(20, 6, 0, 6, 4), _s.Vm.Session.Document.Views.Single().CutLine);
    }

    [Fact]
    public async Task View_bar_of_the_3D_has_its_name_and_no_cut_fields_after_a_section()
    {
        // Tela de 06/12: a barra da vista no 3D aparecia vazia e com a profundidade do corte.
        await _s.Vm.OpenExampleAsync();
        var ground = Reacao.Editor.Scene.WorkPlane.Horizontal(0);
        _s.Vm.Registry.Get("view.new").Menu.Single(m => m.LabelKey == "cmd.view.new.section").Run();
        _s.Vm.Tools.Point(new Reacao.Editor.Scene.Vec3(0, 6, 0), ground);
        _s.Vm.Tools.Point(new Reacao.Editor.Scene.Vec3(20, 6, 0), ground);
        _s.Vm.Tools.Point(new Reacao.Editor.Scene.Vec3(10, 9, 0), ground);
        Assert.True(_s.Vm.Dock.Properties.HasCutDepth);

        _s.Vm.Dock.ActivateView(_s.Vm.Dock.View3D);
        _s.Vm.ActiveView = _s.Vm.Dock.View3D;
        var bar = _s.Vm.Dock.Properties;
        Assert.Equal("3D", bar.ViewName);
        Assert.False(bar.HasCutDepth);
        Assert.False(bar.IsCutByLine);

        // Reaberto com o corte guardado: o 3D fica na frente com a barra dele.
        var path = Path.Combine(Path.GetTempPath(), "reacao-barra-" + Guid.NewGuid().ToString("N") + ".reacao");
        _s.Vm.Session.Save(path);
        using var other = new Shell();
        await other.Vm.OpenProjectAsync(path);
        File.Delete(path);
        Assert.Equal("3D", other.Vm.Dock.Properties.ViewName);
        Assert.False(other.Vm.Dock.Properties.HasCutDepth);
    }
}
