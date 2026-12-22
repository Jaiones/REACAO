using Reacao.Codes.Nbr;
using Reacao.Codes.Wind;

namespace Reacao.Codes.Tests.Wind;

/// <summary>
/// Fios e cabos (8.2, Tabela 29 da ABNT NBR 6123:2023, p. 54) e repartição da força nas faces de torres reticuladas
/// (8.5, Tabela 30, p. 61). Re = 70 000·Vk·d.
/// </summary>
public class CableAndTowerFaceTests
{
    private static readonly MemberWind M = new(Nbr6123.Edition2023);

    [Fact]
    public void WiresFollowTable29()
    {
        Assert.Equal(1.2, M.Wire(false, 30, 0.01), 12);           // Re = 21 000
        Assert.Equal(0.5, M.Wire(false, 30, 0.2), 12);            // Re = 420 000
        Assert.Equal(0.7, M.Wire(true, 30, 0.2), 12);
        Assert.Equal(0.85, M.Wire(false, 30, 335000.0 / 2.1e6), 9); // Re = 335 000, meio do trecho
    }

    [Fact]
    public void StrandedCablesInterpolateInReynoldsAndStrand()
    {
        Assert.Equal(1.2, M.StrandedCable(1.0 / 40, 10, 0.02), 12);   // Re = 14 000, fios finos
        Assert.Equal(1.1, M.StrandedCable(1.0 / 20, 30, 0.05), 12);   // Re = 105 000, fios grossos
        Assert.Equal(1.25, M.StrandedCable((1.0 / 30 + 1.0 / 25) / 2, 10, 0.02), 6);
        Assert.Equal(1.05, M.StrandedCable(1.0 / 30, 33500.0 / 70000 / 0.02, 0.02), 6); // Re = 33 500: (1,2 + 0,9)/2
    }

    [Fact]
    public void CableForceUsesSineSquared()
    {
        Assert.Equal(1.2 * 0.8 * 0.03, MemberWind.CableForce(1.2, 0.8, 0.03), 12);
        Assert.Equal(1.2 * 0.8 * 0.03 * 0.25, MemberWind.CableForce(1.2, 0.8, 0.03, 30), 12);
    }

    [Fact]
    public void TowerFacesFollowTable30()
    {
        var (n, t, _) = M.TowerFaces(TowerWind.SquareFace, 0.5);
        Assert.Equal([1 / 1.5, 0, 0.5 / 1.5, 0], n);
        Assert.Equal([0.0, 0, 0, 0], t);
        Assert.Equal([0.20, 0.20, 0.15, 0.15], M.TowerFaces(TowerWind.SquareDiagonal).Normal);
        Assert.Equal([0.57, 0.11, 0.11], M.TowerFaces(TowerWind.TriangleFace).Normal);
        Assert.Equal([0.29, 0, 0.21], M.TowerFaces(TowerWind.TriangleAlongFace).Tangential);
        Assert.Equal([0.14, 0.14, 0.43], M.TowerFaces(TowerWind.TriangleVertex).Normal);
    }
}
