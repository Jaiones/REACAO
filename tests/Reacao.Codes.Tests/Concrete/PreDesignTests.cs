using Reacao.Codes.Concrete;

namespace Reacao.Codes.Tests.Concrete;

public class PreDesignTests
{
    [Fact]
    public void Viga_pelo_vao_e_pela_posicao()
    {
        // Pelizaro e Cunha, Horizonte Científico (UFU), 2017, Tabela 15: h = 13,5 %, 11,5 % e 10,5 % de L.
        Assert.Equal((0.20, 0.85), PreDesign.Beam(6, peripheral: false, carriesBeams: true));   // 0,81 → 0,85
        Assert.Equal((0.20, 0.70), PreDesign.Beam(6, peripheral: true, carriesBeams: true));    // 0,69 → 0,70
        Assert.Equal((0.20, 0.65), PreDesign.Beam(6, peripheral: true, carriesBeams: false));   // 0,63 → 0,65
        // Largura de Cunha (2014) pelo vão e mínimo de 12 cm da NBR 6118, 13.2.2, mesmo com parede mais fina.
        Assert.Equal(0.12, PreDesign.Beam(3.5, true, false).B);
        Assert.Equal(0.25, PreDesign.Beam(0.4, true, false).H); // 0,042 → piso de 25 cm
        Assert.Equal(0.25, PreDesign.Beam(2.3, true, false).H); // 0,2415 → 0,25
        Assert.Equal(0.25, PreDesign.Beam(9, true, false).B);
        Assert.Equal(0.12, PreDesign.Beam(5, true, false, width: 0.09).B);
    }

    [Fact]
    public void Pilar_pela_area_de_influencia()
    {
        // σid = 0,85·fcd + 2 %·(420 − 0,85·fcd) = 23,28 MPa com fck 25: os 233 kgf/cm² de Pelizaro e Cunha (2017, p. 11), que tomam 1 MPa = 10 kgf/cm².
        var fcd = 0.85 * 25 / 1.4;
        Assert.Equal(233, Math.Round((fcd + 0.02 * (420 - fcd)) * 10), 0);
        // Interno, 20 m², 9 pavimentos acima, fck 25: Nd = 1,4·20·(12·9,7 + 1,5) = 3301 kN; Ac = 1,4·Nd/σid = 0,1986 m².
        var (b, h) = PreDesign.Column(20, 9, 25, ColumnPosition.Interior);
        var area = 1.4 * 1.4 * 20 * (12 * 9.7 + 1.5) / ((fcd + 0.02 * (420 - fcd)) * 1000);
        Assert.Equal(0.1986, area, 4);
        Assert.Equal((0.45, 0.45), (b, h));
        // Com a largura da parede (20 cm), o outro lado cresce até a área: 0,1986/0,20 = 0,99 → 1,00 m.
        Assert.Equal((0.20, 1.00), PreDesign.Column(20, 9, 25, ColumnPosition.Interior, width: 0.20));
        // Canto pesa mais (γcorr 3,4 contra 1,4) e o mínimo da NBR 6118, 13.2.3: 19 cm e 360 cm².
        Assert.True(PreDesign.Column(20, 9, 25, ColumnPosition.Corner).H > h);
        Assert.Equal((0.19, 0.20), PreDesign.Column(1, 0, 25, ColumnPosition.Interior, width: 0.14)); // 360/19 = 18,9 → 20 cm
    }

    [Fact]
    public void Laje_macica_pelo_menor_vao_e_pelas_bordas()
    {
        // Pinheiro, Muzardo e Santos (2003), citados por Araújo (TCC UFC, 2018, Eq. 4 e 6): 4 × 5 m com 2 bordas
        // engastadas, ℓ* = mín(4; 3,5) = 3,5 m, d = 2,3·3,5/100 = 8,05 cm e h = 11,05 → 12 cm.
        Assert.Equal(0.12, PreDesign.Slab(4, 5, 2), 9);
        // Mínimos da NBR 6118, 13.2.4.1: 8 cm de piso, 7 de cobertura, 10 em balanço.
        Assert.Equal(0.08, PreDesign.Slab(1.5, 2, 4), 9);
        Assert.Equal(0.07, PreDesign.Slab(1.5, 2, 4, roof: true), 9);
        Assert.Equal(0.10, PreDesign.Slab(1.5, 2, 0, cantilever: true), 9);
    }
}
