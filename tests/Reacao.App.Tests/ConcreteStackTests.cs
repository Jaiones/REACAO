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

// Aba Prumada (pedido do João em 28/12): o pilar inteiro, da fundação ao topo, com a emenda entre os lances.
public sealed class ConcreteStackTests : IDisposable
{
    private readonly Shell _s = new();

    public void Dispose() => _s.Dispose();

    // Dois pilares de três lances de 3 m com viga em cada piso. O da esquerda (11, 12 e 13) passa de 20 × 40 para 20 × 30 no
    // último lance e nasce numa sapata; o da direita (21 a 23) é 20 × 30 inteiro. Os números não seguem a altura de propósito.
    private static string Frame(double roof = -10)
    {
        var c25 = Concrete.FromFck(25).ToCoreMaterial();
        var m = new StructuralModel();
        for (var i = 0; i < 4; i++)
        {
            m.AddNode(10 + i, 0, 0, 3 * i);
            m.AddNode(20 + i, 5, 0, 3 * i);
        }

        foreach (var foot in new[] { 10, 20 })
            m.AddSupport(new Support(m.GetNode(foot), [true, true, true, true, true, true]));
        var q = new LoadCase("Q");
        void Column(int id, int foot, double h) => m.AddMember(new Member(id, m.GetNode(foot), m.GetNode(foot + 1), new RectangleSection(0.20, h).ToCoreSection(), c25)
            { Design = new MemberDesign { Role = MemberRole.Column } });
        Column(13, 10, 0.40);
        Column(12, 11, 0.40);
        Column(11, 12, 0.30);
        for (var i = 0; i < 3; i++)
        {
            Column(21 + i, 20 + i, 0.30);
            m.AddMember(new Member(1 + i, m.GetNode(11 + i), m.GetNode(21 + i), new RectangleSection(0.14, 0.40).ToCoreSection(), c25)
                { Design = new MemberDesign { Role = MemberRole.Beam } });
            q.Add(new MemberUniformLoad(m.GetMember(1 + i), LoadDirection.GlobalZ, i == 2 ? roof : -10));
            q.Add(new NodalLoad(m.GetNode(11 + i), Fz: -100));
            foreach (var node in new[] { 11 + i, 21 + i }) // travado fora do plano em cada piso
                m.AddSupport(new Support(m.GetNode(node), [false, true, false, false, false, false]));
        }

        m.AddLoadCase(q);
        m.AddCombination("ELU 1", (q, 1.4));
        m.AddCombination(new LoadCombination("ELS", [(q, 1.0)]) { Kind = CombinationKind.ServiceQuasiPermanent }); // a sapata é verificada no solo com serviço
        m.Foundations = [new Foundation(7, FoundationKind.Footing, [new FoundationColumn(10, 0.20, 0.40)], 1.8, 1.8, 0.5, 0.04, 25_000) { SoilPressure = 300 }];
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
        foreach (var (w, h) in new[] { (911, 480), (1240, 760), (1500, 1080) })
        {
            var window = new Avalonia.Controls.Window { Width = w, Height = h, Content = new ConcreteModuleView { DataContext = vm } };
            window.Show();
            window.CaptureRenderedFrame()?.Save(Path.Combine(shots, $"{name}-{w}.png"), new PngBitmapEncoderOptions());
            window.Close();
        }
    }

    // Vento que levanta a cobertura abre o nó de cima: as barras inclinadas do canto de dentro aparecem no último lance, da mesma cor das esperas.
    [AvaloniaFact]
    public void Inclined_bars_of_an_opening_roof_corner_show_in_the_last_lift()
    {
        var vm = Open(Frame(roof: 15), 11);
        vm.OpenStackCommand.Execute(null);
        var last = vm.StackRows[0].Stack.Lifts[^1];
        Assert.Equal(11, last.MemberId);
        Assert.True(last.Bars.Count(b => b.Mark == "N6") >= 2);
        Assert.DoesNotContain(vm.StackRows[0].Stack.Lifts[0].Bars, b => b.Mark == "N6");
        Shot(vm, "prumada-canto-que-abre");
    }

    [AvaloniaFact]
    public void Stack_goes_from_the_top_lift_to_the_foundation_and_tells_what_changes_at_the_splice()
    {
        var vm = Open(Frame(), 12);
        Assert.Empty(vm.StackRows); // só calcula com a aba à vista
        vm.OpenStackCommand.Execute(null);

        Assert.Equal((ConcreteModuleViewModel.ColumnsTab, ConcreteModuleViewModel.StackView), (vm.TabIndex, vm.ColumnTabIndex));
        Assert.Equal(2, vm.Stacks.Count);
        Assert.Equal([13, 12, 11], vm.SelectedStack!.Members);
        Assert.Equal([11, 12, 13, 0], vm.StackRows.Select(r => r.Member));
        var (top, middle, low, foundation) = (vm.StackRows[0], vm.StackRows[1], vm.StackRows[2], vm.StackRows[3]);
        Assert.All(vm.StackRows, r => Assert.True(r.Ok, r.Title + r.Failures));
        Assert.Equal("", top.Joint);
        Assert.True(middle.JointChanges);
        Assert.Contains("seção 20 × 40 → 20 × 30", middle.Joint, StringComparison.Ordinal);
        Assert.False(low.JointChanges, low.Joint);
        Assert.False(foundation.IsLift);
        Assert.StartsWith("Esperas: precisam de", foundation.Bars, StringComparison.Ordinal);
        Assert.All(vm.StackRows.Take(3), r => Assert.Equal(r.Interaction!.Points[0].Combination, r.Worst));
        Shot(vm, "prumada");

        // O desenho usa as barras do Revit: a espera do lance de baixo entra no de cima, e as da sapata, no primeiro.
        var stack = low.Stack;
        Assert.True(stack.Lifts[0].Bars.Max(b => b.Points.Max(p => p.Z)) > stack.Lifts[1].Bottom + 0.2);
        Assert.Equal(stack.Lifts[0].Detail!.Bars.Count, stack.Starters.Count);
        Assert.Equal(0.40, stack.Lifts[0].To - stack.Lifts[0].From, 6);
        Assert.Equal(0.30, stack.Lifts[2].To - stack.Lifts[2].From, 6);

        // Voltar a um pilar já visto não refaz o detalhamento, que num prédio leva segundos.
        vm.SelectedStack = vm.Stacks[1];
        vm.SelectedStack = vm.Stacks[0];
        Assert.Same(stack.Lifts[0].Detail, vm.StackRows[2].Stack.Lifts[0].Detail);
    }

    [AvaloniaFact]
    public void Lift_shows_the_same_numbers_as_the_element_tab_and_follows_the_edit()
    {
        var vm = Open(Frame(), 12);
        vm.OpenStackCommand.Execute(null);
        vm.EditLiftCommand.Execute(vm.StackRows[1]);
        Assert.Equal((ConcreteModuleViewModel.ColumnsTab, ConcreteModuleViewModel.LiftView), (vm.TabIndex, vm.ColumnTabIndex));
        Assert.Equal(12, vm.SelectedMember!.Id);

        vm.SelectedBottom = vm.BottomOptions.Last(o => o.Bars is not null);
        var saved = ReinforcementEdits.Of(_s.Vm.Session.Document, 12)!.Longitudinal!;
        var used = vm.Interaction!.Points[0].Utilization;
        vm.OpenStackCommand.Execute(null);

        var row = vm.StackRows.Single(r => r.Member == 12);
        Assert.Equal((saved.Count, saved.Diameter), (row.Section!.Value.Count, row.Section.Value.Diameter));
        Assert.EndsWith("editada à mão", row.Bars, StringComparison.Ordinal);
        Assert.EndsWith("automática", vm.StackRows[0].Bars, StringComparison.Ordinal);
        Assert.Equal(used, row.Stack.Lifts[1].Utilization, 9);

        // Barras de menos: a linha reprova e diz o porquê.
        vm.EditLiftCommand.Execute(row);
        (vm.BottomCount, vm.BottomDiameter) = ("4", "10");
        vm.ApplyBarsCommand.Execute(null);
        vm.OpenStackCommand.Execute(null);
        row = vm.StackRows.Single(r => r.Member == 12);
        Assert.Equal(row.Failures.Length > 0, !row.Ok);
        Assert.False(row.Ok);
        Assert.False(vm.StackOk);
    }

    [AvaloniaFact]
    public void Columns_and_beams_have_their_own_tab_and_keep_the_last_choice()
    {
        var vm = Open(Frame(), 2);
        Assert.Equal(ConcreteModuleViewModel.BeamsTab, vm.TabIndex);
        Assert.Equal([1, 2, 3], vm.Members.Select(m => m.Id));
        Assert.Equal(2, vm.SelectedMember!.Id);

        vm.TabIndex = ConcreteModuleViewModel.ColumnsTab;
        Assert.All(vm.Members, m => Assert.True(m.IsColumn));
        vm.SelectedMember = vm.Members.Single(m => m.Id == 22);
        vm.TabIndex = ConcreteModuleViewModel.BeamsTab;
        Assert.Equal(2, vm.SelectedMember!.Id);

        // As listas das duas abas não se atropelam com a janela aberta.
        var window = new Avalonia.Controls.Window { Width = 1240, Height = 760, Content = new ConcreteModuleView { DataContext = vm } };
        window.Show();
        for (var tab = 0; tab < 8; tab++)
        {
            vm.TabIndex = tab;
            Avalonia.Threading.Dispatcher.UIThread.RunJobs();
            Assert.Equal(tab, vm.TabIndex);
            if (tab < 2)
                Assert.Equal(tab == 0 ? 22 : 2, vm.SelectedMember?.Id);
            if (Environment.GetEnvironmentVariable("REACAO_SCREENSHOTS") is { Length: > 0 } shots)
                window.CaptureRenderedFrame()?.Save(Path.Combine(shots, $"aba-{tab}.png"), new PngBitmapEncoderOptions());
        }

        window.Close();
    }

    [AvaloniaFact]
    public void Without_results_the_tab_asks_for_the_analysis()
    {
        _s.Vm.Session.OpenJson(Frame());
        _s.Vm.OpenConcreteElement(12);
        var vm = _s.Vm.ConcreteModule!;
        vm.OpenStackCommand.Execute(null);
        Assert.Empty(vm.StackRows);
        Assert.False(vm.StackOk);
        Assert.NotEmpty(vm.StackText);
    }
}
