using Reacao.Core.IO;
using Reacao.Core.Model;
using Reacao.Editor.Editing;
using Xunit;

namespace Reacao.App.Tests;

// Aba das estacas em grupo da janela de Fundações: criar pela seleção, calcular, verificar e desfazer.
public sealed class PileGroupsTabTests
{
    internal static string RaftJson()
    {
        var c30 = new Material("C30", 26_838_405, 25, 26_838_405 / 2.4) { Kind = MaterialKind.CastInPlaceConcrete };
        var m = new StructuralModel();
        m.SetPlate(new Plate(1, [new(0, 0, 0), new(4, 0, 0), new(4, 4, 0), new(0, 4, 0)], 0.8, c30, 0.5) { LocalAxisX = new Vector3(1, 0, 0) });
        var id = 1;
        foreach (var (x, y) in new[] { (1.0, 1.0), (3.0, 1.0), (3.0, 3.0), (1.0, 3.0) })
            m.AddSupport(new Support(m.AddNode(id++, x, y, 0), [true, true, true, false, false, false]));
        var top = m.AddNode(11, 2, 2, 3);
        m.AddMember(new Member(1, m.AddNode(10, 2, 2, 0), top, new Section("30x30", 0.09, 6.75e-4, 6.75e-4, 1.14e-3), c30));
        var q = new LoadCase("Q");
        q.Add(new NodalLoad(top, 0, 0, -1000));
        m.AddLoadCase(q);
        m.AddCombination("ELS", (q, 1.0));
        m.AddCombination("ELU", (q, 1.4));
        return ModelFile.ToJson(m);
    }

    [Fact]
    public void Group_is_created_from_the_selection_checked_and_undone()
    {
        using var s = new Shell();
        s.Vm.Session.OpenJson(RaftJson());
        s.Vm.Interaction.Selection = SelectionSet.Empty with { Nodes = [1, 2, 3, 4] };
        Assert.True(s.Vm.Registry.Run("model.foundations"));
        var p = s.Vm.Foundations!.PileGroups;

        p.FromSelectionCommand.Execute(null);
        p.SaveCommand.Execute(null); // faltam os números
        Assert.NotEqual("", p.Error);
        (p.Diameter, p.Radius, p.Interaction, p.Vertical, p.Horizontal, p.Capacity) = ("0,3", "10", "0,8", "100000", "10000", "200");
        p.SaveCommand.Execute(null);
        Assert.Equal("", p.Error);
        var g = Assert.Single(s.Vm.Session.Document.PileGroups);
        Assert.Equal([1, 2, 3, 4], g.Nodes);
        Assert.Equal(200, g.Capacity);
        Assert.Equal(100_000, s.Vm.Session.Document.Supports[1].Springs[2]);
        Assert.False(s.Vm.Session.Document.Supports[1].Fixes[2]); // o apoio rígido vira mola

        s.Vm.RunAnalysisNow();
        p.CheckCommand.Execute(null);
        Assert.Equal(4, p.Rows.Count);
        Assert.All(p.Rows, r => Assert.False(r.Ok)); // 250 kN contra 200
        Assert.Contains(p.Checks, c => !c.Ok);

        // Mudar só a carga admissível fica no mesmo grupo e limpa a verificação velha.
        p.Capacity = "400";
        p.SaveCommand.Execute(null);
        Assert.Equal(400, Assert.Single(s.Vm.Session.Document.PileGroups).Capacity);
        Assert.Empty(p.Rows);

        p.DeleteCommand.Execute(null);
        Assert.Empty(s.Vm.Session.Document.PileGroups);
        Assert.Empty(p.Groups);
        s.Vm.Session.History.Undo();
        Assert.Single(p.Groups);
    }

    [Avalonia.Headless.XUnit.AvaloniaFact]
    public void Tab_shows_the_piles_and_the_trail()
    {
        var dir = Path.Combine(Path.GetTempPath(), "reacao-ui-" + Guid.NewGuid().ToString("N"));
        var vm = new ViewModels.MainWindowViewModel(Localization.Localizer.Instance,
            new Settings.UserSettingsStore(Path.Combine(dir, "settings.json")), (App)Avalonia.Application.Current!);
        var main = new Views.MainWindow { DataContext = vm, Width = 1600, Height = 940 };
        main.Show();
        vm.Session.OpenJson(RaftJson());
        vm.Registry.Run("model.foundations");
        var p = vm.Foundations!.PileGroups;
        (p.Nodes, p.Diameter, p.Radius, p.Interaction, p.Vertical, p.Horizontal, p.Capacity) = ("1, 2, 3, 4", "0,3", "10", "0,8", "100000", "10000", "400");
        p.SaveCommand.Execute(null);
        vm.RunAnalysisNow();
        p.CheckCommand.Execute(null);
        Assert.Equal(4, p.Rows.Count);

        var module = main.OwnedWindows.Single();
        var tabs = Avalonia.VisualTree.VisualExtensions.GetVisualDescendants(module).OfType<Avalonia.Controls.TabControl>().First();
        tabs.SelectedIndex = tabs.ItemCount - 1;
        Avalonia.Threading.Dispatcher.UIThread.RunJobs();
        Avalonia.Headless.AvaloniaHeadlessPlatform.ForceRenderTimerTick();
        Assert.Contains(Avalonia.VisualTree.VisualExtensions.GetVisualDescendants(module), v => v is Modules.Fundacoes.PileGroupsView { IsEffectivelyVisible: true });
        var shots = Environment.GetEnvironmentVariable("REACAO_SCREENSHOTS");
        if (!string.IsNullOrEmpty(shots) && Avalonia.Headless.HeadlessWindowExtensions.CaptureRenderedFrame(module) is { } frame)
        {
            Directory.CreateDirectory(shots);
            frame.Save(Path.Combine(shots, "estacas.png"), new Avalonia.Media.Imaging.PngBitmapEncoderOptions());
        }

        module.Close();
        main.Close();
    }
}
