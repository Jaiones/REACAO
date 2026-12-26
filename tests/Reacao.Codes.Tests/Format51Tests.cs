using Reacao.Core.IO;
using Reacao.Core.Model;

namespace Reacao.Codes.Tests;

/// <summary>Formato 51 (ADR 0275): armadura negativa, cobrimento dela e armadura transversal da laje (steel deck).</summary>
public class Format51Tests
{
    private static StructuralModel Model(SlabSystem system)
    {
        var m = new StructuralModel();
        var concrete = new Material("C30", 30.67e6, 25, 12.78e6);
        m.SetPlate(new Plate(1, [new Vector3(0, 0, 3), new Vector3(6, 0, 3), new Vector3(6, 4, 3), new Vector3(0, 4, 3)], 0.14, concrete, 0.5)
        {
            System = system,
        });
        return m;
    }

    private static readonly SlabSystem Deck = new(SlabType.SteelDeck) { Direction = new Vector3(1, 0, 0), Topping = 0.09, Composite = true, Product = "MF-75 0,80" };

    [Fact]
    public void RebarFieldsRoundTripInSiUnits()
    {
        // Ø10 c/ 15 = 5,24 cm²/m = 5,24e-4 m²/m; cobrimento 20 mm; tela Q-92 = 0,92 cm²/m
        var json = ModelFile.ToJson(Model(Deck with { NegativeRebar = 5.24e-4, NegativeCover = 0.02, TransverseRebar = 0.92e-4 }));
        Assert.Contains("\"negativeRebar\": 0.000524", json);
        Assert.Contains("\"negativeCover\": 0.02", json);
        var sys = ModelFile.FromJson(json).Plates.Single().System!;
        Assert.Equal((5.24e-4, 0.02, 0.92e-4), (sys.NegativeRebar!.Value, sys.NegativeCover!.Value, sys.TransverseRebar!.Value));
        Assert.Empty(sys.Validate("Laje"));
    }

    [Fact]
    public void NullFieldsStayOutOfTheFile()
    {
        var json = ModelFile.ToJson(Model(Deck));
        Assert.DoesNotContain("negativeRebar", json);
        Assert.DoesNotContain("transverseRebar", json);
        Assert.Null(ModelFile.FromJson(json).Plates.Single().System!.NegativeCover);
    }

    [Fact]
    public void BadValuesAreReported()
    {
        var errors = (Deck with { NegativeRebar = 0, NegativeCover = -0.01, TransverseRebar = -1e-4 }).Validate("Laje");
        Assert.Equal(3, errors.Count);
    }
}
