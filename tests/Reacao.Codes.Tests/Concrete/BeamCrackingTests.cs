using Reacao.Codes.Concrete;
using Reacao.Codes.Concrete.Beams;

namespace Reacao.Codes.Tests.Concrete;

/// <summary>
/// Abertura de fissuras (ABNT NBR 6118:2023, 17.3.3), conferida em conta fechada com as expressões de 17.3.3.2, o
/// estádio II com αe = 15 e as Tabelas 8.2, 13.4 e 17.2. Mesmo roteiro de R. C. Carvalho e J. R. Figueiredo Filho,
/// <i>Cálculo e Detalhamento de Estruturas Usuais de Concreto Armado</i>, 4ª ed., EdUFSCar, 2014, cap. 4 (ELS).
/// </summary>
public class BeamCrackingTests
{
    private static readonly ConcreteDesignParameters C25 = new(25);

    [Fact]
    public void SteelStressInStadiumTwo()
    {
        // bw = 20, d = 45 cm, 3 φ 16 (6,03 cm²), M = 60 kN·m: x = 16,16 cm, III = 1,0339e-3 m⁴, σs = 251,1 MPa.
        var s = BeamCracking.SteelStress(0.20, 0.45, 6.0319e-4, 60);
        Assert.Equal(251_095, s, 0);
    }

    [Fact]
    public void WidthIsTheSmallerExpression()
    {
        // φ 16, σs = 251,1 MPa, ρr = 3,49e-3, CA-50 (η1 = 2,25), fctm = 2,565 MPa:
        // w1 = 0,016/28,125·(251,1/210 000)·(3·251,1/2,565) = 0,200 mm; w2 = …·(4/ρr + 45) = 0,810 mm.
        var w = BeamCracking.Width(0.016, 251_094.71, 3.490625e-3, C25, BeamCracking.Eta1(500_000));
        Assert.Equal(0.19977e-3, w.W1, 8);
        Assert.Equal(0.81009e-3, w.W2, 8);
        Assert.Equal(w.W1, w.Wk);
        Assert.True(w.Wk <= BeamCracking.Limit(ExposureClass.II));
    }

    [Fact]
    public void LimitsAndBondCoefficientFollowTables()
    {
        Assert.Equal(0.4e-3, BeamCracking.Limit(ExposureClass.I));
        Assert.Equal(0.3e-3, BeamCracking.Limit(ExposureClass.III));
        Assert.Equal(0.2e-3, BeamCracking.Limit(ExposureClass.IV));
        Assert.Equal(1.0, BeamCracking.Eta1(600_000)); // CA-60 passou a 1,00 em 2023
    }

    [Fact]
    public void Table172UsesTheNextStressRow()
    {
        Assert.Equal((0.016, 0.15), BeamCracking.WithoutWidthCheck(251_000));
        Assert.Equal((0.032, 0.30), BeamCracking.WithoutWidthCheck(100_000));
        Assert.True(double.IsNaN(BeamCracking.WithoutWidthCheck(390_000)!.Value.MaxSpacing));
        Assert.Null(BeamCracking.WithoutWidthCheck(420_000));
    }
}
