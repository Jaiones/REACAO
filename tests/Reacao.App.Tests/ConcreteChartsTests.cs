using Avalonia.Headless;
using Avalonia.Headless.XUnit;
using Avalonia.Media.Imaging;
using Reacao.App.Modules.Concreto;
using Reacao.Catalogs;
using Reacao.Catalogs.Materials;
using Reacao.Catalogs.Sections;
using Reacao.Core.IO;
using Reacao.Core.Model;
using Reacao.Editor.Editing;
using Xunit;

namespace Reacao.App.Tests;

// Gráficos da aba Elemento (pedido do João em 27/12): envoltória do pilar com os esforços das combinações e As necessária e
// usada ao longo da viga, com a troca da armadura ao lado. Viga do ConcreteModuleTests: 20 × 50, 6 m, 20 kN/m.
public sealed class ConcreteChartsTests : IDisposable
{
    private readonly Shell _s = new();

    public void Dispose() => _s.Dispose();

    // Pórtico: viga 14 × 35 de 1,30 m com um balanço de 1 m sobre dois pilares 20 × 20 de 3 m.
    private static string Frame()
    {
        var c25 = Concrete.FromFck(25).ToCoreMaterial();
        var m = new StructuralModel();
        double[] xs = [0, 1.30, 2.30];
        for (var i = 0; i < 3; i++) m.AddNode(i + 1, xs[i], 0, 3);
        for (var i = 0; i < 2; i++)
        {
            m.AddNode(i + 11, xs[i], 0, 0);
            m.AddSupport(new Support(m.GetNode(i + 11), [true, true, true, true, true, true]));
            m.AddMember(new Member(i + 11, m.GetNode(i + 11), m.GetNode(i + 1), new RectangleSection(0.20, 0.20).ToCoreSection(), c25)
                { Design = new MemberDesign { Role = MemberRole.Column } });
            m.AddMember(new Member(i + 1, m.GetNode(i + 1), m.GetNode(i + 2), new RectangleSection(0.14, 0.35).ToCoreSection(), c25)
                { Design = new MemberDesign { Role = MemberRole.Beam } });
        }
        var q = new LoadCase("Q");
        q.Add(new MemberUniformLoad(m.GetMember(1), LoadDirection.GlobalZ, -30));
        q.Add(new MemberUniformLoad(m.GetMember(2), LoadDirection.GlobalZ, -15));
        q.Add(new NodalLoad(m.GetNode(1), Fz: -250, Fx: 6));
        m.AddLoadCase(q);
        m.AddCombination("ELU 1", (q, 1.4));
        m.AddCombination("ELU 2", (q, 1.0));
        return ModelFile.ToJson(m);
    }

    private ConcreteModuleViewModel Open(string json, int member)
    {
        _s.Vm.Session.OpenJson(json);
        _s.Vm.RunAnalysisNow();
        _s.Vm.OpenConcreteElement(member);
        return _s.Vm.ConcreteModule!;
    }

    private static void Shot(ConcreteModuleViewModel vm, string name)
    {
        if (Environment.GetEnvironmentVariable("REACAO_SCREENSHOTS") is not { Length: > 0 } shots)
            return;
        Directory.CreateDirectory(shots);
        foreach (var (w, h) in new[] { (1240, 760), (1900, 1000) })
        {
            var window = new Avalonia.Controls.Window { Width = w, Height = h, Content = new ConcreteModuleView { DataContext = vm } };
            window.Show();
            window.CaptureRenderedFrame()?.Save(Path.Combine(shots, $"{name}-{w}.png"), new PngBitmapEncoderOptions());
            window.Close();
        }
    }

    [AvaloniaFact]
    public void Swapping_one_face_in_the_list_keeps_the_other_and_updates_the_chart()
    {
        var vm = Open(ConcreteModuleTests.Model(), 1);
        Assert.False(vm.IsColumn);
        Assert.True(vm.ChartOk, vm.ChartText);
        Assert.Null(vm.SelectedBottom!.Bars); // automática
        Shot(vm, "viga-biapoiada");

        var other = vm.BottomOptions.Last(o => o.Bars is not null);
        vm.SelectedBottom = other;

        var saved = ReinforcementEdits.Of(_s.Vm.Session.Document, 1)!;
        Assert.Equal(other.Bars, saved.Bottom);
        Assert.Null(saved.Top);
        Assert.Equal(other.Bars, vm.SelectedBottom!.Bars);
        Assert.Equal(other.Bars!.Count, vm.Steel!.Bars.Where(b => b.Bottom).Sum(b => b.Quantity));

        // De volta à automática, o arquivo fica sem armadura gravada nessa posição.
        vm.SelectedBottom = vm.BottomOptions[0];
        Assert.Null(ReinforcementEdits.Of(_s.Vm.Session.Document, 1)?.Bottom);
    }

    [AvaloniaFact]
    public void Insufficient_bars_show_where_steel_is_missing()
    {
        var vm = Open(ConcreteModuleTests.Model(), 1);
        (vm.BottomCount, vm.BottomDiameter) = ("2", "8");
        vm.ApplyBarsCommand.Execute(null);
        Assert.False(vm.ChartOk);
        Assert.StartsWith("Falta aço: Embaixo", vm.ChartText, StringComparison.Ordinal);
        Assert.Equal(new BarSet(2, 0.008), vm.SelectedBottom!.Bars); // a gravada que não cobre também está na lista
    }

    [AvaloniaFact]
    public void Beam_drawing_range_holds_the_bars_that_enter_the_support()
    {
        // Viga 98 do João (14 × 35, 1,30 m): as barras passam do nó para dentro do pilar ou do vão vizinho e saíam do quadro.
        var vm = Open(Frame(), 1);
        var steel = vm.Steel!;
        Assert.True(steel.Bars.Min(b => b.Start) < 0);
        var (from, to) = ConcreteElevationView.Range(1.30, steel.Bars, steel);
        Assert.True(from <= steel.Bars.Min(b => b.Start));
        Assert.True(to >= Math.Min(1.30 * 1.25, steel.Bars.Max(b => b.End)) - 1e-9);
        Shot(vm, "viga-130");
    }

    [AvaloniaFact]
    public void Column_lists_every_combination_with_the_worst_first_and_swaps_bars()
    {
        var vm = Open(Frame(), 11);
        Assert.True(vm.IsColumn);
        Assert.Equal(2, vm.Interactions.Count);
        Assert.Equal("ELU 1", vm.SelectedInteraction!.Combination);
        Assert.True(vm.ChartOk, vm.ChartText);
        Shot(vm, "pilar");

        var more = vm.BottomOptions.Last(o => o.Bars is not null);
        var before = vm.Interaction!.Points[0].Utilization;
        vm.SelectedBottom = more;
        Assert.Equal(more.Bars, ReinforcementEdits.Of(_s.Vm.Session.Document, 11)!.Longitudinal);
        Assert.True(vm.Interaction!.Points[0].Utilization < before);
    }
}
