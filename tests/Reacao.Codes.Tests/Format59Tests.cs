using System.Text.Json.Nodes;
using Reacao.Core.IO;
using Reacao.Core.Model;

namespace Reacao.Codes.Tests;

/// <summary>Formatos 59 (ADR 0281), seção da viga alavanca da sapata de divisa, e 63 (ADR 0287), as barras de cima curtas dela.</summary>
public class Format59Tests
{
    [Fact]
    public void Lever_beam_section_round_trips_and_is_left_out_without_it()
    {
        var m = new StructuralModel();
        m.AddSupport(Support.Fixed(m.AddNode(1, 0, 0, 0)));
        m.AddSupport(Support.Fixed(m.AddNode(2, 4, 0, 0)));
        var f = new Foundation(1, FoundationKind.EdgeFooting, [new(1, 0.3, 0.3)], 2, 1.5, 0.6, 0.05, 30_000) { SoilPressure = 300, LeverNode = 2, OffsetX = 0.85 };
        m.Foundations = [f];
        var without = ModelFile.ToJson(m);
        Assert.DoesNotContain("leverBeam", without);
        var old = JsonNode.Parse(without)!.AsObject();
        old["format"] = 58;
        Assert.Null(Assert.Single(ModelFile.FromJson(old.ToJsonString()).Foundations).LeverBeam);

        m.Foundations = [f with { LeverBeam = new(0.35, 0.8), Bars = [new(LeverPositions.Top, 0.02, 4), new(LeverPositions.TopShort, 0.02, 3) { Length = 1.85 }, new(LeverPositions.EdgeStirrups, 0.008, 2, 0.1)] }];
        var read = Assert.Single(ModelFile.FromJson(ModelFile.ToJson(m)).Foundations);
        Assert.Equal(new LeverSection(0.35, 0.8), read.LeverBeam);
        Assert.Equal(m.Foundations[0].Bars!, read.Bars!);
    }
}
