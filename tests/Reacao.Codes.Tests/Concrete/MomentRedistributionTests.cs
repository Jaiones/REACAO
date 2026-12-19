using Reacao.Codes.Concrete;

namespace Reacao.Codes.Tests.Concrete;

/// <summary>Redistribuição e dutilidade (ABNT NBR 6118:2023, 14.6.4.3, 14.7.3.2 e 14.7.4), em conta fechada.</summary>
public class MomentRedistributionTests
{
    [Fact]
    public void LimitsOfXOverDAndDelta()
    {
        var (c30, c70) = (new ConcreteDesignParameters(30), new ConcreteDesignParameters(70));
        Assert.Equal(0.45, MomentRedistribution.MaxNeutralAxisRatio(c30), 12);
        Assert.Equal(0.35, MomentRedistribution.MaxNeutralAxisRatio(c70), 12);
        // δ = 0,85: (0,85 − 0,44)/1,25 = 0,328; C70: (0,85 − 0,56)/1,25 = 0,232.
        Assert.Equal(0.328, MomentRedistribution.MaxNeutralAxisRatio(c30, 0.85), 12);
        Assert.Equal(0.232, MomentRedistribution.MaxNeutralAxisRatio(c70, 0.85), 12);
        Assert.Throws<ArgumentOutOfRangeException>(() => MomentRedistribution.MaxNeutralAxisRatio(c30, 0.70));

        // x/d = 0,20: δ = 1,25·0,2 + 0,44 = 0,69 → limitado a 0,75 (0,90 em nós móveis).
        Assert.Equal(0.75, MomentRedistribution.SmallestDelta(c30, 0.20), 12);
        Assert.Equal(0.90, MomentRedistribution.SmallestDelta(c30, 0.20, swayFrame: true), 12);
        Assert.Equal(0.815, MomentRedistribution.SmallestDelta(c30, 0.30), 12);

        Assert.Equal(0.25, MomentRedistribution.PlasticMaxNeutralAxisRatio(c30));
        Assert.Equal(0.15, MomentRedistribution.PlasticMaxNeutralAxisRatio(c70));
    }
}
