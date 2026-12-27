using Reacao.Interop.Revit;
using Xunit;

namespace Reacao.Interop.Tests;

public class RevitConnectionSizesTests
{
    private static Dictionary<string, object> Of(string type, Dictionary<string, double> values) =>
        RevitConnectionSizes.Of(new RevitConnection(1, type, [1, 2], new RevitPoint(0, 0, 0), values, new Dictionary<string, string>())).ToDictionary(p => p.Name, p => p.Value);

    [Fact]
    public void Base_plate_uses_total_sizes_and_the_catalog_anchor()
    {
        // As medidas que a placa tomou no Revit 2026 em 26/12/2026: 25 x 183 x 367 mm, 4 chumbadores a 287 x 103 mm.
        var p = Of("Base plate", new() { ["plate.thickness"] = 0.025, ["plate.width"] = 0.183, ["plate.height"] = 0.367, ["anchor.diameter"] = 0.019,
            ["anchor.pitch"] = 0.287, ["anchor.columns"] = 2, ["anchor.gauge"] = 0.103, ["weld.leg"] = 0.006 });
        Assert.Equal((1, 25.0, 367.0, 183.0), (p["BaseLayout"], p["BaseThickness"], p["BaseLength"], p["BaseWidth"]));
        Assert.Equal((2, 287.0, 2, 103.0), (p["RowNumber"], p["RowInterDist"], p["ColumnNumber"], p["ColumnInterDist"]));
        Assert.Equal(("US Hooked Anchors", 19.05, 6.0), (p["AnchorType"], p["AnchorDiameter"], p["WeldWebValue"]));
    }

    [Fact]
    public void End_plate_rows_go_in_up_to_three_groups()
    {
        // Chapa de 173 x 322 mm que passa 90 mm da viga de 207: primeira linha a 45 mm da borda, as outras 98,4 e 100,2 abaixo.
        Dictionary<string, double> values = new() { ["plate.thickness"] = 0.016, ["plate.height"] = 0.322, ["plate.above"] = 0.09, ["bolt.diameter"] = 0.02,
            ["bolt.gauge"] = 0.1, ["bolt.edge"] = 0.0365, ["bolt.end"] = 0.045, ["bolt.1.z"] = 0.1485, ["bolt.2.z"] = 0.0501, ["bolt.3.z"] = -0.0501 };
        var p = Of("Single side end plate", values);
        Assert.Equal((90.0, 45.0, 98.4, 100.2, 78.4), (p["LayoutDist"], p["EdgeDistance"], p["Dist2FirstGr"], p["Dist2SecGr"], p["EndDistance"]));
        Assert.Equal((1, 1, 1), (p["NoBoltsGr1"], p["NoBoltsGr2"], p["NoBoltsGr3"]));

        // Quatro linhas: as duas do meio num grupo só, com o passo delas.
        (values["bolt.2.z"], values["bolt.3.z"], values["bolt.4.z"]) = (0.06, -0.03, -0.12);
        p = Of("Single side end plate", values);
        Assert.Equal((1, 2, 1, 90.0, 90.0), (p["NoBoltsGr1"], p["NoBoltsGr2"], p["NoBoltsGr3"], p["SpacingGr2"], p["Dist2SecGr"]));
    }

    [Fact]
    public void Lap_purlin_plate_places_the_far_bolts_by_the_lap()
    {
        var p = Of("Lap purlin plate", new() { ["plate.thickness"] = 0.0063, ["bolt.diameter"] = 0.012, ["bolt.rows"] = 2, ["bolt.pitch"] = 0.04, ["bolt.edge"] = 0.025,
            ["bolt.end"] = 0.025, ["bolt.1.x"] = 0.035, ["bolt.2.x"] = 0.035, ["bolt.3.x"] = -0.125, ["bolt.4.x"] = -0.125 });
        Assert.Equal((70.0, 125.0, 2, 40.0, 25.0), (p["HorizontalDistance"], p["DistanceGroup1"], p["NumBolts"], p["VertIntermDist"], p["EdgeDist"]));
    }

    [Fact]
    public void Purlin_plate_stands_with_one_bolt_over_the_other()
    {
        // Chapa 6,3 x 120 x 145 com 2 parafusos a 40 mm, a 35 mm do eixo do banzo: como ficou no Revit 2026 em 26/12/2026.
        var p = Of("Single purlin plate", new() { ["plate.thickness"] = 0.0063, ["plate.width"] = 0.12, ["plate.height"] = 0.145, ["bolt.diameter"] = 0.012, ["bolt.rows"] = 2, ["bolt.pitch"] = 0.04,
            ["bolt.end"] = 0.025, ["bolt.1.x"] = 0.035 });
        Assert.Equal((0, 6.3, 12.0, 60.0, 25.0), (p["CreateRib"], p["CleatThick"], p["BoltDiameter1"], p["EdgeDist"], p["EdgeDist2"]));
        Assert.Equal((2, 1, 40.0, 1, 80.0, -35.0), (p["NumBolts"], p["VertLayout"], p["VertIntermDist"], p["HorizLayout"], Math.Round((double)p["VertStartDistGr1"], 6), p["CleatOffsetHor"]));
    }

    [Fact]
    public void A325_goes_to_the_metric_bolts_and_the_other_steels_are_reported()
    {
        Dictionary<string, double> values = new() { ["plate.thickness"] = 0.0063, ["bolt.diameter"] = 0.016, ["bolt.rows"] = 1, ["bolt.columns"] = 2, ["bolt.gauge"] = 0.05, ["bolt.end"] = 0.03 };
        RevitConnection Brace(string grade) => new(1, "Gusset plate at one diagonal", [1, 2], new RevitPoint(0, 0, 0), values, new Dictionary<string, string> { ["bolt.grade"] = grade });
        Assert.Contains(("GDBoltsStandard", (object)"ASTM A325M"), RevitConnectionSizes.Of(Brace("ASTM F3125 A325")));
        Assert.Null(RevitConnectionSizes.Difference(Brace("ASTM F3125 A325")));
        Assert.DoesNotContain(RevitConnectionSizes.Of(Brace("ASTM A307")), p => p.Name == "GDBoltsStandard");
        Assert.Contains("A307", RevitConnectionSizes.Difference(Brace("ASTM A307")), StringComparison.Ordinal);
        Assert.Equal("Cartela, ASTM A307", RevitConnectionSizes.BoltName(Brace("ASTM A307")));
    }

    /// <summary>Conferido no Revit 2026: com estes valores a chapa da ligação 569 do galpão sai com os 190 x 100 mm do cálculo.</summary>
    [Fact]
    public void Gusset_takes_the_width_of_the_design()
    {
        var g = Of("Gusset plate at one diagonal", new() { ["plate.thickness"] = 0.008, ["bolt.diameter"] = 0.016, ["bolt.rows"] = 1, ["bolt.columns"] = 2, ["bolt.gauge"] = 0.05, ["bolt.end"] = 0.035,
            ["plate.side"] = 0.0246, ["plate.gap"] = 0.012083 });
        Assert.Equal((3, 24.6, 24.6, 12.083), (g["Chamfer"], g["Projection1"], g["Projection2"], g["DistBtwBeams"]));
    }

    [Fact]
    public void Beam_welded_to_the_flange_goes_without_backing_bars_and_the_weld_is_reported()
    {
        var beam = new RevitConnection(1, "Moment connection", [1, 2], new RevitPoint(0, 0, 0), new Dictionary<string, double> { ["weld.leg"] = 0.006 }, new Dictionary<string, string>());
        Assert.Contains(("TopBackingBar", (object)0), RevitConnectionSizes.Of(beam));
        Assert.Contains("filete de 6 mm", RevitConnectionSizes.Difference(beam), StringComparison.Ordinal);
    }

    [Fact]
    public void Without_sizes_the_connection_keeps_the_revit_ones()
    {
        Assert.Empty(Of("Base plate", []));
        Assert.Empty(Of("Double tube brace gusset", new() { ["plate.thickness"] = 0.01 }));
    }
}
