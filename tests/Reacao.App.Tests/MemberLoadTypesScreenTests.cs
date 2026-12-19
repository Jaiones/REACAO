using Reacao.Editor.Editing;
using Xunit;

namespace Reacao.App.Tests;

/// <summary>Carga em barra pela tela: momento distribuído e diferença de temperatura entre faces (roadmap 5.4c).</summary>
public sealed class MemberLoadTypesScreenTests : IDisposable
{
    private readonly Shell _s = new();

    public void Dispose() => _s.Dispose();

    [Fact]
    public void Gradient_is_local_y_or_z_and_distributed_moment_has_a_range()
    {
        var o = _s.Vm.Tools.Options;
        Assert.Equal(8, o.LoadTypeTiles.Count);

        o.PickLoadTileCommand.Execute(o.LoadTypeTiles.Single(t => Equals(t.Value, MemberLoadType.TemperatureGradient)));
        Assert.Equal(LoadAxes.Local, o.LoadAxes);
        Assert.False(o.ShowAxes);
        Assert.Equal(4, o.DirectionTiles.Count); // ±y e ±z
        Assert.Equal("°C", o.ValueUnit);
        Assert.Equal(MemberLoadType.TemperatureGradient, o.LoadSpec.Type);

        o.PickLoadTileCommand.Execute(o.LoadTypeTiles.Single(t => Equals(t.Value, MemberLoadType.DistributedMoment)));
        Assert.True(o.ShowAxes);
        Assert.Equal(6, o.DirectionTiles.Count);
        Assert.True(o.IsTrapezoidal);
        Assert.Equal("kN·m/m", o.ValueUnit);
        Assert.NotNull(o.LoadSpec.End);
    }
}
