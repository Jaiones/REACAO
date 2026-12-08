using Reacao.Editor.Scene;
using Xunit;

namespace Reacao.Editor.Tests;

/// <summary>Cota dinâmica (tela de 08/12, item 1): comprimento digitado na direção do cursor, como no CYPE 3D.</summary>
public sealed class DynamicDimensionTests
{
    private static readonly WorkPlane Plan = WorkPlane.Horizontal(3);

    [Fact]
    public void A_single_number_is_the_length_toward_the_cursor()
    {
        var from = new Vec3(1, 1, 3);
        var p = CoordinateInput.Parse("2,5", Plan, from, new Vec3(1, 4, 3)).Point!.Value;
        Assert.Equal((1, 3.5, 3), (p.X, p.Y, p.Z), (x, y) => Math.Abs(x.Item1 - y.Item1) + Math.Abs(x.Item2 - y.Item2) + Math.Abs(x.Item3 - y.Item3) < 1e-12);

        // Na vertical (pilar a partir do nó), também.
        var up = CoordinateInput.Parse("0.859", Plan, from, new Vec3(1, 1, 7)).Point!.Value;
        Assert.Equal(3.859, up.Z, 12);

        // Cursor em cima do ponto: sem direção. Sem cursor, "1,5" segue sendo o ponto (1; 5) no plano.
        Assert.Equal("coord.error.direction", CoordinateInput.Parse("2", Plan, from, from).ErrorKey);
        Assert.Equal(5, CoordinateInput.Parse("1,5", Plan, from).Point!.Value.Y, 12);
        // Com separador ou @, a regra antiga vale mesmo com cursor.
        Assert.Equal(4, CoordinateInput.Parse("@0;3", Plan, from, new Vec3(9, 9, 3)).Point!.Value.Y, 12);
    }

    [Fact]
    public void Measure_gives_length_and_angle_in_the_plane_or_against_it()
    {
        var (len, ang) = CoordinateInput.Measure(new Vec3(0, 0, 3), new Vec3(3, 3, 3), Plan);
        Assert.Equal(Math.Sqrt(18), len, 12);
        Assert.Equal(45, ang, 9);
        Assert.Equal(90, CoordinateInput.Measure(new Vec3(0, 0, 3), new Vec3(0, 0, 4), Plan).Angle, 9);
    }
}

/// <summary>Os quatro modos da entrada dinâmica (tela de 08/12 à noite, item 2).</summary>
public sealed class DynamicInputModeTests
{
    private static readonly WorkPlane Elevation = WorkPlane.FrontAt(0); // eixos X e Z

    [Theory]
    [InlineData(DynamicInputMode.Length, new[] { "2" }, 3.0, 0.0, 0.0)]
    [InlineData(DynamicInputMode.LengthAngle, new[] { "2", "90" }, 1.0, 0.0, 2.0)]
    [InlineData(DynamicInputMode.Displacement, new[] { "1,5", "", "-1" }, 2.5, 0.0, -1.0)]
    [InlineData(DynamicInputMode.Coordinates, new[] { "4", "5", "6" }, 4.0, 5.0, 6.0)]
    public void Each_mode_gives_its_point(DynamicInputMode mode, string[] values, double x, double y, double z)
    {
        var r = DynamicInput.Place(mode, values, new Vec3(1, 0, 0), new Vec3(9, 0, 0), Elevation);
        var p = r.Point!.Value;
        Assert.Equal(x, p.X, 9);
        Assert.Equal(y, p.Y, 9);
        Assert.Equal(z, p.Z, 9);
        Assert.Equal(values.Length, DynamicInput.Fields(mode).Count);
    }

    [Fact]
    public void Errors_name_the_problem()
    {
        Assert.Equal("coord.error.empty", DynamicInput.Place(DynamicInputMode.Length, [""], Vec3.Zero, Vec3.UnitX, Elevation).ErrorKey);
        Assert.Equal("coord.error.number", DynamicInput.Place(DynamicInputMode.LengthAngle, ["2", "x"], Vec3.Zero, null, Elevation).ErrorKey);
        Assert.Equal("coord.error.noPrevious", DynamicInput.Place(DynamicInputMode.Displacement, ["1", "", ""], null, null, Elevation).ErrorKey);
    }
}

/// <summary>Caixas de entrada nas unidades de exibição (pedido do consolidador): o que se digita volta para m.</summary>
public sealed class TypedUnitsTests
{
    [Fact]
    public void Typed_lengths_follow_the_display_unit()
    {
        var cm = new DisplayUnits(Length: LengthUnit.Centimeter);
        Assert.Equal(0.01, cm.MetersPerUnit, 12);
        Assert.Equal(2.5, cm.ToBase(250, Quantity.Length), 12);
        Assert.Equal(9.80665, new DisplayUnits(Force: ForceUnit.TonneForce).ToBase(1, Quantity.Force), 9);

        var plan = WorkPlane.Horizontal(0);
        var p = CoordinateInput.Parse("300; 150; 0", plan, null, metersPerUnit: 0.01).Point!.Value;
        Assert.Equal((3.0, 1.5), (p.X, p.Y));
        var polar = CoordinateInput.Parse("@200<90", plan, new Vec3(1, 1, 0), metersPerUnit: 0.01).Point!.Value;
        Assert.Equal(3, polar.Y, 9);
        var len = CoordinateInput.Parse("50", plan, Vec3.Zero, Vec3.UnitX, 0.01).Point!.Value;
        Assert.Equal(0.5, len.X, 12);
        var angle = DynamicInput.Place(DynamicInputMode.LengthAngle, ["100", "90"], Vec3.Zero, null, plan, 0.01).Point!.Value;
        Assert.Equal(1, angle.Y, 9); // o ângulo continua em graus
    }
}
