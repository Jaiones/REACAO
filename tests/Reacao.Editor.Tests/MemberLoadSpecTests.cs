using Reacao.Core.Model;
using Reacao.Editor.Document;
using Reacao.Editor.Editing;
using Xunit;

namespace Reacao.Editor.Tests;

// Janela visual de carga em barra: a descrição vira as cargas do núcleo (sem cálculo novo).
public class MemberLoadSpecTests
{
    private static Member Beam() => ModelBridge.FromModel(SampleModels.Frame()).Members[2]; // 5 m

    [Fact]
    public void Direction_and_sense_give_the_core_direction_and_sign()
    {
        var gravity = new MemberLoadSpec { Axes = LoadAxes.Global, Axis = 2, Sign = -1, Value = 8 };
        var u = Assert.IsType<MemberUniformLoad>(gravity.Build(Beam()));
        Assert.Equal(LoadDirection.GlobalZ, u.Direction);
        Assert.Equal(-8, u.Value);

        var local = new MemberLoadSpec { Axes = LoadAxes.Local, Axis = 1, Sign = 1, Value = 3, Projected = true };
        var l = Assert.IsType<MemberUniformLoad>(local.Build(Beam()));
        Assert.Equal(LoadDirection.LocalY, l.Direction);
        Assert.Equal(3, l.Value);
        Assert.False(l.Projected); // projeção só vale em eixos globais
    }

    [Fact]
    public void Trapezoid_and_point_use_relative_or_absolute_positions()
    {
        var trap = new MemberLoadSpec { Type = MemberLoadType.Trapezoidal, Value = 2, EndValue = 6, Start = 0.2, End = 0.8 };
        var t = Assert.IsType<MemberDistributedLoad>(trap.Build(Beam()));
        Assert.Equal(-2, t.StartValue);
        Assert.Equal(-6, t.EndValue);
        Assert.Equal(1.0, t.StartPosition, 9);
        Assert.Equal(4.0, t.EndPosition!.Value, 9);

        var point = new MemberLoadSpec { Type = MemberLoadType.Point, Value = 10, Start = 1.5, RelativePositions = false };
        Assert.Equal(1.5, Assert.IsType<MemberPointLoad>(point.Build(Beam())).Position);
        Assert.NotNull(point with { Start = 7 } is var bad ? bad.Check(5) : null);

        var moment = new MemberLoadSpec { Type = MemberLoadType.Moment, Axis = 1, Sign = 1, Value = 4, Start = 0.5 };
        Assert.Equal(LoadDirection.GlobalY, Assert.IsType<MemberPointMoment>(moment.Build(Beam())).Direction);

        var temp = new MemberLoadSpec { Type = MemberLoadType.Temperature, Sign = 1, Value = 15 };
        Assert.Equal(15, Assert.IsType<MemberTemperatureLoad>(temp.Build(Beam())).Uniform);
    }

    [Fact]
    public void Edit_skips_members_where_the_span_does_not_fit()
    {
        var d = ModelBridge.FromModel(SampleModels.Frame());
        var h = new DocumentHistory(d);
        var key = d.LoadCases[0].Key;
        var before = d.LoadCases[0].Loads.Count;
        // 4 m absolutos: cabe na viga de 5 m, não nos pilares de 3 m.
        h.Execute(DrawEdits.AddMemberLoads(key, [1, 2, 3], new MemberLoadSpec { Type = MemberLoadType.Point, Value = 1, Start = 4, RelativePositions = false }));
        Assert.Equal(before + 1, h.Current.LoadCases[0].Loads.Count);
    }

    [Fact]
    public void Palette_gives_distinct_colors_and_repeats_after_ten()
    {
        Assert.Equal(10, Enumerable.Range(0, 10).Select(CasePalette.Of).Distinct().Count());
        Assert.Equal(CasePalette.Of(0), CasePalette.Of(10));
        Assert.StartsWith("#FF", CasePalette.Hex(3), StringComparison.Ordinal);
    }

    [Fact]
    public void Distributed_moment_and_temperature_gradient_from_the_screen()
    {
        var beam = Beam();
        var dm = new MemberLoadSpec { Type = MemberLoadType.DistributedMoment, Axes = LoadAxes.Local, Axis = 0, Sign = -1, Value = 2, EndValue = 4, Start = 0.2, End = 0.8 };
        Assert.Null(dm.Check(beam.Length));
        var m = Assert.IsType<MemberDistributedMoment>(dm.Build(beam));
        Assert.Equal((LoadDirection.LocalX, -2.0, -4.0, 1.0, 4.0), (m.Direction, m.StartValue, m.EndValue, m.StartPosition, m.EndPosition!.Value));

        // Diferença de 10 °C entre as faces de uma seção de 50 cm de altura em z: gradiente 10/0,5 = 20 °C/m (Martha, 4.3.1.2).
        var rect = beam.With(section: new Section("Ret 20x50", 0.1, 0.2 * Math.Pow(0.5, 3) / 12, 0.5 * Math.Pow(0.2, 3) / 12, 0, 0, 0));
        var tz = new MemberLoadSpec { Type = MemberLoadType.TemperatureGradient, Axes = LoadAxes.Local, Axis = 2, Sign = 1, Value = 10 };
        var t = Assert.IsType<MemberTemperatureLoad>(tz.Build(rect));
        Assert.Equal((0.0, 0.0), (t.Uniform, t.GradientY));
        Assert.Equal(20, t.GradientZ, 9); // sem retângulo envolvente: h = √(12·I/A), exato no retângulo
        var ty = Assert.IsType<MemberTemperatureLoad>((tz with { Axis = 1, Sign = -1 }).Build(
            beam.With(section: rect.Section with { Bounds = new SectionBounds(-0.1, 0.1, -0.25, 0.25) })));
        Assert.Equal(-50, ty.GradientY, 9); // 10 °C / 0,2 m, face −y mais quente
    }
}
