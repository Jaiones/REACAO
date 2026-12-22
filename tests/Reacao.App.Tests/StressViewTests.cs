using Reacao.Catalogs;
using Reacao.Catalogs.Profiles;
using Xunit;

namespace Reacao.App.Tests;

// Vista das tensões: a viga W 460 x 52,0 de 6 m sob 20 kN/m (ProfileSwapTests) tem σ = qL²/8/W_x no meio do vão
// (Hibbeler, Resistência dos Materiais, 7. ed., 2010, cap. 6); a escala vai até esse valor e o botão desliga.
public sealed class StressViewTests : IDisposable
{
    private readonly Shell _s = new();

    public void Dispose() => _s.Dispose();

    [Fact]
    public void Stresses_color_the_beam_and_toggle_off()
    {
        _s.Vm.Session.OpenJson(GroupOptimizeTests.Beams());
        _s.Vm.RunAnalysisNow();
        var wx = ProfileCatalogs.Gerdau.TryFind("W 460 x 52,0", out var p) ? p.Properties.Wx : 0;

        Assert.True(_s.Vm.Registry.Run("results.stresses"));

        var expected = 20.0 * 36 / 8 / wx;
        Assert.Equal(expected, _s.Vm.Display.StressLegend!.Value, expected * 1e-3);
        Assert.Equal(2, _s.Vm.Display.MemberColorOverride!.Count);
        Assert.Contains("MPa", _s.Vm.Display.MemberHoverNotes![1], StringComparison.Ordinal);
        Assert.True(_s.Vm.ResultsView.DesignView);

        Assert.True(_s.Vm.Registry.Run("results.stresses"));
        Assert.Null(_s.Vm.Display.StressLegend);
        Assert.Null(_s.Vm.Display.MemberColorOverride);
    }
}
