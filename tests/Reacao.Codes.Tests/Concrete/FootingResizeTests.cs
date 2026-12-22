using Reacao.Codes.Concrete.Foundations;
using Reacao.Codes.Design;
using Reacao.Core.Model;

namespace Reacao.Codes.Tests.Concrete;

/// <summary>Ajuste automático da sapata que não atende ao solo (balanços iguais, rígida pela ABNT NBR 6118:2023, 22.6.1).</summary>
public class FootingResizeTests
{
    private static readonly IReadOnlyList<FoundationLoad> Loads = [new("ELS", false, 1200), new("ELU", true, 1680)];

    [Fact]
    public void FootingGrowsUntilTheSoilPasses()
    {
        // Pilar 0,4 × 0,4, sapata 2 × 2 × 0,6, σadm = 300: (1200 + 25·4·0,6)/4 = 315 > 300. Com 2,05: (1200 + 63,04)/4,2025
        // = 300,5 (não atende); com 2,10: (1200 + 66,15)/4,41 = 287,1. h = 0,6 ≥ (2,10 − 0,4)/3 = 0,57 continua rígida.
        var f = new Foundation(1, FoundationKind.Footing, [new(1, 0.4, 0.4)], 2, 2, 0.6, 0.05, 30_000)
        {
            SoilPressure = 300,
            Bars = [new("a", 0.0125, 11, 0.19), new("b", 0.0125, 11, 0.19)],
        };
        var r = FoundationDesigner.Resize(f, _ => Loads, _ => (0, 0));
        Assert.True(r.Ok);
        Assert.Equal((2.10, 2.10, 0.6), (r.After.A, r.After.B, r.After.H));
        Assert.Equal(1266.15 / 4.41 / 300, r.Check.Checks.Single(k => k.Id == "SOLO").Utilization, 9);
        Assert.Equal((2, 2), (r.Before.A, r.Before.B));
        // φ12,5 c/19 em 2,10 − 2·0,05: floor(2,0/0,19) + 1 = 11 barras.
        Assert.All(r.After.Bars!, b => Assert.Equal(11, b.Count));

        var same = FoundationDesigner.Resize(r.After, _ => Loads, _ => (0, 0));
        Assert.False(same.Changed);
    }

    [Fact]
    public void ResizedFootingStaysRigid()
    {
        // σadm = 100: a² ≥ (1200 + W)/100 pede a ≈ 3,6 m; h sobe para (a − 0,4)/3 em múltiplo de 5 cm.
        var f = new Foundation(1, FoundationKind.Footing, [new(1, 0.4, 0.4)], 2, 2, 0.6, 0.05, 30_000) { SoilPressure = 100 };
        var r = FoundationDesigner.Resize(f, _ => Loads, _ => (0, 0));
        Assert.True(r.Ok, string.Join("; ", r.Check.Checks.Select(k => $"{k.Id} {k.Utilization:F3}")) + $" {r.After.A} {r.After.H} {r.Check.Status} " + string.Join("; ", r.Check.Notes.Select(n => n.ToString())));
        Assert.True(SpreadFooting.IsRigid(r.After.A, r.After.B, 0.4, 0.4, r.After.H));
        Assert.True(r.After.H > 0.6);
    }
}
