using Reacao.Codes.Concrete;
using Reacao.Codes.Concrete.Slabs;

namespace Reacao.Codes.Tests.Concrete;

/// <summary>
/// Punção de lajes lisas em três trabalhos de acesso aberto. Diferenças aceitas e a causa de cada uma: seção "Segunda
/// rodada de projetos de acesso aberto" de docs/validacao.md.
/// </summary>
public sealed class OpenAccessPunchingTests
{
    private static readonly ConcreteDesignParameters C25 = new(25);
    private static readonly ConcreteDesignParameters C30 = new(30);

    // G. H. L. Amâncio, monografia de especialização, UFMG, 2015: laje de 16 cm, d = 11,5 cm, C25, p. 19 a 57.
    // Tensões publicadas em MPa com duas casas; armadura por contorno com sr = 8 cm (aqui, sr = 0,75·d = 8,625 cm).
    private const double D = 0.115, Slab = 0.16, SrRatio = 0.08 / 0.08625;

    // As duas monografias seguem as edições de 2003 e 2014, em que ke = 1 + √(20/d) não tinha teto. A de 2023 limita ke a 2,
    // e com d < 20 cm a resistência cai: 12% nestas lajes de 16 cm.
    private static double Old(double d) => (1 + Math.Sqrt(0.20 / d)) / Punching.Ke(d);

    [Fact]
    public void Contorno_C_do_pilar_de_canto_usa_as_faces_inteiras()
    {
        // A monografia reduz o perímetro também junto à face, a = mín(1,5·d; C) de cada lado: u* = 34,5 cm e 4,02 MPa, quase
        // no limite de 4,34. A NBR 6118:2023, 19.5.3.1, manda usar u0, o contorno C, e só desenha u* em C' (Figura 19.4).
        // O Reação segue a norma: 80 cm e 1,73 MPa. A redução é a regra da EN 1992-1-1:2004, 6.4.5(3).
        var r = Punching.Corner(0.40, 0.40, D, D, 0.0045, 0.0045, 159.08, C25, 25.284, Slab, studs: false);
        Assert.Equal(4.34, r.TauRd2 / 1000, 0.005);
        Assert.Equal(1.73, r.TauSdC / 1000, 0.005);
        Assert.Equal(4.02, r.TauSdC / 1000 * 0.80 / 0.345, 0.02);
    }

    [Fact]
    public void Pilares_de_canto_de_borda_e_interno_no_contorno_C1()
    {
        var corner = Punching.Corner(0.5, 0.5, D, D, 0.0045, 0.0045, 159.08, C25, 34.342, Slab, studs: false);
        var p2 = Punching.Edge(0.5, 0.5, D, D, 0.0062, 0.0062, 238.50, C25, 53.354, 0, Slab, studs: false);
        var p4 = Punching.Edge(0.5, 0.5, D, D, 0.0062, 0.0062, 250.38, C25, 37.884, 0, Slab, studs: false);
        var p5 = Punching.Interior(0.5, 0.5, D, D, 0.0079, 0.0079, 354.73, C25, slabThickness: Slab, studs: false);
        Assert.Equal(1.54, p5.TauSdC / 1000, 0.006);
        foreach (var (r, tauC1, tauRd1, asw) in new[] { (corner, 2.00, 0.68, 2.14), (p2, 1.32, 0.75, 2.39), (p4, 1.39, 0.75, 2.68), (p5, 0.90, 0.81, 1.93) })
        {
            // No canto, 159,08/(0,7063·0,115) = 1,958 MPa, arredondado para 2,00 na monografia.
            Assert.Equal(1, r.TauSdC1 / 1000 / tauC1, 0.025);
            Assert.Equal(tauRd1, r.TauRd1 * Old(D) / 1000, 0.006);
            // Armadura com o concreto da edição antiga, 0,10/0,13 de τRd1; 0,69, 0,31 e 0,14 arredondados lá.
            var concrete = r.TauRd1 * 0.10 / 0.13;
            Assert.Equal(1, r.AswRequired * (r.TauSdC1 - concrete * Old(D)) / (r.TauSdC1 - concrete) * 1e4 * SrRatio / asw, 0.05);
        }
    }

    // G. S. Vicente, monografia de especialização, UFMG, 2018, itens 6.1 a 6.3: força máxima sem armadura de punção, C25.
    // Publicada em tf com 1 tf = 10 kN.
    [Theory]
    [InlineData(0.20, 0.12875, 0.11625, 0.00917, 0.01016, 24.5)]
    [InlineData(0.30, 0.12875, 0.11625, 0.00921, 0.01019, 28.7)]
    [InlineData(0.30, 0.16875, 0.15625, 0.00741, 0.00801, 38.7)]
    [InlineData(0.40, 0.16875, 0.15625, 0.00740, 0.00799, 43.5)]
    [InlineData(0.60, 0.20875, 0.19625, 0.00583, 0.00620, 64.0)]
    [InlineData(0.70, 0.20875, 0.19625, 0.00583, 0.00620, 69.2)]
    public void Forca_maxima_sem_armadura_de_puncao(double side, double dx, double dy, double rhoX, double rhoY, double published)
    {
        var r = Punching.Interior(side, side, dx, dy, rhoX, rhoY, 10 * published, C25);
        Assert.Equal(1, r.TauSdC1 / (r.TauRd1 * Old((dx + dy) / 2)), 0.005);
        Assert.True(r.CrushingOk);
    }

    // J. N. M. Meireles, projeto de graduação, UFRJ, 2014, item 6.6: laje de 35 cm, d = 32 cm, C30.
    [Fact]
    public void Edificio_garagem_precisa_de_armadura_de_puncao()
    {
        const double rho = 0.00722; // a taxa que dá o τRd1 publicado, 649,3 kN/m²
        var p31 = Punching.Interior(0.50, 0.75, 0.32, 0.32, rho, rho, 2010.75, C30);
        var p44 = Punching.Edge(0.25, 0.75, 0.32, 0.32, rho, rho, 1089.69, C30);
        Assert.Equal(2513.44, p31.TauSdC, 0.01);
        Assert.Equal(5091.43, p31.TauRd2, 0.01);
        Assert.Equal(1, p31.TauRd1 / 649.3, 0.001);

        // Em C' a tabela 6 divide a força só pelo perímetro (308,40 e 362,00) e esquece a altura útil. Com ela a tensão
        // é três vezes maior e passa de τRd1: os dois pilares pedem armadura, ao contrário da conclusão do trabalho.
        Assert.Equal(308.40, p31.TauSdC1 * 0.32, 0.3);
        Assert.Equal(362.00, p44.TauSdC1 * 0.32, 0.4);
        Assert.True(p31.NeedsReinforcement && p44.NeedsReinforcement);
        Assert.Equal(1.48, p31.TauSdC1 / p31.TauRd1, 0.01);
        Assert.Equal(1.74, p44.TauSdC1 / p44.TauRd1, 0.01);
    }
}
