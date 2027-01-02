using Reacao.App.ViewModels;
using Reacao.Core.IO;
using Reacao.Core.Model;
using Reacao.Editor.Editing;
using Xunit;

namespace Reacao.App.Tests;

// Aba da sapata corrida da janela de Fundações: alvenaria com carga digitada, dimensionar, gravar sem perder os resultados e desfazer.
public sealed class StripFootingsTabTests
{
    [Fact]
    public void Masonry_strip_is_sized_saved_and_undone_without_dropping_results()
    {
        using var s = new Shell();
        s.Vm.Session.OpenJson(PileGroupsTabTests.RaftJson());
        s.Vm.RunAnalysisNow();
        Assert.True(s.Vm.Registry.Run("model.foundations"));
        var p = s.Vm.Foundations!.Strips;

        p.SizeCommand.Execute(null); // faltam o comprimento e o solo
        Assert.NotEqual("", p.Error);
        (p.Length, p.Soil, p.Fill) = ("15", "100", "0,5");
        p.SizeCommand.Execute(null);
        Assert.NotEqual("", p.Error); // falta a carga
        p.Dead = "30";
        p.SizeCommand.Execute(null);
        Assert.Equal("", p.Error);
        Assert.Equal(("0,45", "0,2"), (p.B, p.H));
        Assert.All(p.Checks, c => Assert.True(c.Ok));
        Assert.Empty(s.Vm.Session.Document.StripFootings);

        p.SaveCommand.Execute(null);
        var f = Assert.Single(s.Vm.Session.Document.StripFootings);
        Assert.Equal((0.45, 30.0), (f.B, f.Dead));
        Assert.NotNull(f.Main);
        Assert.Equal(ResultsState.Available, s.Vm.Results); // gravar a sapata não derruba o cálculo
        Assert.NotEmpty(p.Checks); // nem esconde a verificação

        p.B = "0,4";
        p.CheckCommand.Execute(null);
        Assert.Contains(p.Checks, c => !c.Ok);

        p.DeleteCommand.Execute(null);
        Assert.Empty(p.Items);
        s.Vm.Session.History.Undo();
        Assert.Single(p.Items);
    }

    [Fact]
    public void Supports_under_a_strip_count_as_founded()
    {
        var c30 = new Material("C30", 26e6, 25, 13e6) { Kind = MaterialKind.CastInPlaceConcrete };
        var m = new StructuralModel();
        for (var i = 0; i <= 8; i++)
            m.AddSupport(Support.Fixed(m.AddNode(i + 1, i * 0.5, 0, 0)));
        m.SetPlate(new Plate(1, [new(0, 0, 0), new(4, 0, 0), new(4, 0, 3), new(0, 0, 3)], 0.15, c30, 0.5) { Kind = PlateKind.Wall });
        var g = new LoadCase("G", includeSelfWeight: true) { Nature = LoadNature.Permanent };
        g.Add(new PlateLineLoad(1, new(0, 0, 3), new(4, 0, 3), -40));
        m.AddLoadCase(g);
        m.AddCombination("ELS", (g, 1.0));
        m.AddCombination("ELU", (g, 1.4));
        using var s = new Shell();
        s.Vm.Session.OpenJson(ModelFile.ToJson(m));
        s.Vm.RunAnalysisNow();
        s.Vm.Interaction.Selection = SelectionSet.Empty with { Plates = [1] };
        Assert.True(s.Vm.Registry.Run("model.foundations"));
        var p = s.Vm.Foundations!.Strips;

        p.FromSelectionCommand.Execute(null);
        Assert.Equal(("1", "4", false), (p.Wall, p.Length, p.IsMasonry));
        p.Soil = "150";
        p.SizeCommand.Execute(null);
        Assert.Equal("", p.Error);
        Assert.All(p.Checks, c => Assert.True(c.Ok));
        p.SaveCommand.Execute(null);

        s.Vm.Foundations.GenerateFootingsCommand.Execute(null);
        Assert.Empty(s.Vm.Session.Document.Foundations); // os apoios da parede já têm a sapata corrida
    }

    [Avalonia.Headless.XUnit.AvaloniaFact]
    public void Tab_shows_the_section()
    {
        var dir = Path.Combine(Path.GetTempPath(), "reacao-ui-" + Guid.NewGuid().ToString("N"));
        var vm = new ViewModels.MainWindowViewModel(Localization.Localizer.Instance,
            new Settings.UserSettingsStore(Path.Combine(dir, "settings.json")), (App)Avalonia.Application.Current!);
        var main = new Views.MainWindow { DataContext = vm, Width = 1600, Height = 940 };
        main.Show();
        vm.Session.OpenJson(PileGroupsTabTests.RaftJson());
        vm.Registry.Run("model.foundations");
        var p = vm.Foundations!.Strips;
        (p.Dead, p.Live, p.Length, p.Soil, p.Fill) = ("25", "5", "12", "120", "0,4");
        (p.Edge, p.TieSpacing, p.TieSpan) = (p.Edges[1], "3", "3");
        p.SizeCommand.Execute(null);
        p.SaveCommand.Execute(null);
        Assert.Equal("", p.Error);
        Assert.NotEqual("", p.TieText);
        Assert.NotNull(vm.Session.Document.StripFootings[0].Tie!.Bars);
        p.TieInner = "cinco";
        p.CheckCommand.Execute(null);
        Assert.NotEqual("", p.Error);
        p.TieInner = "SC7"; // não existe: Gravar recusa
        p.SaveCommand.Execute(null);
        Assert.Contains("7", p.Error);

        var module = main.OwnedWindows.Single();
        var tabs = Avalonia.VisualTree.VisualExtensions.GetVisualDescendants(module).OfType<Avalonia.Controls.TabControl>().First();
        tabs.SelectedIndex = tabs.ItemCount - 2;
        Avalonia.Threading.Dispatcher.UIThread.RunJobs();
        Avalonia.Headless.AvaloniaHeadlessPlatform.ForceRenderTimerTick();
        Assert.Contains(Avalonia.VisualTree.VisualExtensions.GetVisualDescendants(module), v => v is Modules.Fundacoes.StripSectionView { IsEffectivelyVisible: true });
        var shots = Environment.GetEnvironmentVariable("REACAO_SCREENSHOTS");
        if (!string.IsNullOrEmpty(shots) && Avalonia.Headless.HeadlessWindowExtensions.CaptureRenderedFrame(module) is { } frame)
        {
            Directory.CreateDirectory(shots);
            frame.Save(Path.Combine(shots, "sapata-corrida.png"), new Avalonia.Media.Imaging.PngBitmapEncoderOptions());
        }

        module.Close();
        main.Close();
    }
}
