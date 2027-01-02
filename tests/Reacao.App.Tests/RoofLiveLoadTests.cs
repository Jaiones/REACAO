using Reacao.Core.Model;
using Xunit;

namespace Reacao.App.Tests;

/// <summary>
/// Sobrecarga de cobertura do gerador de galpão pela inclinação (ABNT NBR 6120:2019, 6.4): vão de 10 m com a cumeeira 0,1 m
/// acima do beiral dá 0,1 / 5 = 2 %, e a carga é a máxima, 0,5 kN/m² (antes ia 0,25 kN/m² em qualquer telhado). O galpão de
/// 10 % do ShedFromScratchTests segue com 0,25 kN/m².
/// </summary>
public sealed class RoofLiveLoadTests : IDisposable
{
    private readonly Shell _s = new();

    public void Dispose() => _s.Dispose();

    [Fact]
    public void Nearly_flat_shed_roof_gets_the_full_live_load()
    {
        var vm = _s.Vm;
        vm.Registry.Run("file.new");
        vm.Registry.Run("model.generators");
        var g = vm.Generators!;
        g.Kind = g.Kinds.Single(k => k.Key == "shed");
        g.ShedSpanText = "10";
        g.ShedBaysText = "2x5";
        g.ShedEaveText = "5";
        g.ShedRidgeText = "5,1";
        Assert.True(g.Generate(), g.Summary);
        Assert.EndsWith(_s.L.Format("gen.shed.roofLive", 0.5.ToString("0.##", _s.L.Culture)), g.Message, StringComparison.Ordinal);
        var d = vm.Session.Document;
        var live = d.LoadCases.Single(c => c.Name == "Sobrecarga de uso").Loads.OfType<PanelLoad>().ToList();
        Assert.Equal(2, live.Count);
        Assert.All(live, l => Assert.Equal(-0.5, l.Value, 9));
    }
}
