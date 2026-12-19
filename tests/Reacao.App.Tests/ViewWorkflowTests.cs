using Reacao.App.Commands;
using Reacao.App.ViewModels.Panes;
using Reacao.Editor.Scene;
using Xunit;

namespace Reacao.App.Tests;

public sealed class ViewWorkflowTests : IDisposable
{
    private readonly Shell _s = new();

    public void Dispose() => _s.Dispose();

    private async Task<ViewDocumentViewModel> ExampleIn3D()
    {
        await _s.Vm.OpenExampleAsync();
        var v = _s.Vm.ActiveView!;
        v.BuildFrame(1000, 700);
        return v;
    }

    [Fact]
    public void View_commands_are_ready_and_open_numbered_views()
    {
        foreach (var id in new[] { "view.3d", "view.plan", "view.elevation", "view.section", "view.split", "view.zoomFit" })
            Assert.Equal(CommandStatus.Ready, _s.Vm.Registry.Get(id).Status);

        _s.Vm.Registry.Run("view.plan");
        _s.Vm.Registry.Run("view.plan");
        _s.Vm.Registry.Run("view.elevation");
        Assert.Equal(["3D", "Planta", "Planta 2", "Elevação"], _s.Vm.Views.Select(v => v.Title));
        Assert.Equal("Elevação", _s.Vm.ActiveView!.Title);
        Assert.False(_s.Vm.Views[0].CanClose);
        Assert.True(_s.Vm.Views[1].CanClose);
    }

    [Fact]
    public async Task Opening_the_example_fills_every_view_and_its_planes()
    {
        // Abrir um projeto fecha as abas soltas do anterior (ADR 0039); as abertas depois mostram o exemplo.
        _s.Vm.OpenView(ViewKind.Elevation);
        await _s.Vm.OpenExampleAsync();
        Assert.Equal([ViewKind.ThreeD], _s.Vm.Views.Select(v => v.Kind));
        _s.Vm.OpenView(ViewKind.Elevation);
        _s.Vm.OpenView(ViewKind.Plan);
        Assert.All(_s.Vm.Views, v => Assert.Equal(47, v.Scene.Members.Count));
        Assert.All(_s.Vm.Views, v => Assert.False(v.IsEmpty));

        var elevation = _s.Vm.Views.Single(v => v.Kind == ViewKind.Elevation);
        Assert.Equal(["Pórtico Y = 0,00 m", "Pórtico Y = 6,00 m", "Pórtico Y = 12,00 m", "Pórtico Y = 18,00 m"],
            elevation.Planes.Select(p => p.Label));
        Assert.Equal(0.0, elevation.SelectedPlane!.Value);

        var plan = _s.Vm.Views.Single(v => v.Kind == ViewKind.Plan);
        Assert.Equal("Todos os níveis", plan.Planes[0].Label);
        Assert.Null(plan.SelectedPlane!.Value);
    }

    [Fact]
    public async Task Elevation_draws_one_frame_and_ghosts_the_rest()
    {
        await _s.Vm.OpenExampleAsync();
        _s.Vm.OpenView(ViewKind.Elevation);
        var v = _s.Vm.ActiveView!;
        var frame = v.BuildFrame(1000, 700);
        var drawn = frame.Body.OfType<FacePrim>().Select(f => f.Id).Distinct().Count();
        var ghosts = frame.Body.OfType<LinePrim>().Count(l => l.Kind == LineKind.Ghost);
        // Pórtico Y = 0: duas colunas e duas tesouras de cobertura, mais as diagonais da parede de oitão, se houver.
        Assert.InRange(frame.MemberAxes.Count, 4, 10);
        // As terças e vigas que atravessam o plano aparecem cortadas (perfil no ponto de corte).
        Assert.True(drawn > frame.MemberAxes.Count);
        Assert.Equal(47 - frame.MemberAxes.Count, ghosts);
    }

    [Fact]
    public async Task Status_bar_toggles_drive_every_view()
    {
        var v = await ExampleIn3D();
        Assert.NotEmpty(v.BuildFrame(1000, 700).Body.OfType<FacePrim>());
        _s.Vm.ToggleStatusCommand.Execute("status.profiles");
        Assert.False(_s.Vm.Display.ShowProfiles);
        var frame = v.BuildFrame(1000, 700);
        Assert.Empty(frame.Body.OfType<FacePrim>());
        Assert.Equal(47, frame.Body.OfType<LinePrim>().Count(l => l.Kind is LineKind.Member or LineKind.Tie)); // 8 diagonais de tirante

        _s.Vm.ToggleStatusCommand.Execute("status.supports");
        Assert.Empty(v.BuildFrame(1000, 700).Supports);
        _s.Vm.ToggleStatusCommand.Execute("status.nodeNumbers");
        Assert.Equal(28, v.BuildFrame(1000, 700).Labels.Count);
    }

    [Fact]
    public async Task Zoom_fit_brings_the_model_back_after_panning()
    {
        var v = await ExampleIn3D();
        var fitted = v.Camera.Clone();
        v.Pan(300, 200);
        v.Wheel(3, new Vec2(10, 10));
        _s.Vm.Registry.Run("view.zoomFit");
        Assert.Equal(fitted.Target, v.Camera.Target);
        Assert.Equal(fitted.ViewHeight, v.Camera.ViewHeight, 9);
    }

    [Fact]
    public async Task Plan_and_elevation_do_not_orbit_and_the_cube_only_turns_the_3D_view()
    {
        await _s.Vm.OpenExampleAsync();
        _s.Vm.OpenView(ViewKind.Plan);
        var plan = _s.Vm.ActiveView!;
        plan.BuildFrame(800, 600);
        var yaw = plan.Camera.Yaw;
        plan.Orbit(100, 50);
        plan.SetOrientation(ViewOrientation.Isometric);
        Assert.Equal(yaw, plan.Camera.Yaw);
        Assert.Equal(Math.PI / 2, plan.Camera.Pitch, 9);

        var v3d = _s.Vm.Views[0];
        v3d.SetOrientation(ViewOrientation.Front);
        Assert.Equal(0, v3d.Camera.Pitch, 9);
    }

    [Fact]
    public async Task Cursor_and_hover_appear_in_the_status_bar()
    {
        await _s.Vm.OpenExampleAsync();
        _s.Vm.OpenView(ViewKind.Plan);
        var plan = _s.Vm.ActiveView!;
        var frame = plan.BuildFrame(1000, 700);

        // Ponto de terreno longe de tudo: só as coordenadas, com vírgula decimal.
        var origin = plan.Camera.Project(new Vec3(-3, -3, 0), 1000, 700).Screen;
        plan.PointerMoved(origin, frame);
        Assert.Equal("X -3,00   Y -3,00   Z 0,00 m", _s.Vm.StatusBar.Cursor);

        // Sobre o meio de uma barra: a descrição dela.
        // (em planta com todos os níveis, barras podem se sobrepor: vale a que o clique achar)
        var (a, b, _) = frame.MemberAxes.OrderByDescending(m => (m.B - m.A).Length).First();
        plan.PointerMoved((a + b) * 0.5, frame);
        Assert.Equal(PickKind.Member, plan.Hover!.Value.Kind);
        Assert.StartsWith($"Barra {plan.Hover.Value.Id} · ", _s.Vm.StatusBar.Cursor);
        Assert.EndsWith(" m", _s.Vm.StatusBar.Cursor);

        plan.PointerLeft();
        Assert.Equal("", _s.Vm.StatusBar.Cursor);
    }

    [Fact]
    public async Task Editing_the_document_keeps_the_camera_and_opening_another_refits()
    {
        var v = await ExampleIn3D();
        v.Pan(120, 0);
        var moved = v.Camera.Target;
        _s.Vm.Session.History.Execute(Reacao.Editor.Editing.ModelEdits.MoveNodes([1], 0, 0, 1));
        Assert.Equal(moved, v.Camera.Target);

        var dialogs = new FakeDialogs();
        dialogs.Answers.Enqueue(Reacao.App.Services.SaveChoice.Discard);
        _s.Vm.Dialogs = dialogs;
        await _s.Vm.OpenExampleAsync();
        v.BuildFrame(1000, 700);
        Assert.NotEqual(moved, v.Camera.Target);
    }
}
