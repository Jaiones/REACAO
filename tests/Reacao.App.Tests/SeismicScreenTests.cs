using Avalonia;
using Avalonia.Controls;
using Avalonia.Headless;
using Avalonia.Headless.XUnit;
using Avalonia.VisualTree;
using Reacao.App.Localization;
using Reacao.App.Settings;
using Reacao.App.ViewModels;
using Reacao.App.Views;
using Reacao.Core.IO;
using Reacao.Core.Model;
using Reacao.Editor.Document;
using Xunit;
using Keys = Reacao.Codes.Seismic.Nbr15421Spectrum.Keys;

namespace Reacao.App.Tests;

// 7.2d: tela de sismo. NBR 15421:2006 com a_g = 0,10g, terreno D (Tabela 3: C_a = 1,6), categoria II (I = 1,25, 7.2) e
// pórtico de concreto intermediário (Tabela 6: R = 5, C_d = 4,5): no patamar (6.3) S_a = 2,5·C_a·a_g, e o caso gravado
// leva a escala I/R = 0,25 (10.2).
public sealed class SeismicScreenTests : IDisposable
{
    private readonly Shell _s = new();

    public void Dispose() => _s.Dispose();

    [Fact]
    public void Saves_the_nbr_case_with_scale_and_parameters_and_reads_it_back()
    {
        _s.Vm.Session.OpenJson(ModelFile.ToJson(new StructuralModel()));
        Assert.True(_s.Vm.Registry.Run("loads.seismic"));
        var v = _s.Vm.Seismic!;
        v.GroundAcceleration = "0,10";
        Assert.Equal("Zona sísmica 2", v.ZoneHint);
        v.Site = v.Sites.Single(x => x.Value == Codes.Seismic.SiteClass.D);
        v.Category = v.Categories.Single(x => x.Value == 2);
        v.System = v.Systems.Single(x => x.Value.Id == "portico-concreto-intermediario");
        v.FactorY = "0,3";

        // Gráfico: 201 pontos de 0 a 4 s; o pico (patamar) toca o topo do quadro.
        Assert.Equal(201, v.Chart.Count);
        Assert.Equal(0, v.Chart.Min(p => p.Y), 9);
        Assert.Equal("Pico 0,981 m/s², já com a escala 0,25.", v.ChartCaption);
        v.SaveCommand.Execute(null);
        Assert.Equal("", v.Error);

        var sc = _s.Vm.Session.Document.SeismicCases.Single();
        Assert.Equal("Sismo", sc.Name);
        Assert.Equal(0.3, sc.FactorY);
        var t = Assert.IsType<TabulatedSpectrum>(sc.Spectrum);
        Assert.Equal(0.25, t.Scale, 12);
        Assert.Equal(0.25 * 2.5 * 1.6 * 0.10 * 9.80665, t.Acceleration(0.3), 9);
        Assert.Equal("4.5", t.Source![Keys.DisplacementAmplification]);
        Assert.Equal("1.25", t.Source[Keys.Importance]);
        Assert.Single(v.Cases);
        Assert.Contains("Cd = 4,5", v.Cases[0].Description);

        // Gravado no arquivo e de volta; editar relê os campos; gravar com o mesmo nome troca o caso.
        var back = ModelFile.FromJson(ModelFile.ToJson(ModelBridge.ToModel(_s.Vm.Session.Document)));
        Assert.Equal(0.25, ((TabulatedSpectrum)back.SeismicCases.Single().Spectrum).Scale, 12);
        v.ClearCommand.Execute(null);
        Assert.Equal("Sismo 2", v.Name);
        v.EditCommand.Execute(v.Cases[0]);
        Assert.Equal("Sismo", v.Name);
        Assert.Equal(2, v.Category!.Value);
        Assert.Equal("portico-concreto-intermediario", v.System!.Value.Id);
        Assert.Equal(Codes.Seismic.SiteClass.D, v.Site!.Value);
        v.FactorZ = "0,5";
        v.SaveCommand.Execute(null);
        Assert.Equal(0.5, _s.Vm.Session.Document.SeismicCases.Single().FactorZ);

        v.RemoveCommand.Execute(v.Cases[0]);
        Assert.Empty(_s.Vm.Session.Document.SeismicCases);
        _s.Vm.Registry.Run("edit.undo");
        Assert.Single(v.Cases);
    }

    [Fact]
    public void User_points_are_saved_with_scale_one_and_bad_input_is_refused()
    {
        _s.Vm.Session.OpenJson(ModelFile.ToJson(new StructuralModel()));
        _s.Vm.Registry.Run("loads.seismic");
        var v = _s.Vm.Seismic!;
        v.Code = v.Codes[1];
        v.Points = "0; 1\n0,5; 2,5\n2; 0,8";
        v.GroundAcceleration = "9"; // ignorado sem norma
        v.SaveCommand.Execute(null);
        Assert.Equal("", v.Error);
        var t = (TabulatedSpectrum)_s.Vm.Session.Document.SeismicCases.Single().Spectrum;
        Assert.Equal(1, t.Scale);
        Assert.Null(t.Source);
        Assert.Equal(2.5, t.Acceleration(0.5));

        Assert.True(v.HasChart);
        v.Points = "0; 1\n0; 2";
        Assert.False(v.HasChart); // períodos não crescem: sem curva
        v.SaveCommand.Execute(null);
        Assert.NotEmpty(v.Error);
        v.Code = v.Codes[0];
        v.GroundAcceleration = "0,2";
        v.SaveCommand.Execute(null);
        Assert.Equal(_s.L["seismic.error.ag"], v.Error);
        v.GroundAcceleration = "0,05";
        v.FactorX = v.FactorY = v.FactorZ = "0";
        v.SaveCommand.Execute(null);
        Assert.Equal(_s.L["seismic.error.factors"], v.Error);
        Assert.Single(_s.Vm.Session.Document.SeismicCases);
    }
}

/// <summary>A tela de sismo desenha os campos e a lista dos casos.</summary>
public class SeismicViewTests
{
    [AvaloniaFact]
    public void Seismic_view_shows_fields_and_saved_case()
    {
        var dir = Path.Combine(Path.GetTempPath(), "reacao-ui-" + Guid.NewGuid().ToString("N"));
        var vm = new MainWindowViewModel(Localizer.Instance, new UserSettingsStore(Path.Combine(dir, "settings.json")), (App)Application.Current!);
        var window = new MainWindow { DataContext = vm, Width = 1600, Height = 940 };
        window.Show();
        vm.Session.OpenJson(ModelFile.ToJson(new StructuralModel()));
        vm.Registry.Run("loads.seismic");
        vm.Seismic!.SaveCommand.Execute(null);
        Avalonia.Threading.Dispatcher.UIThread.RunJobs();
        AvaloniaHeadlessPlatform.ForceRenderTimerTick();

        var texts = window.GetVisualDescendants().OfType<TextBlock>().Where(t => t.IsEffectivelyVisible).Select(t => t.Text ?? "").ToList();
        Assert.Contains("Classe do terreno (6.2)", texts);
        Assert.Contains(texts, t => t.StartsWith("NBR 15421: zona 1"));

        window.Close();
    }
}
