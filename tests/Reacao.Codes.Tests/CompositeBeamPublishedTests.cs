using Reacao.Codes.Nbr;
using Xunit;

namespace Reacao.Codes.Tests;

/// <summary>
/// Viga mista contra um exemplo publicado além do Pfeil 10.5.1 (SteelDesignTests): "Exemplo de cálculo 1" do TCC de
/// C. A. C. de Lucena Filho, <i>Desenvolvimento de software mobile para o dimensionamento de vigas mistas de aço e concreto
/// biapoiadas</i> (UFPB, 2023), seção 3.2.4.1 (Tabela 7) e resultados na seção 4.2 (Tabelas 8 a 11), que compara o
/// programa dele com as notas de aula de J. Fruchtengarten (NBR 8800:2008). Perfil soldado VS 450 × 60 com fy = 300 MPa,
/// vão de 12 m, laje maciça de 120 mm, b = 2500 mm, fck = 25 MPa, pino Ø 19,1 mm com fu = 415 MPa. Publicado:
/// interação completa com ΣQRd mínimo 2094 kN (= Aa·fy/γa1), linha neutra plástica na laje a 64,8 mm acima do topo
/// do perfil e MRd = 665 kN·m; QRd de um pino 87,5 kN (Fruchtengarten) ou 88,4 kN (programa), pela fórmula do
/// concreto da edição de 2008 com Ec = 4760·√fck.
/// </summary>
public class CompositeBeamPublishedTests
{
    // VS 450 × 60: d 450, bf 200, tf 12,5, tw 6,3 mm; propriedades da Tabela 8 do TCC.
    private static readonly ISection Vs450x60 = new(0.450, 0.200, 0.0125, 0.0063, 0.425, 76.78e-4, 27962.49e-8, 1667.55e-8, 29.69e-8,
        1242.78e-6, 1378.23e-6, Welded: true);

    private static readonly SteelGrade Fy300 = new(300e3, 415e3);

    [Fact]
    public void Interacao_completa_do_VS_450_x_60_confere_com_Fruchtengarten()
    {
        var slab = new CompositeSlab(0.12, 25e3, 4760 * Math.Sqrt(25) * 1e3);
        var beam = new CompositeBeam(Vs450x60, Fy300, slab, 12, 1.25, 1.25, new StudConnector(0.0191, 415e3), 30, Shored: true);
        var r = Nbr8800CompositeBeam.Resistance(beam, moment: 600);

        Assert.Equal(2.5, r.EffectiveWidth, 9);
        Assert.Equal(2094, r.FullInteractionForce, 0); // Tabela 10: 2093,86 (2094 no Fruchtengarten)
        Assert.Equal('a', r.Case); // linha neutra na laje
        Assert.Equal(1.0, r.Interaction);
        Assert.Equal(665, r.Resistance, 0); // Tabela 10: 664,61 (665 no Fruchtengarten)
        // Linha neutra: a = 2094/(0,85·fcd·b) = 55,2 mm abaixo do topo da laje, 120 − 55,2 = 64,8 mm acima do perfil.
        var a = r.FullInteractionForce / (0.85 * 25e3 / 1.4 * 2.5);
        Assert.Equal(0.0648, 0.12 - a, 4);

        // QRd: a edição de 2008 dava 0,5·Acs·√(fck·Ec)/γcs = 88,4 kN (Tabela 10); na 2024 governa
        // Rg·Rp·Acs·fu/γcs = 0,75·2,865·41,5/1,25 = 71,3 kN (L.8.2.1.1), por isso os 24 pinos do exemplo não bastam aqui.
        Assert.Equal(88.4, 0.5 * beam.Stud.Area * Math.Sqrt(25e3 * slab.Ec) / StudConnector.GammaCs, 1);
        Assert.Equal(71.3, r.StudResistance, 1);
        var with24 = Nbr8800CompositeBeam.Resistance(beam with { StudsPerHalfSpan = 24 }, moment: 600);
        Assert.True(with24.Interaction < 1);
        Assert.True(with24.Resistance < r.Resistance);
    }
}
