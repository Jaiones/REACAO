using Avalonia;
using Avalonia.Headless;
using Avalonia.Headless.XUnit;
using Avalonia.Media.Imaging;
using Avalonia.VisualTree;
using Reacao.App.Modules.Concreto;
using Reacao.Catalogs;
using Reacao.Core.Model;
using Reacao.Editor.Editing;
using Xunit;

namespace Reacao.App.Tests;

// Aba Lajes do módulo Concreto no exemplo completo (laje maciça de 12 cm em C30 do mezanino): As necessária pelas
// cascas (contas de SlabChecks, conferidas em Reacao.Editor.Tests), malhas automáticas de SlabDetailing (conferidas em
// SlabDetailingTests) e malha digitada gravada no arquivo (formato 34).
public sealed class ConcreteModuleSlabsTests : IDisposable
{
    private readonly Shell _s = new();

    public void Dispose() => _s.Dispose();

    [Fact]
    public async Task Slab_tab_shows_meshes_and_saves_edited_layer()
    {
        await _s.Vm.OpenExampleAsync(Reacao.App.ViewModels.MainWindowViewModel.FullExample);
        _s.Vm.RunAnalysisNow();
        Assert.True(_s.Vm.Registry.Run("criteria.concrete"));
        var vm = _s.Vm.ConcreteModule!;

        vm.TabIndex = ConcreteModuleViewModel.SlabsTab; // só calcula com a aba à vista
        var slab = Assert.Single(vm.Slabs);
        Assert.Equal(slab, vm.SelectedSlab);
        Assert.NotEmpty(vm.SlabRequiredText);
        Assert.NotEmpty(vm.SlabBottomXDiameter);
        Assert.NotEmpty(vm.SlabChecks);
        Assert.NotEmpty(vm.SlabSummary);

        vm.SlabBottomXDiameter = "10";
        vm.SlabBottomXSpacing = "15";
        vm.ApplySlabBarsCommand.Execute(null);
        Assert.Equal(new SlabBars(0.010, 0.15), ReinforcementEdits.OfSlab(_s.Vm.Session.Document, slab.Id)!.BottomX);
        Assert.Equal("10", vm.SlabBottomXDiameter);
        Assert.Equal("15", vm.SlabBottomXSpacing);

        vm.SlabBottomYDiameter = "8";
        vm.SlabBottomYSpacing = "";
        vm.ApplySlabBarsCommand.Execute(null);
        Assert.NotEmpty(vm.SlabMessage); // camada pela metade é recusada

        vm.AutoSlabBarsCommand.Execute(null);
        Assert.Null(ReinforcementEdits.OfSlab(_s.Vm.Session.Document, slab.Id));
    }

    // Dois vãos de 3 m com vigotas em y e uma maciça ao lado, no mesmo pavimento.
    private static string Floor()
    {
        var c25 = Reacao.Catalogs.Materials.Concrete.FromFck(25).ToCoreMaterial();
        var section = new Reacao.Catalogs.Sections.RectangleSection(0.15, 0.40).ToCoreSection();
        var m = new StructuralModel();
        foreach (var (id, x, y) in new[] { (1, 0.0, 0.0), (2, 3.0, 0.0), (3, 6.0, 0.0), (4, 0.0, 4.0), (5, 3.0, 4.0), (6, 6.0, 4.0) })
        {
            m.AddNode(id, x, y, 3);
            m.AddNode(10 + id, x, y, 0);
            m.AddSupport(new Support(m.GetNode(10 + id), [true, true, true, true, true, true]));
            m.AddMember(new Member(10 + id, m.GetNode(10 + id), m.GetNode(id), section, c25) { Design = new MemberDesign { Role = MemberRole.Column } });
        }

        foreach (var (id, a, b) in new[] { (1, 1, 2), (2, 2, 3), (3, 4, 5), (4, 5, 6), (5, 1, 4), (6, 2, 5), (7, 3, 6) })
            m.AddMember(new Member(id, m.GetNode(a), m.GetNode(b), section, c25) { Design = new MemberDesign { Role = MemberRole.Beam } });
        m.SetPlate(new Plate(1, [new(0, 0, 3), new(3, 0, 3), new(3, 4, 3), new(0, 4, 3)], 0.16, c25, 0.5)
        {
            System = new SlabSystem(SlabType.Lattice) { Direction = new Vector3(0, 1, 0), RibSpacing = 0.42, RibWidth = 0.10, TotalHeight = 0.16, Topping = 0.04, Product = "TB 12M", PinnedRibs = true },
        });
        m.SetPlate(new Plate(2, [new(3, 0, 3), new(6, 0, 3), new(6, 4, 3), new(3, 4, 3)], 0.12, c25, 0.5));
        var q = new LoadCase("Q");
        q.Add(new PlatePressure(1, -5));
        q.Add(new PlatePressure(2, -5));
        m.AddLoadCase(q);
        m.AddCombination("ELU 1", (q, 1.4));
        return Reacao.Core.IO.ModelFile.ToJson(m);
    }

    [AvaloniaFact]
    public void Floor_plan_shows_joists_and_the_bars_of_the_schedule_and_a_click_selects_the_slab()
    {
        _s.Vm.Session.OpenJson(Floor());
        _s.Vm.RunAnalysisNow();
        Assert.True(_s.Vm.Registry.Run("criteria.concrete"));
        var vm = _s.Vm.ConcreteModule!;
        vm.TabIndex = ConcreteModuleViewModel.SlabsTab;

        Assert.Equal(1, vm.SlabPlanId);
        Assert.False(vm.SlabIsMesh);
        Assert.Equal("", vm.SlabMessage);
        Assert.Contains("TB 12M", vm.SlabRequiredText, StringComparison.Ordinal);
        var plan = vm.SlabPlan!;
        Assert.Equal((2, 7, 6), (plan.Slabs.Count, plan.Beams.Count, plan.Columns.Count));
        var (joists, solid) = (plan.Slabs[0], plan.Slabs[1]);

        // A barra adicional corre no eixo de cada vigota desenhada.
        var (extra, together) = Assert.Single(SlabPlanView.BarsOf(joists, SlabPlanLayer.Bottom));
        Assert.Equal(7, extra.Count);
        Assert.Equal(joists.Drawing!.Ribs.Select(r => Math.Round(r.A.X, 6)).Order(),
            Enumerable.Range(0, extra.Count).Select(i => Math.Round(extra.Points[0].X + i * extra.Spacing * extra.Direction.X, 6)).Order());
        Assert.StartsWith("7 N1 φ", SlabPlanView.Callout(extra, together), StringComparison.Ordinal);
        Assert.EndsWith(" c/42 C=408", SlabPlanView.Callout(extra, together), StringComparison.Ordinal);
        // A malha da capa não é negativa: tem camada própria, e na vigota biapoiada a negativa é só a construtiva das bordas.
        Assert.Equal(["N5", "N6"], SlabPlanView.BarsOf(joists, SlabPlanLayer.Topping).Select(b => b.Bar.Mark));
        Assert.Equal(["N4", "N4"], SlabPlanView.BarsOf(joists, SlabPlanLayer.Top).Select(b => b.Bar.Mark));
        Assert.Contains("(N7)", vm.SlabRequiredText, StringComparison.Ordinal);
        // A nervura de travamento no meio do vão de 4 m (duas barras) aparece na aba das vigotas, e não como positiva nem negativa.
        var (cross, pair) = Assert.Single(SlabPlanView.BarsOf(joists, SlabPlanLayer.Joists));
        Assert.StartsWith("N7", cross.Mark, StringComparison.Ordinal);
        Assert.Equal((2, 1), (pair, cross.Count));
        Assert.Equal(2, cross.Points[0].Y, 0.05);
        Assert.Empty(SlabPlanView.BarsOf(solid, SlabPlanLayer.Topping));
        Assert.Contains(SlabPlanView.BarsOf(solid, SlabPlanLayer.Bottom), b => b.Bar.Mark == "N1");
        Assert.Contains(SlabPlanView.BarsOf(solid, SlabPlanLayer.Top), b => b.Bar.Mark.StartsWith("N4", StringComparison.Ordinal));

        var window = new Avalonia.Controls.Window { Width = 1240, Height = 760, Content = new ConcreteModuleView { DataContext = vm } };
        window.Show();
        foreach (var layer in Enum.GetValues<SlabPlanLayer>())
        {
            vm.SlabPlanLayer = (int)layer;
            var frame = window.CaptureRenderedFrame()!;
            if (Environment.GetEnvironmentVariable("REACAO_SCREENSHOTS") is { Length: > 0 } dir)
                frame.Save(Path.Combine(dir, $"laje-planta-{layer}.png"), new PngBitmapEncoderOptions());
        }

        // Clique na metade direita: escolhe a maciça, e as caixas das malhas voltam.
        var view = window.GetVisualDescendants().OfType<SlabPlanView>().Single();
        var at = view.TranslatePoint(new Point(view.Bounds.Width / 2 + 40, view.Bounds.Height / 2 + 40), window)!.Value;
        window.MouseDown(at, Avalonia.Input.MouseButton.Left);
        window.MouseUp(at, Avalonia.Input.MouseButton.Left);
        Assert.Equal(2, vm.SelectedSlab!.Id);
        Assert.True(vm.SlabIsMesh);
        Assert.Same(plan, vm.SlabPlan); // trocar de laje no pavimento não refaz o desenho
        window.Close();
    }
}
