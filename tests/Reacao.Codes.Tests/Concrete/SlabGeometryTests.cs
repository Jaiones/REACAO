using Reacao.Codes.Concrete.Slabs;

namespace Reacao.Codes.Tests.Concrete;

/// <summary>Geometria de lajes (ABNT NBR 6118:2023, 13.2.4), em conta fechada.</summary>
public class SlabGeometryTests
{
    [Fact]
    public void SolidMinimumsAndCantileverGammaN()
    {
        Assert.Equal(0.08, SlabGeometry.MinimumThickness(SolidSlabUse.Floor));
        Assert.Equal(0.16, SlabGeometry.MinimumThickness(SolidSlabUse.Flat));
        Assert.Equal(0.14, SlabGeometry.MinimumThickness(SolidSlabUse.Mushroom));
        // Tabela 13.2: 12 cm → 1,35; 19 cm ou mais → 1,00.
        Assert.Equal(1.35, SlabGeometry.CantileverGammaN(0.12), 12);
        Assert.Equal(1.0, SlabGeometry.CantileverGammaN(0.22), 12);
        Assert.Throws<ArgumentOutOfRangeException>(() => SlabGeometry.CantileverGammaN(0.08));
    }

    [Fact]
    public void RibbedRulesOf13242()
    {
        // Entre-eixo 60 cm, nervura 10 cm: ℓ0 = 50 cm, mesa ≥ 50/15 = 3,33 → 4 cm; critério de laje.
        var a = SlabGeometry.Ribbed(0.60, 0.10, 0.05);
        Assert.Equal(0.04, a.MinimumFlange, 12);
        Assert.True(a.Ok && a.CompressionSteelAllowed && !a.FlangeBendingRequired);
        Assert.Equal(RibShearCheck.AsSlab, a.Shear);

        // Entre-eixo 100 cm, nervura 12 cm: mesa ≥ 88/15 = 5,87 cm; flexão da mesa; cortante como viga.
        var b = SlabGeometry.Ribbed(1.00, 0.12, 0.05);
        Assert.Equal(0.88 / 15, b.MinimumFlange, 12);
        Assert.False(b.FlangeOk);
        Assert.True(b.FlangeBendingRequired);
        Assert.Equal(RibShearCheck.AsBeam, b.Shear);
        // Até 90 cm com nervura média acima de 12 cm volta ao critério de laje.
        Assert.Equal(RibShearCheck.AsSlab, SlabGeometry.Ribbed(0.85, 0.13, 0.06).Shear);

        // Tubulações: 4 cm + φ; cruzadas, 4 cm + 2φ; nervura de 4 cm não passa; 7 cm sem compressão.
        Assert.Equal(0.06, SlabGeometry.Ribbed(0.60, 0.10, 0.06, 0.020).MinimumFlange, 12);
        Assert.Equal(0.08, SlabGeometry.Ribbed(0.60, 0.10, 0.06, 0.020, true).MinimumFlange, 12);
        Assert.Equal(0.05, SlabGeometry.Ribbed(0.60, 0.10, 0.06, 0.010).MinimumFlange, 12);
        Assert.False(SlabGeometry.Ribbed(0.60, 0.04, 0.05).RibOk);
        Assert.False(SlabGeometry.Ribbed(0.60, 0.07, 0.05).CompressionSteelAllowed);
        Assert.True(SlabGeometry.Ribbed(1.20, 0.12, 0.08).FlangeAsSolidSlab);
    }

    [Fact]
    public void EquivalentThicknessOfTheTee()
    {
        // Seção sem alívio (bw = s) é a própria maciça.
        Assert.Equal(0.25, SlabGeometry.EquivalentBendingThickness(0.6, 0.6, 0.25, 0.05), 12);
        // s = 0,6, bw = 0,1, h = 0,25, hf = 0,05: Af = 0,03, Aw = 0,02, y = (0,03·0,025 + 0,02·0,15)/0,05 = 0,075.
        // I = 0,6·0,05³/12 + 0,03·0,05² + 0,1·0,2³/12 + 0,02·0,075² = 6,25e-6 + 7,5e-5 + 6,667e-5 + 1,125e-4 = 2,604e-4.
        // h_eq = ∛(12·2,604e-4/0,6) = ∛(5,208e-3) = 0,1733 m.
        Assert.Equal(0.1733, SlabGeometry.EquivalentBendingThickness(0.6, 0.1, 0.25, 0.05), 4);
    }
}
