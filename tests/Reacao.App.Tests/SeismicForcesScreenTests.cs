using Reacao.Codes.Seismic;
using Reacao.Core.IO;
using Reacao.Core.Model;
using Reacao.Editor.Results;
using Xunit;

namespace Reacao.App.Tests;

// 7.2b na tela de sismo: forças horizontais equivalentes da NBR 15421:2006 (seção 9).
public sealed class SeismicForcesScreenTests : IDisposable
{
    private readonly Shell _s = new();

    public void Dispose() => _s.Dispose();

    // a_g = 0,10g, terreno D (Tabela 3: C_a = 1,6), categoria I (I = 1), pórtico de concreto intermediário (Tabela 6: R = 5).
    // Outras estruturas, h_n = 6 m: T_a = 0,0488·6^0,75 = 0,187 s (9.2). C_s = 2,5·1,6·0,10/5 = 0,08, abaixo do teto
    // (a_gs1/g)/(T·R/I) (9.1); H = 0,08·200 = 16 kN; T ≤ 0,5 s dá k = 1, F = w·h/Σw·h·H = 16·300/900 e 16·600/900 (9.3).
    [Fact]
    public void Computes_period_base_shear_and_forces_per_level()
    {
        _s.Vm.Session.OpenJson(ModelFile.ToJson(new StructuralModel()));
        Assert.True(_s.Vm.Registry.Run("loads.seismic"));
        var v = _s.Vm.Seismic!;
        v.GroundAcceleration = "0,10";
        v.Site = v.Sites.Single(x => x.Value == SiteClass.D);
        v.System = v.Systems.Single(x => x.Value.Id == "portico-concreto-intermediario");
        Assert.Equal(PeriodSystem.Other, v.ElfSystem!.Value);
        v.Elevations = "3; 100\n6; 100";
        v.ComputeForcesCommand.Execute(null);

        Assert.Equal("", v.ForceError);
        Assert.Equal("T_a = 0,187 s; T = 0,187 s; C_s = 0,08; W = 200 kN; H = 16 kN; k = 1.", v.ForceSummary);
        Assert.Equal(["5,33", "10,67"], v.ForceRows.Select(r => r.Force));

        // Período modal acima de C_up·T_a (zona 2: C_up = 1,7, Tabela 10) é limitado: T = 1,7·0,187 = 0,318 s.
        v.ModalPeriod = "1";
        v.ComputeForcesCommand.Execute(null);
        Assert.StartsWith("T_a = 0,187 s; T = 0,318 s;", v.ForceSummary);

        v.Elevations = "3; x";
        v.ComputeForcesCommand.Execute(null);
        Assert.NotEqual("", v.ForceError);
        Assert.Empty(v.ForceRows);
    }

    // Exemplo completo: os pavimentos saem das cotas do modelo e os pesos das massas da modal; o período vem do modo 1.
    [Fact]
    public async Task Fills_levels_weights_and_modal_period_from_the_model()
    {
        await _s.Vm.OpenExampleAsync(Reacao.App.ViewModels.MainWindowViewModel.FullExample);
        await _s.Vm.RunModeAnalysisAsync(ResultKind.Mode);
        Assert.True(_s.Vm.Registry.Run("loads.seismic"));
        var v = _s.Vm.Seismic!;
        v.FillFromModelCommand.Execute(null);

        Assert.Equal("", v.ForceError);
        var lines = v.Elevations.Split('\n', StringSplitOptions.TrimEntries | StringSplitOptions.RemoveEmptyEntries);
        Assert.NotEmpty(lines);
        Assert.All(lines, l => Assert.True(double.Parse(l.Split(';')[1].Trim().Replace(',', '.'), System.Globalization.CultureInfo.InvariantCulture) >= 0));
        var mode1 = _s.Vm.LastResults.States.First(s => s.Kind == ResultKind.Mode).Mode!.Period!.Value;
        Assert.Equal(mode1, double.Parse(v.ModalPeriod.Replace(',', '.'), System.Globalization.CultureInfo.InvariantCulture), 3);

        v.ComputeForcesCommand.Execute(null);
        Assert.Equal("", v.ForceError);
        Assert.Equal(lines.Length, v.ForceRows.Count);
    }
}
