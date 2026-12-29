using Avalonia.Headless;
using Avalonia.Headless.XUnit;
using Avalonia.Media.Imaging;
using Avalonia.VisualTree;
using Reacao.App.Localization;
using Reacao.App.Modules.Concreto;
using Reacao.Catalogs;
using Reacao.Catalogs.Materials;
using Reacao.Catalogs.Sections;
using Reacao.Core.Model;
using Reacao.Editor.Document;
using Reacao.Editor.Editing;
using Xunit;

namespace Reacao.App.Tests;

/// <summary>Aba Escadas: escolher a escada do modelo mostra o corte com as barras, a tabela e o resultado (as contas estão em StairDetailTests).</summary>
public sealed class StairSectionViewTests
{
    [AvaloniaFact]
    public void The_stair_of_the_model_shows_its_section_bars_and_result()
    {
        var run = new StairRun(1, new(0, 0, 0), new(0, 4.52, 1.75), 1.2, 10, 0.18) { StartLanding = 1.2, EndLanding = 0.8, BarDiameter = 0.010 };
        var thin = new StairRun(2, new(3, 0, 0), new(3, 4.2, 2.8), 1.2, 16, 0.10);
        var model = new StructuralModel();
        foreach (var (id, y, z) in new[] { (1, 0.0, 0.0), (2, 4.52, 1.75) })
            model.AddMember(new Member(id, model.AddNode(2 * id, -1, y, z), model.AddNode(2 * id + 1, 2, y, z), new RectangleSection(0.15, 0.40).ToCoreSection(), Concrete.FromFck(25).ToCoreMaterial()));
        var beams = ModelBridge.FromModel(model);
        var d = StairEdits.Set(thin, "Escadas", "Uso").Apply(StairEdits.Set(run, "Escadas", "Uso").Apply(beams));
        var vm = new ConcreteModuleViewModel(Localizer.Instance);
        vm.Refresh(d);
        Assert.Equal(1, vm.SelectedStair!.Id);
        Assert.Equal(["N1", "N2", "N3", "N4", "N5", "N6"], vm.StairBars.Select(b => b.Mark));
        Assert.True(vm.SelectedStair.Ok, vm.StairCheckText);

        var window = new Avalonia.Controls.Window { Width = 1240, Height = 900, Content = new ConcreteModuleView { DataContext = vm } };
        window.Show();
        window.GetVisualDescendants().OfType<Avalonia.Controls.TabControl>().First().SelectedIndex = 3;
        Avalonia.Threading.Dispatcher.UIThread.RunJobs();
        AvaloniaHeadlessPlatform.ForceRenderTimerTick();
        var frame = window.CaptureRenderedFrame()!;
        if (Environment.GetEnvironmentVariable("REACAO_SCREENSHOTS") is { Length: > 0 } dir)
            frame.Save(Path.Combine(dir, "escada-corte.png"), new PngBitmapEncoderOptions());
        window.Close();

        vm.SelectedStair = vm.Stairs[1];
        Assert.False(vm.SelectedStair.Ok); // 10 cm em 4,2 m de vão
    }
}
