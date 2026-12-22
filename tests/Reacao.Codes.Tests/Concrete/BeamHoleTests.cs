using Reacao.Codes.Concrete.Beams;

namespace Reacao.Codes.Tests.Concrete;

/// <summary>Furos em vigas pelos limites da ABNT NBR 6118:2023, 13.2.5.1.</summary>
public class BeamHoleTests
{
    [Fact]
    public void Small_hole_in_tension_zone_far_from_support_is_exempt()
    {
        // Viga h = 0,60, c = 3 cm: furo de 10 cm a 8 cm da face de baixo, a 1,5 m do apoio, sozinho no tramo.
        var ok = BeamHoles.Check(new BeamHole(0.10, 0.08, 1.5, double.PositiveInfinity, true), 0.60, 0.03);
        Assert.True(ok.Allowed && ok.Exempt);

        // 15 cm (> 12 cm), a 1 m do apoio (< 2h) e a 4 cm da face (< 2c = 6 cm): falha em tudo menos c.
        var bad = BeamHoles.Check(new BeamHole(0.15, 0.04, 1.0, 2.0, true), 0.60, 0.03);
        Assert.False(bad.Allowed);
        Assert.Equal(["face", "a", "b"], bad.Failed);
    }
}
