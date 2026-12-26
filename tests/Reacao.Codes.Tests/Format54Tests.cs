using Reacao.Core.IO;
using Reacao.Core.Model;

namespace Reacao.Codes.Tests;

/// <summary>Formato 54 (ADR 00200): vigota biapoiada na treliçada e na vigota.</summary>
public class Format54Tests
{
    private static StructuralModel Model(SlabSystem system)
    {
        var m = new StructuralModel();
        var concrete = new Material("C30", 30.67e6, 25, 12.78e6);
        m.SetPlate(new Plate(1, [new Vector3(0, 0, 3), new Vector3(6, 0, 3), new Vector3(6, 4, 3), new Vector3(0, 4, 3)], 0.12, concrete, 0.5)
        {
            System = system,
        });
        return m;
    }

    private static readonly SlabSystem Lattice = new(SlabType.Lattice) { Direction = new Vector3(1, 0, 0), RibSpacing = 0.42, RibWidth = 0.12, TotalHeight = 0.12, Topping = 0.04, Product = "TR 8644" };

    [Fact]
    public void PinnedRibsRoundTripsAndStaysOutWhenFalse()
    {
        var json = ModelFile.ToJson(Model(Lattice with { PinnedRibs = true }));
        Assert.Contains("\"pinnedRibs\": true", json);
        Assert.True(ModelFile.FromJson(json).Plates.Single().System!.PinnedRibs);

        var old = ModelFile.ToJson(Model(Lattice));
        Assert.DoesNotContain("pinnedRibs", old);
        Assert.False(ModelFile.FromJson(old).Plates.Single().System!.PinnedRibs);
    }

    [Fact]
    public void OnlyLatticeAndPrecastJoistArePinned()
    {
        Assert.Empty((Lattice with { PinnedRibs = true }).Validate("Laje"));
        Assert.Empty((Lattice with { Type = SlabType.PrecastJoist, PinnedRibs = true }).Validate("Laje"));
        var ribbed = new SlabSystem(SlabType.Ribbed) { Direction = new Vector3(1, 0, 0), RibSpacing = 0.6, RibWidth = 0.1, TotalHeight = 0.3, Topping = 0.05, PinnedRibs = true };
        Assert.Contains("vigota biapoiada", Assert.Single(ribbed.Validate("Laje")));
    }
}
