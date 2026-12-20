using Reacao.App.Modules.Fundacoes;
using Reacao.Codes.Concrete;
using Reacao.Codes.Concrete.Foundations;
using Reacao.Core.IO;
using Reacao.Core.Model;
using Reacao.Editor.Editing;
using Xunit;

namespace Reacao.App.Tests;

// ADR 0131, parte 1: janela de Fundações com a sapata isolada rígida; os números são os de SpreadFooting
// (conferidos em SpreadFootingTests da frente Concreto), aqui só a ligação da tela com eles.
public sealed class FoundationsModuleTests : IDisposable
{
    private readonly Shell _s = new();

    public void Dispose() => _s.Dispose();

    private FoundationsViewModel Open()
    {
        var m = new StructuralModel();
        var steel = new Material("S", 200e6, 0.3, 78.5);
        var n1 = m.AddNode(1, 0, 0, 0);
        var n2 = m.AddNode(2, 0, 0, 3);
        var n3 = m.AddNode(3, 5, 0, 3);
        var n4 = m.AddNode(4, 5, 0, 0);
        var s = new Section("P", 0.01, 1e-4, 1e-4, 1e-6);
        m.AddMember(new Member(1, n1, n2, s, steel));
        m.AddMember(new Member(2, n2, n3, s, steel));
        m.AddMember(new Member(3, n3, n4, s, steel));
        m.AddSupport(new Support(n1, [true, true, true, true, true, true]));
        m.AddSupport(new Support(n4, [true, true, true, true, true, true]));
        var q = new LoadCase("Q");
        q.Add(new MemberUniformLoad(m.GetMember(2), LoadDirection.GlobalZ, -40));
        m.AddLoadCase(q);
        m.AddCombination("ELS", (q, 1.0));
        m.AddCombination("ELU", (q, 1.4));
        _s.Vm.Session.OpenJson(ModelFile.ToJson(m));
        _s.Vm.Interaction.Selection = SelectionSet.Empty with { Nodes = [1] };
        Assert.True(_s.Vm.Registry.Run("model.foundations"));
        return _s.Vm.Foundations!;
    }

    [Fact]
    public void Brings_the_node_reactions_and_checks_soil_ties_and_diagonal_compression()
    {
        var f = Open();
        Assert.Equal("1", f.Node);
        f.FromModelCommand.Execute(null);
        Assert.Equal(_s.L["foundations.error.noResults"], f.Error);

        _s.Vm.RunAnalysisNow();
        f.FromModelCommand.Execute(null);
        Assert.Equal("", f.Error);
        Assert.Equal(new[] { ("ELS", false), ("ELU", true) }, f.Loads.Select(l => (l.Name, l.Ultimate)));
        var n = double.Parse(f.Loads[0].N, _s.L.Culture);
        Assert.Equal(40 * 5 / 2.0, n, 1); // pórtico simétrico: metade da carga em cada pilar

        f.CheckCommand.Execute(null);
        Assert.Equal("", f.Error);
        var soil = f.Checks.Single(c => c.Combination == "ELS" && c.Item == _s.L["foundations.check.soil"]);
        var ma = double.Parse(f.Loads[0].Ma, _s.L.Culture);
        var mb = double.Parse(f.Loads[0].Mb, _s.L.Culture);
        var expected = SpreadFooting.SoilPressure(n, ma, mb, 2.0, 1.6)?.Max ?? SpreadFooting.SoilPressureBiaxial(n, ma, mb, 2.0, 1.6)!.Value.Max;
        Assert.Equal(expected.ToString("0.0", _s.L.Culture), soil.Value);
        Assert.True(soil.Ok);

        var nd = double.Parse(f.Loads[1].N, _s.L.Culture);
        var tie = SpreadFooting.Tie(nd, 2.0, 0.4, 0.55)!.Value;
        Assert.StartsWith(tie.ToString("0.0", _s.L.Culture) + " kN", f.Checks.Single(c => c.Item == _s.L["foundations.check.tie.a"]).Value);
        var (tauSd, tauRd2) = SpreadFooting.ColumnFaceShear(nd, 2.0, 1.6, 0.4, 0.2, 0.55, new ConcreteDesignParameters(25));
        var shear = f.Checks.Single(c => c.Item == _s.L["foundations.check.shear"]);
        Assert.Equal((tauSd.ToString("0.0", _s.L.Culture), tauRd2.ToString("0.0", _s.L.Culture)), (shear.Value, shear.Limit));
        Assert.Equal(_s.L["foundations.ok"], f.Summary);
    }

    [Fact]
    public void Typed_loads_flag_soil_overload_flexible_footing_and_bad_input()
    {
        var f = Open();
        f.AddLoadCommand.Execute(null);
        f.Loads[0].N = "2000";
        f.CheckCommand.Execute(null);
        Assert.False(f.Checks.Single(c => c.Item == _s.L["foundations.check.soil"]).Ok); // 625 kPa contra 300
        Assert.Equal(_s.L.Format("foundations.fail", 1), f.Summary);

        f.H = "0,3"; // (2,0 − 0,4)/3 = 0,53 > 0,3
        f.CheckCommand.Execute(null);
        Assert.StartsWith(_s.L["foundations.flexible"], f.Summary);

        f.A = "x";
        f.CheckCommand.Execute(null);
        Assert.Equal(_s.L["foundations.error.number"], f.Error);
        Assert.Empty(f.Checks);

        f.A = "2,0";
        f.RemoveLoadCommand.Execute(f.Loads[0]);
        f.CheckCommand.Execute(null);
        Assert.Equal(_s.L["foundations.error.noLoads"], f.Error);
    }
}

public class FoundationsWindowTests
{
    [Avalonia.Headless.XUnit.AvaloniaFact]
    public void Module_opens_in_its_own_window()
    {
        var dir = Path.Combine(Path.GetTempPath(), "reacao-ui-" + Guid.NewGuid().ToString("N"));
        var vm = new ViewModels.MainWindowViewModel(Localization.Localizer.Instance,
            new Settings.UserSettingsStore(Path.Combine(dir, "settings.json")), (App)Avalonia.Application.Current!);
        var main = new Views.MainWindow { DataContext = vm, Width = 1600, Height = 940 };
        main.Show();
        vm.Registry.Run("model.foundations");
        vm.Foundations!.AddLoadCommand.Execute(null);
        vm.Foundations.Loads[0].N = "900";
        vm.Foundations.CheckCommand.Execute(null);
        vm.Registry.Run("model.foundations"); // a mesma janela
        Avalonia.Threading.Dispatcher.UIThread.RunJobs();

        var module = main.OwnedWindows.Single();
        Assert.Equal("Fundações", module.Title);
        Avalonia.Headless.AvaloniaHeadlessPlatform.ForceRenderTimerTick();
        var shots = Environment.GetEnvironmentVariable("REACAO_SCREENSHOTS");
        if (!string.IsNullOrEmpty(shots) && Avalonia.Headless.HeadlessWindowExtensions.CaptureRenderedFrame(module) is { } frame)
        {
            Directory.CreateDirectory(shots);
            frame.Save(Path.Combine(shots, "fundacoes.png"), new Avalonia.Media.Imaging.PngBitmapEncoderOptions());
        }

        module.Close();
        main.Close();
    }
}
