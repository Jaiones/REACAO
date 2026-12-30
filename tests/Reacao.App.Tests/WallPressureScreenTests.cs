using Avalonia.Controls;
using Avalonia.Headless;
using Avalonia.Headless.XUnit;
using Avalonia.Media.Imaging;
using Reacao.Core.IO;
using Reacao.Core.Model;
using Reacao.Editor.Editing;
using Xunit;

namespace Reacao.App.Tests;

/// <summary>Tela Cargas > Empuxo em parede: só entra nas paredes selecionadas, e o erro diz qual campo.</summary>
public sealed class WallPressureScreenTests : IDisposable
{
    private readonly Shell _s = new();

    public void Dispose() => _s.Dispose();

    [AvaloniaFact]
    public void Selected_wall_gets_the_pressure()
    {
        var m = new StructuralModel();
        var c25 = Reacao.Catalogs.CoreAdapters.ToCoreMaterial(Reacao.Catalogs.Materials.Concrete.FromFck(25));
        m.AddNode(1, 0, 5, 0);
        m.SetPlate(new Plate(1, [new(0, 0, 0), new(4, 0, 0), new(4, 0, 3), new(0, 0, 3)], 0.15, c25, 0.5) { Kind = PlateKind.Wall });
        m.SetPlate(new Plate(2, [new(0, 0, 3), new(4, 0, 3), new(4, 5, 3), new(0, 5, 3)], 0.12, c25, 0.5));
        _s.Vm.Session.OpenJson(ModelFile.ToJson(m));
        Assert.True(_s.Vm.Registry.Run("loads.wallPressure"));
        var vm = _s.Vm.WallPressure!;
        IEnumerable<PlatePressure> Loads() => _s.Vm.Session.Document.LoadCases.SelectMany(c => c.Loads).OfType<PlatePressure>();

        _s.Vm.Interaction.Selection = SelectionSet.Of(plates: [2]);
        vm.ApplyCommand.Execute(null); // laje não recebe
        Assert.Empty(Loads());

        _s.Vm.Interaction.Selection = SelectionSet.Of(plates: [1, 2]);
        vm.K = "abc";
        vm.ApplyCommand.Execute(null);
        Assert.Empty(Loads());
        Assert.StartsWith("K precisa", vm.Message);

        (vm.K, vm.Surcharge) = ("0,5", "10");
        vm.ApplyCommand.Execute(null);
        Assert.Equal(0.5 * (10 + 18 * 3), Math.Abs(Assert.Single(Loads()).At(0)), 9);
        Assert.Contains("32 kN/m²", vm.Message);
        _s.Vm.Session.History.Undo();
        Assert.Empty(Loads());

        vm.Kind = vm.Kinds[1];
        vm.Level = "2,5";
        vm.ApplyCommand.Execute(null);
        Assert.Equal(25, Math.Abs(Assert.Single(Loads()).At(0)), 9);
        Assert.Contains("cota 2,5 m", Reacao.App.ViewModels.LoadText.Describe(Loads().Single(), Reacao.App.Localization.Localizer.Instance));

        var w = new Window { Width = 900, Height = 520, Content = new Reacao.App.Views.Panes.WallPressureView { DataContext = vm } };
        foreach (var kind in vm.Kinds)
        {
            vm.Kind = kind;
            w.Show();
            if (Environment.GetEnvironmentVariable("REACAO_SCREENSHOTS") is { Length: > 0 } shots && w.CaptureRenderedFrame() is { } frame)
                frame.Save(Path.Combine(shots, $"empuxo-{(kind.Value ? "agua" : "terra")}.png"), new PngBitmapEncoderOptions());
        }

        w.Close();
    }
}
