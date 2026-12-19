using Reacao.Codes.Concrete;

namespace Reacao.Codes.Tests.Concrete;

/// <summary>
/// Etapa C1 da frente de concreto: durabilidade, ponderação e parâmetros do diagrama de cálculo da ABNT NBR 6118:2023.
/// Os valores esperados são as próprias linhas das Tabelas 7.1, 7.2 e 12.1 e as expressões dos itens 8.2.10.1 e 17.2.2
/// resolvidas à mão (solução fechada). Os valores até C50 coincidem com os de R. C. Carvalho e J. R. Figueiredo Filho,
/// <i>Cálculo e Detalhamento de Estruturas Usuais de Concreto Armado</i>, 4ª ed., EdUFSCar, 2014, cap. 1 e 3.
/// </summary>
public class Nbr6118MaterialsTests
{
    [Fact]
    public void DataCheckedAgainstThe2023Text() =>
        Assert.Equal("conferida", Nbr6118.DataStatus);

    [Theory]
    [InlineData(ExposureClass.I, 20, 0.65)]
    [InlineData(ExposureClass.II, 25, 0.60)]
    [InlineData(ExposureClass.III, 30, 0.55)]
    [InlineData(ExposureClass.IV, 40, 0.45)]
    public void ReinforcedConcreteQuality(ExposureClass caa, double fck, double ac)
    {
        Assert.Equal(fck, Nbr6118.MinFckMPa(ConcreteKind.Reinforced, caa));
        Assert.Equal(ac, Nbr6118.MaxWaterCementRatio(ConcreteKind.Reinforced, caa));
    }

    [Fact]
    public void PrestressedConcreteQuality()
    {
        Assert.Equal(35, Nbr6118.MinFckMPa(ConcreteKind.Prestressed, ExposureClass.III));
        Assert.Equal(0.50, Nbr6118.MaxWaterCementRatio(ConcreteKind.Prestressed, ExposureClass.III));
    }

    [Fact]
    public void NominalCoverFromTable72()
    {
        Assert.Equal(0.025, Nbr6118.NominalCover(ConcreteKind.Reinforced, CoverElement.Slab, ExposureClass.II), 9);
        Assert.Equal(0.030, Nbr6118.NominalCover(ConcreteKind.Reinforced, CoverElement.BeamOrColumn, ExposureClass.II), 9);
        Assert.Equal(0.030, Nbr6118.NominalCover(ConcreteKind.Reinforced, CoverElement.SoilContact, ExposureClass.I), 9);
        Assert.Equal(0.055, Nbr6118.NominalCover(ConcreteKind.Prestressed, CoverElement.BeamOrColumn, ExposureClass.IV), 9);
    }

    [Fact]
    public void RigorousControlAndBarDiameterAdjustCover()
    {
        // Item 7.4.7.4: Δc de 10 para 5 mm (em 2023, só para estruturas pela NBR 9062). Viga CAA II: 30 → 25 mm.
        Assert.Equal(0.025, Nbr6118.NominalCover(ConcreteKind.Reinforced, CoverElement.BeamOrColumn, ExposureClass.II, rigorousControl: true), 9);
        // Item 7.4.7.5: cobrimento não menor que a barra. Laje CAA I (20 mm) com barra de 25 mm.
        Assert.Equal(0.025, Nbr6118.NominalCover(ConcreteKind.Reinforced, CoverElement.Slab, ExposureClass.I, barDiameterMm: 25), 9);
        // Item 7.4.7.6: dmáx ≤ 1,2·cnom → 36 mm com cnom = 30 mm.
        Assert.Equal(0.036, Nbr6118.MaxAggregateSize(0.030), 9);
    }

    [Fact]
    public void PrestressedSoilContactIsNotInTable() =>
        Assert.Throws<ArgumentException>(() =>
            Nbr6118.NominalCover(ConcreteKind.Prestressed, CoverElement.SoilContact, ExposureClass.I));

    [Fact]
    public void PartialFactors()
    {
        Assert.Equal(1.4, Nbr6118.GammaC(DesignSituation.Normal));
        Assert.Equal(1.15, Nbr6118.GammaS(DesignSituation.Normal));
        Assert.Equal(1.2, Nbr6118.GammaC(DesignSituation.SpecialOrConstruction));
        Assert.Equal(1.0, Nbr6118.GammaS(DesignSituation.Exceptional));
        Assert.Equal(1.0, Nbr6118.GammaC(DesignSituation.Service));
        // CA-50: fyd = 500/1,15 = 434,78 MPa.
        Assert.Equal(434_782.6, Nbr6118.Fyd(500_000), 1);
    }

    [Fact]
    public void C30UpToFiftyMPa()
    {
        var c = new ConcreteDesignParameters(30);
        Assert.Equal(21_428.57, c.Fcd, 2);
        Assert.Equal(1.0, c.EtaC);
        Assert.Equal(0.002, c.EpsC2);
        Assert.Equal(0.0035, c.EpsCu);
        Assert.Equal(2.0, c.N);
        Assert.Equal(0.8, c.Lambda);
        Assert.Equal(0.85, c.AlphaC);
        Assert.Equal(0.85 * c.Fcd, c.RectangleStress(), 6);
        Assert.Equal(0.9 * 0.85 * c.Fcd, c.RectangleStress(widthDecreasesTowardCompressedEdge: true), 6);
        // Metade de εc2 na parábola de grau 2: 0,85·fcd·(1 − 0,5²) = 0,6375·fcd.
        Assert.Equal(0.6375 * c.Fcd, c.Stress(0.001), 6);
        Assert.Equal(0.85 * c.Fcd, c.Stress(0.003), 6);
    }

    [Fact]
    public void C60AboveFiftyMPa()
    {
        var c = new ConcreteDesignParameters(60);
        // εc2 = 2,0 + 0,085·10^0,53 = 2,288 ‰; εcu = 2,6 + 35·0,3⁴ = 2,8835 ‰; n = 1,4 + 23,4·0,3⁴ = 1,58954.
        Assert.Equal(0.0022880, c.EpsC2, 6);
        Assert.Equal(0.0028835, c.EpsCu, 7);
        Assert.Equal(1.58954, c.N, 5);
        // ηc = (40/60)^(1/3) = 0,87358; λ = 0,8 − 10/400 = 0,775.
        Assert.Equal(0.87358, c.EtaC, 5);
        Assert.Equal(0.775, c.Lambda, 9);
        // αc = 0,85·(1 − 10/200) = 0,8075; tensão do retângulo αc·ηc·fcd (17.2.2, alínea e).
        Assert.Equal(0.8075, c.AlphaC, 9);
        Assert.Equal(0.8075 * 0.87358 * c.Fcd, c.RectangleStress(), 0);
        Assert.Throws<ArgumentOutOfRangeException>(() => c.Stress(0.003));
    }

    [Fact]
    public void C90HasNoParabolaPlateauGap()
    {
        var c = new ConcreteDesignParameters(90);
        Assert.Equal(0.0026, c.EpsCu, 9);
        Assert.Equal(1.4, c.N, 9);
        Assert.Throws<ArgumentOutOfRangeException>(() => new ConcreteDesignParameters(15));
    }
}
