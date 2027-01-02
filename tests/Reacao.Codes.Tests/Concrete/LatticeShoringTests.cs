using Reacao.Catalogs;
using Reacao.Catalogs.Slabs;
using Reacao.Codes.Concrete.Slabs;
using Reacao.Core.Model;

namespace Reacao.Codes.Tests.Concrete;

/// <summary>Escoramento da laje treliçada na concretagem: conta à mão e a tabela de um fabricante.</summary>
public class LatticeShoringTests
{
    private static LatticeGirder Girder(double h, double top, double diagonal, double bottom) => new("T", h, top, diagonal, bottom, 1, "", "");

    /// <summary>
    /// Termotécnica, catálogo Laje Fácil (TTCA-TEC003, rev. 01, 2007), tabela 1: vãos livres entre linhas de escoras, com
    /// entre-eixo de 60 cm e EPS. A tabela não diz as cargas; a conta do programa fica entre 25 % abaixo e 10 % acima dela.
    /// </summary>
    [Theory]
    [InlineData(120, 6, 4.2, 5, 0.13, 1.3)]
    [InlineData(120, 6, 4.2, 5, 0.20, 1.2)]
    [InlineData(120, 6, 4.2, 5, 0.25, 1.1)]
    [InlineData(120, 7, 4.2, 5, 0.16, 1.7)]
    [InlineData(120, 7, 4.2, 5, 0.25, 1.4)]
    [InlineData(160, 7, 4.2, 5, 0.17, 1.6)]
    [InlineData(160, 7, 4.2, 5, 0.25, 1.3)]
    [InlineData(160, 7, 4.2, 5, 0.30, 1.1)]
    [InlineData(200, 7, 5.0, 6, 0.21, 2.0)]
    [InlineData(200, 7, 5.0, 6, 0.30, 1.7)]
    [InlineData(250, 8, 5.0, 6, 0.30, 1.3)]
    public void Distancia_entre_escoras_acompanha_a_tabela_do_fabricante(double girder, double top, double diagonal, double bottom, double height, double table)
    {
        var weight = 25 * (0.04 + 0.09 * (height - 0.04) / 0.6);
        double Use(double l) => LatticeShoring.Check(Girder(girder, top, diagonal, bottom), 0.6, weight, l, 3).Utilization;
        Assert.True(Use(0.75 * table) < 1, $"{Use(0.75 * table)}");
        Assert.True(Use(1.10 * table) > 1, $"{Use(1.10 * table)}");
    }

    /// <summary>TR 12645 em 3,00 m, entre-eixo 42 cm, nervura 10 cm, h = 16 cm, capa 4 cm, conferida à mão.</summary>
    [Fact]
    public void Vao_de_tres_metros_pede_uma_linha()
    {
        var system = new SlabSystem(SlabType.Lattice) { Direction = new Vector3(1, 0, 0), RibSpacing = 0.42, RibWidth = 0.10, TotalHeight = 0.16, Topping = 0.04, Product = "TR 12645" };
        var girder = (LatticeGirder)SlabCatalog.Embedded.Find("TR 12645")!;
        var r = LatticeShoring.Design(girder, system, 3.0);
        // g = 25·(0,04 + 0,10·0,12/0,42) = 1,714 kN/m².
        Assert.Equal(1.714, r.Weight, 3);
        Assert.Equal(1, r.Lines);
        Assert.Equal(1.5, r.Spacing, 9);
        // Dois vãos: Md = (0,0703·1,3·1,714 + 0,0957·1,2·1,5)·0,42·1,5² = 0,3108 kN·m. Banzo φ 6: λ = 200/1,5 = 133,3,
        // λ0 = 2,269, χ = 0,1704, N = 0,1704·28,27·600/1,1 = 2,628 kN, M = 2,628·0,12 = 0,3153 kN·m.
        Assert.Equal("banzo superior (flambagem)", r.Governing);
        Assert.Equal(0.3108 / 0.3153, r.Utilization, 2);
        // Total mínimo de 4,0 kN/m² (1,714 + 2,0 é menor), na linha do meio: 1,25·4,0·1,5.
        Assert.Equal(7.5, r.LineLoad, 6);
        Assert.True(LatticeShoring.Check(girder, 0.42, r.Weight, 3.0, 1).Utilization > 1);
    }

    [Fact]
    public void Enchimento_ceramico_pesa_e_laje_de_outro_tipo_nao_tem_escoramento()
    {
        var system = new SlabSystem(SlabType.Lattice) { Direction = new Vector3(1, 0, 0), RibSpacing = 0.42, RibWidth = 0.10, TotalHeight = 0.12, Topping = 0.04, Product = "TR 08645" };
        var girder = (LatticeGirder)SlabCatalog.Embedded.Find("TR 08645")!;
        var light = LatticeShoring.Design(girder, system, 3.0);
        var heavy = LatticeShoring.Design(girder, system with { Filler = "Lajota H8 30x20" }, 3.0);
        // Lajota cerâmica de laje: 750 kg/m³ (Gerdau, Gibi de Lajes Treliçadas, p. 7).
        Assert.Equal(7.5 * 0.32 * 0.08 / 0.42, heavy.Weight - light.Weight, 6);
        Assert.Equal(0, SlabTypeDesign.FillerWeight(system with { Filler = "EPS H8 30x100" }));
        Assert.Null(SlabTypeDesign.FillerWeight(system));
        Assert.True(heavy.Lines >= light.Lines);

        var plate = new Plate(1, [new(0, 0, 0), new(4, 0, 0), new(4, 3, 0), new(0, 3, 0)], 0.12, Reacao.Catalogs.Materials.Concrete.FromFck(25).ToCoreMaterial(), 0.5) { System = system };
        Assert.Equal(4.0, LatticeShoring.Of(plate)!.Span, 9);
        Assert.Null(LatticeShoring.Of(plate with { System = null }));
        Assert.Null(LatticeShoring.Of(plate with { System = system with { Product = "outra" } }));
    }
}
