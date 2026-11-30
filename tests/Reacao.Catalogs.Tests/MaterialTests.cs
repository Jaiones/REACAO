using Reacao.Catalogs.Materials;
using static Reacao.Catalogs.Tests.Check;

namespace Reacao.Catalogs.Tests;

public class MaterialTests
{
    [Theory]
    // ABNT NBR 7007 pelos catálogos Gerdau (Barras e Perfis, 02/2014) e ArcelorMittal (Perfis e Barras, 2017);
    // ABNT NBR 8800:2008, Anexo A (Pfeil e Pfeil, Estruturas de Aço, 8ª ed., Tabela A1.4, p. 309).
    [InlineData("MR250", 250, 400)]
    [InlineData("AR350", 350, 450)]
    [InlineData("AR350 COR", 350, 485)]
    [InlineData("AR415", 415, 520)]
    // Gerdau, Tabela de Bitolas (rev. 11/2018), quadro de propriedades mecânicas.
    [InlineData("ASTM A572 Grau 50", 345, 450)]
    [InlineData("ASTM A572 Grau 60", 415, 520)]
    [InlineData("ASTM A992", 345, 450)]
    // Pfeil e Pfeil, 8ª ed., seção 1.4.5: o MR250 corresponde ao ASTM A36.
    [InlineData("ASTM A36", 250, 400)]
    public void Acos_fy_e_fu(string name, double fyMPa, double fuMPa)
    {
        var steel = SteelGrades.Find(name);

        Assert.NotNull(steel);
        Near(fyMPa * 1000, steel!.Fy);
        Near(fuMPa * 1000, steel.Fu);
    }

    [Fact]
    public void Aco_constantes_fisicas()
    {
        // ABNT NBR 8800:2008, item 4.5.2.9; Pfeil e Pfeil, 8ª ed., Tabela A1.1.
        var steel = SteelGrades.A572Grade50;

        Near(200e6, steel.ElasticModulus);   // 200 000 MPa em kN/m²
        Near(77e6, steel.ShearModulus);
        Near(0.3, steel.PoissonRatio);
        Near(1.2e-5, steel.ThermalExpansion);
        Near(76.98, steel.UnitWeight, relative: 1e-4); // 7850 kg/m³
        Assert.Equal(8, SteelGrades.All.Count);
        Assert.Null(SteelGrades.Find("aço inexistente"));
        Assert.Same(SteelGrades.A572Grade50, SteelGrades.Find("astm a572 grau 50"));
    }

    [Theory]
    // ABNT NBR 6118:2014, Tabela 8.1 (granito como agregado graúdo): Eci e Ecs em GPa, αi.
    // A edição de 2023 manteve as expressões do item 8.2.8 e retirou a tabela.
    [InlineData(20, 25, 21, 0.85)]
    [InlineData(25, 28, 24, 0.86)]
    [InlineData(30, 31, 27, 0.88)]
    [InlineData(35, 33, 29, 0.89)]
    [InlineData(40, 35, 32, 0.90)]
    [InlineData(45, 38, 34, 0.91)]
    [InlineData(50, 40, 37, 0.93)]
    [InlineData(60, 42, 40, 0.95)]
    [InlineData(70, 43, 42, 0.98)]
    [InlineData(80, 45, 45, 1.00)]
    [InlineData(90, 47, 47, 1.00)]
    public void Concreto_modulos_de_elasticidade(double fck, double eciGPa, double ecsGPa, double alphaI)
    {
        var c = Concrete.FromFck(fck);

        // A tabela da norma é arredondada ao GPa e αi a duas casas.
        Near(eciGPa, c.InitialTangentModulus / 1e6, absolute: 0.5, relative: 0);
        Near(ecsGPa, c.SecantModulus / 1e6, absolute: 0.5, relative: 0);
        Near(alphaI, c.AlphaI, absolute: 0.0051, relative: 0);
    }

    [Fact]
    public void Concreto_agregado_e_demais_propriedades()
    {
        var granite = Concrete.FromFck(30);
        var basalt = Concrete.FromFck(30, AggregateType.BasaltDiabase);
        var sandstone = Concrete.FromFck(30, AggregateType.Sandstone);

        // NBR 6118:2014, item 8.2.8: αE = 1,2 (basalto), 1,0 (granito), 0,7 (arenito).
        Near(1.2 * granite.InitialTangentModulus, basalt.InitialTangentModulus);
        Near(0.7 * granite.InitialTangentModulus, sandstone.InitialTangentModulus);
        Near(5600 * Math.Sqrt(30) * 1000, granite.InitialTangentModulus);

        Assert.Equal("C30", granite.Name);
        Near(30_000, granite.Fck);
        Near(0.2, granite.PoissonRatio);                          // item 8.2.9
        Near(granite.SecantModulus / 2.4, granite.ShearModulus);  // item 8.2.9
        Near(0.3 * Math.Pow(30, 2.0 / 3) * 1000, granite.MeanTensileStrength!.Value);       // item 8.2.5, até C50
        Assert.Null(Concrete.FromFck(70).MeanTensileStrength);   // expressão de C55 a C90 mudou em 2023; pendente
        Near(25, granite.UnitWeight);                             // item 8.2.2
        Near(24, Concrete.FromFck(30, reinforced: false).UnitWeight);
    }

    [Fact]
    public void Concreto_fora_das_classes_da_norma_e_recusado()
    {
        Assert.Throws<ArgumentOutOfRangeException>(() => Concrete.FromFck(15));
        Assert.Throws<ArgumentOutOfRangeException>(() => Concrete.FromFck(100));
    }
}
