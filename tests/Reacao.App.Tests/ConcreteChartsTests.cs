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
            m.AddSupport(new Support(m.GetNode(i + 1), [false, true, false, false, false, false])); // travado fora do plano do pórtico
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
    public void Beam_drawing_shows_the_whole_beam_from_any_span()
    {
        // Viga 98 do João (14 × 35, 1,30 m) com o balanço vizinho: as barras passam do nó e saíam do quadro ou cortadas nele.
        var vm = Open(Frame(), 1);
        var run = vm.BeamRun!;
        Assert.Equal([1, 2], run.Spans.Select(s => s.Member));
        var (from, to) = ConcreteElevationView.Range(run);
        Assert.True(from < 0 && from <= run.Bars.Min(b => b.Bar.Start));
        Assert.True(to >= 2.30 - 1e-9 && to >= run.Bars.Max(b => b.Bar.End));
        Assert.All(vm.Bars, b => Assert.Contains(run.Bars, r => r.Bar.Mark == b.Mark)); // a tabela e o desenho com os mesmos números
        Shot(vm, "viga-130");

        vm = Open(Frame(), 2);
        Assert.Equal(run.Bars.Select(ConcreteElevationView.Callout), vm.BeamRun!.Bars.Select(ConcreteElevationView.Callout));
        Assert.Equal(run.Stirrups.Select(ConcreteElevationView.Callout), vm.BeamRun.Stirrups.Select(ConcreteElevationView.Callout));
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
