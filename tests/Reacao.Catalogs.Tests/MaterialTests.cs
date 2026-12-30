using Reacao.Catalogs.Materials;
using static Reacao.Catalogs.Tests.Check;

namespace Reacao.Catalogs.Tests;

public class MaterialTests
{
    [Theory]
    // ABNT NBR 7007:2022, Tabela 3 (propriedades mecânicas); AR 350 e AR 350 COR com fy = 345 MPa.
    [InlineData("BR190", 190, 330)]
    [InlineData("MR250", 250, 400)]
    [InlineData("AR350", 345, 450)]
    [InlineData("AR350 COR", 345, 485)]
    [InlineData("AR415", 415, 520)]
    // ABNT NBR 8800:2024, Anexo A, Tabela A.2 (A572 Grau 50 e A992); Gerdau, Tabela de Bitolas (A572 Grau 60).
    [InlineData("ASTM A572 Grau 50", 345, 450)]
    [InlineData("ASTM A572 Grau 60", 415, 520)]
    [InlineData("ASTM A992", 345, 450)]
    // ABNT NBR 8800:2024, Anexo A, Tabela A.2.
    [InlineData("ASTM A36", 250, 400)]
    public void Acos_fy_e_fu(string name, double fyMPa, double fuMPa)
    {
        var steel = SteelGrades.Find(name);

        Assert.NotNull(steel);
        Near(fyMPa * 1000, steel!.Fy);
        Near(fuMPa * 1000, steel.Fu);
    }

    [Theory]
    // ABNT NBR 7190-1:2022, classes das folhosas de florestas nativas, reproduzidas em Pinto e Trindade (UFMS, 2024),
    // Quadro 1, e Borges e Trindade (UFMS, 2024), Tabela 5: fc0k, fv0k, Ec0,med em MPa e densidade a 12 % em kg/m³.
    [InlineData("D20", 20, 4, 10000, 500)]
    [InlineData("D30", 30, 5, 12000, 625)]
    [InlineData("D40", 40, 6, 14500, 750)]
    [InlineData("D50", 50, 7, 16500, 850)]
    [InlineData("D60", 60, 8, 19500, 1000)]
    // ABNT NBR 7190-1:2022, Tabela 3 (coníferas, ensaios de peças estruturais): fc,0,k, fv,k, E0,m e ρm.
    [InlineData("C14", 16, 3, 7000, 350)]
    [InlineData("C24", 21, 4, 11000, 420)]
    [InlineData("C50", 29, 4, 16000, 550)]
    public void Madeira_classes_das_folhosas(string name, double fc0k, double fv0k, double e0, double density)
    {
        var c = TimberClasses.Find(name.ToLowerInvariant())!;
        Near(fc0k * 1000, c.Fc0k);
        Near(fv0k * 1000, c.Fv0k);
        Near(e0 * 1000, c.E0Mean);
        Near(density * 9.80665 / 1000, c.UnitWeight);

        var m = c.ToCoreMaterial(shearModulus: e0 * 1000 / 16);
        Assert.Equal(Reacao.Core.Model.MaterialKind.Timber, m.Kind);
        Near(c.E0Mean, m.ElasticModulus);
        Near(density / 1000, m.MassDensity); // t/m³ no sistema kN e m
        Assert.Throws<ArgumentOutOfRangeException>(() => c.ToCoreMaterial(0));
    }

    // ABNT NBR 7008-1, aços estruturais zincados (limites mínimos de escoamento e de resistência à tração); conferido
    // na tabela do fornecedor Setefer (bobinas galvanizadas, item 5). O ZAR 550 fica fora: fu/fy < 1,08 (NBR 14762).
    [Theory]
    [InlineData("ZAR 230", 230, 310)]
    [InlineData("ZAR 250", 250, 360)]
    [InlineData("ZAR 280", 280, 380)]
    [InlineData("ZAR 320", 320, 390)]
    [InlineData("ZAR345", 345, 430)]
    [InlineData("zar 400", 400, 450)]
    public void Acos_zincados_ZAR(string name, double fyMPa, double fuMPa)
    {
        var g = SteelGrades.Find(name)!;
        Near(fyMPa * 1e3, g.Fy);
        Near(fuMPa * 1e3, g.Fu);
        Assert.Equal("ABNT NBR 7008-1", g.Standard);
        Assert.Null(SteelGrades.Find("ZAR 550"));
    }

    // ABNT NBR 7190-1:2022: G_med = E0,med/16 (5.8.7) nas folhosas da Tabela 2; G_m da Tabela 3 nas coníferas.
    [Theory]
    [InlineData("D20", 625)]
    [InlineData("D30", 750)]
    [InlineData("D60", 1218.75)]
    [InlineData("C14", 400)]
    [InlineData("C24", 700)]
    [InlineData("C50", 1000)]
    public void Madeira_modulo_transversal_medio(string name, double gMPa)
    {
        Near(gMPa * 1e3, TimberClasses.Find(name)!.ShearModulus);
        Near(gMPa * 1e3, TimberClasses.Find(name)!.ToCoreMaterial(TimberClasses.Find(name)!.ShearModulus).ShearModulus);
    }

    [Fact]
    public void Aco_constantes_fisicas()
    {
        // ABNT NBR 8800:2024, item 4.6.2.9.
        var steel = SteelGrades.A572Grade50;

        Near(200e6, steel.ElasticModulus);   // 200 000 MPa em kN/m²
        Near(77e6, steel.ShearModulus);
        Near(0.3, steel.PoissonRatio);
        Near(1.2e-5, steel.ThermalExpansion);
        Near(76.98, steel.UnitWeight, relative: 1e-4); // 7850 kg/m³
        Assert.Equal(19, SteelGrades.All.Count);
        Assert.Null(SteelGrades.Find("aço inexistente"));
        Assert.Same(SteelGrades.A572Grade50, SteelGrades.Find("astm a572 grau 50"));
        Assert.Same(SteelGrades.A572Grade50, SteelGrades.Find("A572-50")); // como o assistente sugere
        Assert.Same(SteelGrades.A36, SteelGrades.Find("A36"));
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
        Near(0.2, granite.PoissonRatio);                          // NBR 6118:2023, item 8.2.9
        Near(granite.SecantModulus / 2.4, granite.ShearModulus);  // item 8.2.9
        // NBR 6118:2023, item 8.2.5: até C50 e acima de C50 (expressão nova da edição de 2023).
        Near(0.3 * Math.Pow(30, 2.0 / 3) * 1000, granite.MeanTensileStrength);
        Near(2.12 * Math.Log(1 + 0.1 * (70 + 8)) * 1000, Concrete.FromFck(70).MeanTensileStrength);
        Near(4.61, Concrete.FromFck(70).MeanTensileStrength / 1000, relative: 2e-3);
        Near(25, granite.UnitWeight);                             // item 8.2.2
        Near(24, Concrete.FromFck(30, reinforced: false).UnitWeight);
    }

    [Fact]
    public void Concreto_fora_das_classes_da_norma_e_recusado()
    {
        Assert.Throws<ArgumentOutOfRangeException>(() => Concrete.FromFck(15));
        Assert.Throws<ArgumentOutOfRangeException>(() => Concrete.FromFck(100));
    }

    [Theory]
    // Massa nominal em kg/m das tabelas de vergalhões da Gerdau e da ArcelorMittal (NBR 7480).
    [InlineData(4.2, 0.109)]
    [InlineData(6.3, 0.245)]
    [InlineData(10, 0.617)]
    [InlineData(25, 3.853)]
    [InlineData(32, 6.313)]
    public void Armadura_massa_nominal_pela_area(double diameterMm, double kgPerMeter)
    {
        Assert.Equal(kgPerMeter, Math.Round(ReinforcingSteel.MassPerMeter(diameterMm), 3));
    }

    [Fact]
    public void Armadura_categorias_da_NBR_7480()
    {
        Assert.Equal(500_000, ReinforcingSteels.Find("ca50")!.Fyk);
        Assert.Equal(210e6, ReinforcingSteels.CA60.ElasticModulus);
        Assert.Contains(12.5, ReinforcingSteels.CA50.Diameters);
        // CA-60 só no 5,0, e o 5,0 só em CA-60.
        Assert.Equal([5.0], ReinforcingSteels.CA60.Diameters);
        Assert.DoesNotContain(5, ReinforcingSteels.CA50.Diameters);
        Assert.Equal(("CA-60", "CA-50"), (ReinforcingSteels.Of(0.005).Name, ReinforcingSteels.Of(0.0063).Name));
        Assert.Null(ReinforcingSteels.Find("CA-32"));
    }

    [Theory]
    // Aluminum Association, Aluminum Standards and Data (2009), Tabela 11.1, perfis extrudados: f_y e f_u em ksi.
    [InlineData("6061-T6", 35, 38)]
    [InlineData("6063-T5", 16, 22)]
    [InlineData("6063-T6", 25, 30)]
    [InlineData("6005-T5", 35, 38)]
    [InlineData("6351-T5", 35, 38)]
    [InlineData("6351-T6", 37, 42)]
    [InlineData("6082-T6", 38, 45)]
    public void Ligas_de_aluminio(string name, double fyKsi, double fuKsi)
    {
        var a = AluminumAlloys.Find(name)!;
        Assert.Equal(fyKsi * 6894.757, a.Fy, 6); // kN/m²
        Assert.Equal(fuKsi * 6894.757, a.Fu, 6);
        // EN 1999-1-1:2007, 3.2.5: E = 70 000 MPa, G = 27 000 MPa, α = 23·10⁻⁶ /°C, ρ = 2700 kg/m³.
        Assert.Equal(70e6, a.ElasticModulus);
        Assert.Equal(27e6, a.ShearModulus);
        Assert.Equal(23e-6, a.ThermalExpansion);
        Assert.Equal(2700 * 9.80665 / 1000, a.UnitWeight, 9);
        var m = a.ToCoreMaterial();
        Assert.Equal(Reacao.Core.Model.MaterialKind.Aluminum, m.Kind);
        Assert.Equal(2.7, m.MassDensity, 9); // t/m³ (kN·s²/m⁴)
    }

    [Fact]
    public void Liga_pelo_nome_aceita_o_prefixo_Al() => Assert.Same(AluminumAlloys.A6061T6, AluminumAlloys.Find("Al 6061 T6"));
}
