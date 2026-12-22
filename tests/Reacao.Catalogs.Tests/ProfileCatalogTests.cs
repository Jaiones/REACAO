using System.Text;
using Reacao.Catalogs.Profiles;
using Reacao.Catalogs.Sections;
using static Reacao.Catalogs.Tests.Check;

namespace Reacao.Catalogs.Tests;

/// <summary>
/// Catálogos de perfis: o arquivo de dados tem só formato e cotas; as propriedades são calculadas.
/// Os valores dos fabricantes (tabela da Gerdau, massas e áreas dos demais) ficam em
/// tests/.../Data e servem só de conferência.
/// </summary>
public class ProfileCatalogTests
{
    [Fact]
    public void Catalogos_embutidos_e_quantidade_de_perfis()
    {
        Assert.Equal(19, ProfileCatalogs.All.Count);
        Assert.Equal(107, ProfileCatalogs.Gerdau.Profiles.Count);
        Assert.Equal(99, ProfileCatalogs.Gerdau.Family("W").Profiles.Count);
        Assert.Equal(8, ProfileCatalogs.Gerdau.Family("hp").Profiles.Count);
        Assert.Equal(116, ProfileCatalogs.ArcelorMittalRolled.Profiles.Count);
        Assert.Equal(163, ProfileCatalogs.ArcelorMittalBars.Profiles.Count);
        Assert.Equal(578, ProfileCatalogs.ArcelorMittalTubesAndColdFormed.Profiles.Count);
        Assert.Equal(121, ProfileCatalogs.ArcelorMittalSpiralTubes.Profiles.Count);
        Assert.Equal(317, ProfileCatalogs.Isoeste.Profiles.Count);
        Assert.Equal(140 + 1163 + 57, ProfileCatalogs.Meincol.Profiles.Count);
        Assert.Equal(381 + 7, ProfileCatalogs.AcoCearense.Profiles.Count);
        Assert.Equal(11, ProfileCatalogs.GerdauBarsAndShapes.Profiles.Count);
        Assert.Equal(5, ProfileCatalogs.Nbr7590.Profiles.Count);
        Assert.Equal(70, ProfileCatalogs.CypeComplement.Profiles.Count);
        Assert.Equal(981, ProfileCatalogs.European.Profiles.Count);
        Assert.Equal(76, ProfileCatalogs.AiscAngles.Profiles.Count);
        Assert.Equal(530, ProfileCatalogs.Aluminum.Profiles.Count);
        Assert.Equal(24, ProfileCatalogs.Comiaco.Profiles.Count);
        Assert.Equal(5888, ProfileCatalogs.All.Sum(c => c.Profiles.Count));
        Assert.Contains("11/2018", ProfileCatalogs.Gerdau.Source);
    }

    [Fact]
    public void Todo_perfil_cadastrado_gera_secao_valida()
    {
        foreach (var p in ProfileCatalogs.All.SelectMany(c => c.Profiles))
        {
            var x = p.Properties;
            Assert.True(x.Area > 0 && x.Ix > 0 && x.Iy > 0 && x.J > 0, p.Designation);
            Assert.True(x.Zx >= x.Wx * (1 - 1e-9) && x.Zy >= x.Wy * (1 - 1e-9), p.Designation); // coeficiente de forma ≥ 1
            Assert.True(x.I1 >= x.I2 && x.I2 > 0, p.Designation);
            Assert.True(x.CentroidX > 0 && x.CentroidX < x.Width && x.CentroidY > 0 && x.CentroidY < x.Height, p.Designation);
            Assert.Equal(p.Designation, p.Section.Name);
        }
    }

    [Fact]
    public void Perfil_guarda_so_as_cotas_e_calcula_o_resto()
    {
        // Linha "W 310 x 38,7" da tabela de bitolas da Gerdau: d, bf, tw, tf e r = (h − d')/2.
        var p = ProfileCatalogs.Gerdau.Find("W 310 x 38,7");

        Assert.Equal(ProfileShape.ParallelFlangeI, p.Shape);
        Assert.Equal(new[] { "bf", "d", "r", "tf", "tw" }, p.Dimensions.Keys.OrderBy(k => k));
        Assert.Equal(310, p["d"]);
        Assert.Equal(165, p["bf"]);
        Assert.Equal(5.8, p["tw"]);
        Assert.Equal(9.7, p["tf"]);
        Assert.Equal(10, p["r"]);
        Assert.Equal("W 12 x 26", p.Alias);
        Assert.Throws<KeyNotFoundException>(() => p["Ix"]);

        // Valores da mesma linha da tabela, só para conferir o que foi calculado.
        Near(49.7e-4, p.Properties.Area, relative: 3e-3);
        Near(8581e-8, p.Properties.Ix, relative: 1e-3);
        Near(727e-8, p.Properties.Iy, relative: 6e-3);
        Near(615.4e-6, p.Properties.Zx, relative: 1e-3);
        Near(38.7, p.MassPerMeter, relative: 1e-2);
        Assert.IsType<ISection>(p.Section);
    }

    [Theory]
    [InlineData("W 310 x 38,7", "w310x38.7")]
    [InlineData("W 310 x 38,7", "  W310 × 38,70 ")]
    [InlineData("HP 310 x 125,0", "HP 310x125 (H)")]
    public void Busca_tolera_variacoes_de_escrita(string designation, string typed)
    {
        Assert.Same(ProfileCatalogs.Gerdau.Find(designation), ProfileCatalogs.Gerdau.Find(typed));
    }

    [Fact]
    public void Busca_nos_demais_catalogos()
    {
        var tubes = ProfileCatalogs.ArcelorMittalTubesAndColdFormed;
        Assert.Same(tubes.Find("Tubo Ø 60,30 x 2,00"), tubes.Find("tubo 60.3x2"));
        Assert.Equal(ProfileShape.RectangularTube, tubes.Find("Tubo 100 x 50 x 2,00").Shape);
        Assert.Equal(ProfileShape.ColdFormedLippedChannel, tubes.Find("UE 150 x 60 x 20 x 2,00").Shape);
        Assert.Equal("2\" x 1/4\"", ProfileCatalogs.ArcelorMittalRolled.Find("L 50,8 x 6,35").Alias);
        Assert.Equal(ProfileShape.TaperedFlangeChannel, ProfileCatalogs.ArcelorMittalRolled.Find("U 152,40 x 12,20").Shape);
        Assert.Equal(ProfileShape.RoundBar, ProfileCatalogs.ArcelorMittalBars.Find("Redondo 25,40").Shape);

        // O mesmo U dobrado existe em dois fabricantes e na série da NBR 6355.
        Assert.Equal(4, ProfileCatalogs.FindAll("U 100 x 40 x 2,00").Count);
        Assert.Equal("Europa", ProfileCatalogs.FindAll("IPE 200").Single().Dimensions.Count == 5 ? ProfileCatalogs.European.Origin : "");
        Assert.Empty(ProfileCatalogs.FindAll("XYZ 200"));
        Assert.False(ProfileCatalogs.Gerdau.TryFind("", out _));
        Assert.Throws<KeyNotFoundException>(() => ProfileCatalogs.Gerdau.Find("W 999 x 1"));
    }

    [Fact]
    public void Gerdau_propriedades_calculadas_conferem_com_a_tabela_em_todas_as_bitolas()
    {
        // Gerdau, Perfis Estruturais Gerdau — Tabela de Bitolas, rev. 11/2018 (cm², cm³, cm⁴, cm⁶, kg/m).
        // As tolerâncias cobrem o arredondamento da tabela.
        var table = TestData.Table("gerdau-w-hp-tabela.json");
        Assert.Equal(107, table.Count);

        foreach (var p in ProfileCatalogs.Gerdau.Profiles)
        {
            var tab = table[p.Designation];
            var calc = p.Properties;

            Rel(tab["A"] * 1e-4, calc.Area, 0.003, p, "A");
            Rel(tab["Ix"] * 1e-8, calc.Ix, 0.001, p, "Ix");
            Rel(tab["Iy"] * 1e-8, calc.Iy, 0.006, p, "Iy");
            Rel(tab["Wx"] * 1e-6, calc.Wx, 0.001, p, "Wx");
            Rel(tab["Wy"] * 1e-6, calc.Wy, 0.003, p, "Wy");
            Rel(tab["Zx"] * 1e-6, calc.Zx, 0.001, p, "Zx");
            Rel(tab["Zy"] * 1e-6, calc.Zy, 0.003, p, "Zy");
            Rel(tab["rx"] * 1e-2, calc.Rx, 0.003, p, "rx");
            Rel(tab["ry"] * 1e-2, calc.Ry, 0.006, p, "ry");
            Rel(tab["It"] * 1e-8, calc.J, 0.005, p, "It");   // El Darwish e Johnston (1965)
            Rel(tab["Cw"] * 1e-12, calc.Cw!.Value, 0.008, p, "Cw");
            // Área de pintura: perímetro externo do contorno (tabela em m²/m, duas casas).
            Rel(tab["u"], Quantities.Quantities.OuterPerimeter(calc.Contour!), 0.008, p, "u");
            // A massa nominal da designação difere um pouco de A·7850 kg/m³.
            Rel(tab["massa"], p.MassPerMeter, 0.035, p, "massa");
        }
    }

    // Massas (kg/m) e áreas (cm²) impressas nos catálogos, contra o valor calculado pelas cotas.
    // Tolerância por família, com o motivo; "low" e "high" são os desvios aceitos (calculado/catálogo − 1).
    [Theory]
    // Cantoneiras, U e I laminados: com os raios equivalentes (um r1 por largura de aba ou por altura,
    // calibrado pela massa tabelada; r2 = r1/2) a massa calculada fecha com a do catálogo ou da norma.
    // Cantoneiras em polegadas: raios da série Cantoneira Gerdau (biblioteca de perfis do CYPE 3D).
    [InlineData("arcelormittal-perfis", "L (polegadas)", -0.011, 0.021)]
    [InlineData("arcelormittal-perfis", "L (métrica)", -0.005, 0.012)]
    [InlineData("arcelormittal-perfis", "U", -0.004, 0.003)]
    [InlineData("arcelormittal-perfis", "I", -0.003, 0.004)]
    // ArcelorMittal Contagem: os pesos da tabela são nominais (largura da tira vezes a espessura).
    [InlineData("arcelormittal-tubos-dobrados", "Tubo redondo", -0.035, 0.025)]
    [InlineData("arcelormittal-tubos-dobrados", "Tubo quadrado", -0.15, 0.0)]
    [InlineData("arcelormittal-tubos-dobrados", "Tubo retangular", -0.15, 0.0)]
    [InlineData("arcelormittal-tubos-dobrados", "U dobrado", 0.0, 0.03)]
    [InlineData("arcelormittal-tubos-dobrados", "UE dobrado", -0.11, 0.035)]
    // ArcelorMittal Projects: o catálogo dá a fórmula (D − e)·e·0,02466, que é a própria geometria.
    [InlineData("arcelormittal-tubos-helicoidais", "Tubo helicoidal", -0.003, 0.003)]
    // Isoeste: áreas nominais do catálogo.
    [InlineData("isoeste", "U perfilado (CIVIL 300)", -0.035, 0.035)]
    [InlineData("isoeste", "U perfilado (ZAR 345)", -0.035, 0.035)]
    [InlineData("isoeste", "UE perfilado (CIVIL 300)", -0.035, 0.085)]
    [InlineData("isoeste", "UE perfilado (ZAR 345)", -0.035, 0.085)]
    [InlineData("isoeste", "L dobrado", -0.05, 0.045)]
    [InlineData("isoeste", "U dobrado", -0.075, 0.04)]
    [InlineData("isoeste", "UE dobrado", -0.065, 0.015)]
    // ABNT NBR 15980:2011, Tabelas A.2 e A.3: massa da norma, com os raios equivalentes.
    [InlineData("abnt-nbr-15980", "U", -0.01, 0.007)]
    [InlineData("abnt-nbr-15980", "I", -0.003, 0.004)]
    // Grupo Aço Cearense, Catálogo de Produtos 2026: massa linear impressa (o catálogo admite ±5 % a ±6 %).
    [InlineData("aco-cearense", "U simples", -0.035, 0.015)]
    [InlineData("aco-cearense", "U enrijecido", -0.01, 0.055)]
    [InlineData("aco-cearense", "Cantoneira", 0.0, 0.022)]
    [InlineData("aco-cearense", "Barra chata", -0.003, 0.003)]
    [InlineData("aco-cearense", "Barra redonda", -0.003, 0.003)]
    [InlineData("aco-cearense", "Barra quadrada", -0.003, 0.003)]
    [InlineData("aco-cearense", "Tubo industrial", -0.007, 0.003)]
    [InlineData("aco-cearense", "Tubo patente", -0.007, 0.003)]
    // Metalons: massa nominal da tira, como nos tubos da ArcelorMittal; cantos com r = 2t.
    [InlineData("aco-cearense", "Metalon quadrado", -0.15, 0.0)]
    [InlineData("aco-cearense", "Metalon retangular", -0.15, 0.0)]
    // voestalpine Meincol: áreas nominais do catálogo; enrijecedores adotados a 90°.
    [InlineData("meincol", "Z (ZAR 400)", -0.05, 0.05)]
    [InlineData("meincol", "Z (CIVIL 300)", -0.05, 0.05)]
    [InlineData("meincol", "C (ZAR 400)", -0.05, 0.05)]
    [InlineData("meincol", "C (CIVIL 300)", -0.05, 0.05)]
    // voestalpine Meincol, Catálogo de Tubos (abril de 2023): massa por barra de 6 m. Nos quadrados e
    // retangulares a massa impressa é a do tubo redondo de origem; cantos com r = 2t.
    [InlineData("meincol", "Tubo redondo", -0.003, 0.003)]
    [InlineData("meincol", "Tubo quadrado", -0.115, 0.025)]
    [InlineData("meincol", "Tubo retangular", -0.115, 0.025)]
    // Tubos oblongos: lados planos e extremos em semicírculo.
    [InlineData("meincol", "Tubo oblongo", -0.025, 0.003)]
    [InlineData("aco-cearense", "Tubo oblongo", -0.035, 0.0)]
    public void Massa_ou_area_calculada_contra_o_catalogo(string file, string family, double low, double high)
    {
        var catalog = ProfileCatalogs.All.Single(c => CatalogFile(c) == file);
        var isArea = file is "isoeste" || (file == "meincol" && !family.StartsWith("Tubo"));
        var reference = TestData.Numbers(file + (isArea ? "-areas.json" : "-massas.json"));
        var checkedCount = 0;
        var misprints = file == "aco-cearense" ? AcoCearenseMisprints : CatalogMisprints;

        foreach (var p in catalog.Family(family).Profiles)
        {
            if (misprints.Contains(p.Designation)) continue;
            var printed = reference[p.Designation];
            var calc = isArea ? p.Properties.Area * 1e4 : p.MassPerMeter;
            var dev = calc / printed - 1;
            if (FlangeThicknessFromNbr.Contains(p.Designation))
            {
                Assert.InRange(dev, -0.02, 0);
                checkedCount++;
                continue;
            }
            Assert.True(dev >= low - 1e-9 && dev <= high + 1e-9,
                $"{p.Designation}: catálogo {printed}, calculado {calc:0.###} ({dev:P1}; aceito de {low:P1} a {high:P1}).");
            checkedCount++;
        }

        var skipped = catalog.Family(family).Profiles.Count(x => misprints.Contains(x.Designation));
        Assert.Equal(catalog.Family(family).Profiles.Count - skipped, checkedCount);
    }

    /// <summary>
    /// Valores impressos no catálogo que destoam da própria série (erro de impressão). O perfil
    /// continua cadastrado; só a conferência com o número impresso é pulada.
    /// </summary>
    /// <summary>
    /// U de 8 pol.: a mesa ficou com tf = 9,50 mm, da ABNT NBR 15980:2011 (Tabela A.2). A massa tabelada
    /// corresponde aos 9,91 mm da ASTM A6, por isso a calculada fica até 2 % abaixo.
    /// </summary>
    private static readonly HashSet<string> FlangeThicknessFromNbr = new()
    {
        "U 203,20 x 17,10", "U 203,20 x 20,50", "U 203 x 17,1", "U 203 x 20,5",
    };

    private static readonly HashSet<string> CatalogMisprints = new()
    {
        "L 152,40 x 15,87",        // 48,68 kg/m, igual à coluna vizinha de 8"
        "Tubo Ø 88,90 x 2,25",     // 39,40 kg/6 m entre 26,20 e 34,50
        "Tubo Ø 88,90 x 3,75",     // 28,20 kg/6 m entre 43,20 e 54,20
        "Tubo Ø 101,60 x 4,75",    // 59,40 kg/6 m depois de 62,40
        "Tubo Ø 127,00 x 3,35",    // 65,50 kg/6 m entre 56,10 e 69,70
        "Tubo Ø 50,80 x 3,35",     // 24,70 kg/6 m, fora da progressão da linha
        "Tubo 40 x 20 x 0,75",     // 4,90 kg/6 m, igual ao 40 x 30
        "U 100 x 40 x 4,75",       // 26,00 kg/6 m depois de 32,60
    };

    /// <summary>Grupo Aço Cearense, Catálogo de Produtos 2026: massas fora da progressão da própria tabela.</summary>
    private static readonly HashSet<string> AcoCearenseMisprints = new()
    {
        "Chata 50,80 x 6,35",      // 2,253 kg/m; b·t·7850 dá 2,532
        "Tubo Ø 60,30 x 2,65",     // 3,367 kg/m entre 2,875 e 4,239
        "Tubo Ø 114,30 x 2,00",    // 4,286 kg/m, igual ao Ø 88,90 x 2,00
        "Tubo 30 x 30 x 0,95", "Tubo 30 x 30 x 1,20", "Tubo 30 x 30 x 1,25", "Tubo 30 x 30 x 1,50",
        "Tubo 40 x 40 x 0,95", "Tubo 40 x 40 x 1,20", "Tubo 40 x 40 x 1,25", "Tubo 40 x 40 x 1,50", "Tubo 40 x 40 x 1,55",
        "Tubo 80 x 80 x 2,00", "Tubo 80 x 80 x 3,00", // massas embaralhadas entre as linhas
    };

    [Fact]
    public void Perfis_soldados_da_NBR_5884_fecham_com_a_massa_da_designacao()
    {
        // ABNT NBR 5884:2013, Anexo B, Tabelas B.1 a B.3: a designação é a série, a altura em mm e
        // a massa aproximada em kg/m. Séries: CS (d/bf = 1), CVS (1 < d/bf ≤ 1,5) e VS (até d/bf = 4;
        // o VS 150 fica em d/bf = 1,5, com as mesmas chapas do CVS 150 x 15). Onde a norma repete a
        // designação em duas composições de chapas, o catálogo põe o sufixo A na segunda.
        var catalog = ProfileCatalogs.Nbr5884;
        Assert.Equal(508, catalog.Profiles.Count);
        Assert.Equal(144, catalog.Family("CS").Profiles.Count);
        Assert.Equal(135, catalog.Family("CVS").Profiles.Count);
        Assert.Equal(174, catalog.Family("VS").Profiles.Count);
        // Linha "650 x 143" da Tabela B.3: d = 650, tw = 8, tf = 22,4, bf = 300; massa 143,5 kg/m.
        Check.Near(143.5, catalog.Find("VS 650 x 143").MassPerMeter, relative: 1e-3);
        WeldedSeriesCloseWithDesignation(catalog, "CS", "CVS");
    }

    [Theory]
    // ABNT NBR 5884:2013, Anexo B, Tabela B.4 (série VSM): A (cm²), d2 (mm, centroide a partir da
    // face da mesa inferior), Ix e Iy (cm⁴), Wxs e Wxi (cm³) e Cw (cm⁶). O Zx da tabela fica de
    // 0,6 % a 2 % acima do módulo plástico exato (conferido por solução fechada no teste da seção).
    [InlineData("VSM 150 x 16", 20.8, 69.9, 825, 120, 103, 118, 6018)]
    [InlineData("VSM 200 x 18", 23.2, 93.7, 1577, 120, 148, 168, 10969)]
    [InlineData("VSM 350 x 31", 39.6, 155.7, 8274, 446, 426, 531, 125257)]
    // Mesma linha no catálogo FAM, Perfis Soldados (2015), série VSM: A = 62,5; d2 = 215; Ix = 21252.
    [InlineData("VSM 450 x 49", 62.5, 214.9, 21252, 1168, 904, 989, 563707)]
    public void Perfis_monossimetricos_VSM_contra_a_tabela_da_norma(string name, double a, double d2, double ix, double iy, double wxs, double wxi, double cw)
    {
        var profile = ProfileCatalogs.Nbr5884.Find(name);
        var p = profile.Properties;

        Check.Near(a, p.Area * 1e4, relative: 5e-3);
        Check.Near(d2, p.CentroidY * 1e3, relative: 2e-3);
        Check.Near(ix, p.Ix * 1e8, relative: 2e-3);
        Check.Near(iy, p.Iy * 1e8, relative: 5e-3);
        Check.Near(wxs, p.Ix / (profile["d"] * 1e-3 - p.CentroidY) * 1e6, relative: 5e-3);
        Check.Near(wxi, p.Ix / p.CentroidY * 1e6, relative: 5e-3);
        Check.Near(cw, p.Cw!.Value * 1e12, relative: 2e-3);
    }

    [Fact]
    public void Serie_VSM_fecha_com_a_massa_da_designacao()
    {
        // ABNT NBR 5884:2013, Tabela B.4: mesas de mesma largura, a inferior mais espessa, 1 < d/bf ≤ 4.
        var vsm = ProfileCatalogs.Nbr5884.Family("VSM").Profiles;
        Assert.Equal(55, vsm.Count);
        foreach (var p in vsm)
        {
            var parts = p.Designation.Split(' ');
            Assert.Equal(double.Parse(parts[1]), p["d"]);
            Assert.True(Math.Abs(p.MassPerMeter - double.Parse(parts[3])) <= 0.55, p.Designation);
            Assert.True(p["tfs"] < p["tfi"], p.Designation);
            var ratio = p["d"] / p["bf"];
            Assert.True(ratio > 1 && ratio <= 4, p.Designation);
            Check.Near((p["bf"] * (p["tfs"] + p["tfi"]) + (p["d"] - p["tfs"] - p["tfi"]) * p["tw"]) * 1e-6, p.Properties.Area);
            Assert.True(p.Properties.CentroidY < p["d"] * 1e-3 / 2, p.Designation);
        }
    }

    [Fact]
    public void Perfis_eletrossoldados_da_NBR_15279_fecham_com_a_massa_da_designacao()
    {
        // Séries CE, CVE e VE da ABNT NBR 15279 (norma cancelada), com as mesmas regras de d/bf das
        // séries CS, CVS e VS. Conferência por solução fechada: massa = A · 7850 kg/m³.
        var catalog = ProfileCatalogs.Nbr15279;
        Assert.Equal(41, catalog.Profiles.Count);
        Assert.Equal(13, catalog.Family("CE").Profiles.Count);
        Assert.Equal(10, catalog.Family("CVE").Profiles.Count);
        Assert.Equal(18, catalog.Family("VE").Profiles.Count);
        WeldedSeriesCloseWithDesignation(catalog, "CE", "CVE");
    }

    [Theory]
    // ABNT NBR 15279, Anexo B: Tabela B.1 (CE 300 x 76), B.2 (CVE 450 x 86) e B.3 (VE 500 x 79); A em cm², Ix em cm⁴.
    [InlineData("CE 300 x 76", 97.0, 16894)]
    [InlineData("CVE 450 x 86", 109.0, 41016)]
    [InlineData("VE 500 x 79", 100.5, 44287)]
    public void Eletrossoldados_conferem_com_as_tabelas_da_NBR_15279(string designation, double area, double ix)
    {
        var p = ProfileCatalogs.Nbr15279.Find(designation);
        Near(area * 1e-4, p.Properties.Area, relative: 5e-3);
        Near(ix * 1e-8, p.Properties.Ix, relative: 5e-3);
    }

    private static void WeldedSeriesCloseWithDesignation(ProfileCatalog catalog, string column, string beamColumn)
    {
        foreach (var p in catalog.Profiles.Where(x => x.Shape == ProfileShape.ParallelFlangeI))
        {
            var parts = p.Designation.Split(' ');
            Assert.Equal(double.Parse(parts[1]), p["d"]);
            Assert.True(Math.Abs(p.MassPerMeter - double.Parse(parts[3].TrimEnd('A'))) <= 0.55, p.Designation);
            var ratio = p["d"] / p["bf"];
            var inRange = parts[0] == column ? ratio == 1
                : parts[0] == beamColumn ? ratio > 1 && ratio <= 1.5
                : ratio >= 1.5 && ratio <= 4;
            Assert.True(inRange, p.Designation);
            Assert.True(p["tw"] <= p["tf"], p.Designation);
            // Seção soldada: A = 2·bf·tf + (d − 2·tf)·tw, exata.
            Check.Near((2 * p["bf"] * p["tf"] + (p["d"] - 2 * p["tf"]) * p["tw"]) * 1e-6, p.Properties.Area);
        }
    }

    [Theory]
    // ABNT NBR 7590:2012, Anexo A, Tabelas A.1 a A.4 e A.7: área (cm²), momento de inércia (cm⁴),
    // módulos de resistência do boleto e do patim (cm³) e peso (kg/m); altura do eixo neutro (mm)
    // das Figuras A.1 a A.4 e A.7.
    [InlineData("TR37", 47.39, 951.40, 149.10, 162.90, 37.20, 58.42)]
    [InlineData("TR45", 56.90, 1610.81, 205.82, 249.58, 44.65, 64.52)]
    [InlineData("TR50", 64.19, 2039.53, 247.45, 291.69, 50.35, 69.80)]
    [InlineData("TR57", 72.56, 2730.48, 297.00, 360.52, 56.90, 75.69)]
    [InlineData("TR68", 86.52, 3920.90, 388.37, 462.12, 67.41, 85.00)]
    public void Trilhos_da_NBR_7590_contra_a_tabela_da_norma(string name, double a, double ix, double wHead, double wBase, double mass, double neutralAxis)
    {
        var p = ProfileCatalogs.Nbr7590.Find(name);
        var q = p.Properties;

        // Com a inclinação lateral do boleto (TR50, TR57, TR68) e o raio secundário do coroamento (TR57, TR68);
        // ficam de fora o raio secundário da alma e os raios de 1,59 mm: o TR37 fecha em 0,4 % e os demais em até 2,5 %.
        Check.Near(a, q.Area * 1e4, relative: 0.013);
        Check.Near(mass, p.MassPerMeter, relative: 0.015);
        Check.Near(ix, q.Ix * 1e8, relative: 0.02);
        Check.Near(neutralAxis, q.CentroidY * 1e3, absolute: 1.0, relative: 0);
        Check.Near(wHead, q.Ix / (q.Height - q.CentroidY) * 1e6, relative: 0.025);
        Check.Near(wBase, q.Ix / q.CentroidY * 1e6, relative: 0.025);
        // Torção pela seção real (função de Prandtl): acima da soma de três retângulos, que subestima o trilho.
        Assert.InRange(q.J, 1.2 * RailRectanglesJ(p), 1.8 * RailRectanglesJ(p));
        Check.Near(p["h"] * 1e-3, q.Height);
        Check.Near(p["b"] * 1e-3, q.Width);
    }

    /// <summary>Estimativa antiga: patim, alma e boleto como três retângulos.</summary>
    private static double RailRectanglesJ(CatalogProfile p)
    {
        var r = (RailSection)p.Section;
        double baseMean = r.BaseHeight - r.Slope * r.B / 4, headMean = r.HeadHeight - r.Slope * r.C / 4;
        return RectangleSection.TorsionConstant(r.B, baseMean) + RectangleSection.TorsionConstant(r.H - r.HeadHeight - r.BaseHeight, r.Tw)
            + RectangleSection.TorsionConstant(r.C, headMean);
    }

    [Theory]
    // Gerdau, lâmina Perfil T Gerdau: área (cm²), Ix e Iy (cm⁴) e posição do centroide a partir da
    // face da mesa (cm). Todas as bitolas com propriedades na lâmina (a 3/4" serralheiro só traz a massa).
    [InlineData("T 15,88 x 3,18", 0.90, 0.20, 0.11, 0.51)]
    [InlineData("T 19,05 x 3,18", 1.13, 0.36, 0.19, 0.59)]
    [InlineData("T 22,22 x 3,18", 1.34, 0.59, 0.33, 0.67)]
    [InlineData("T 25,40 x 3,18", 1.54, 0.90, 0.44, 0.75)]
    [InlineData("T 31,75 x 3,18", 1.92, 1.84, 0.86, 0.91)]
    [InlineData("T 38,10 x 3,18", 2.32, 3.24, 1.47, 1.07)]
    [InlineData("T 31,75 x 4,76", 2.79, 2.56, 1.29, 0.97)]
    [InlineData("T 38,10 x 4,76", 3.40, 4.56, 2.22, 1.13)]
    [InlineData("T 50,80 x 4,76", 4.61, 11.33, 5.24, 1.45)]
    [InlineData("T 50,80 x 6,35", 6.05, 14.47, 7.03, 1.50)]
    public void Perfil_T_Gerdau_contra_a_tabela(string name, double a, double ix, double iy, double x)
    {
        var p = ProfileCatalogs.GerdauBarsAndShapes.Find(name);
        var q = p.Properties;

        // T de cantos vivos: a área da lâmina conta a concordância entre mesa e alma (até 2 % nas de 1/8").
        Check.Near(a, q.Area * 1e4, relative: 0.022);
        Check.Near(ix, q.Ix * 1e8, relative: 0.03);
        // Erro de impressão: no T 7/8 x 1/8" a lâmina dá Iy = 0,33, mas o próprio W (0,27 cm³ × b/2) e r (0,48 cm)
        // dão 0,30 a 0,31 cm⁴; o calculado é 0,296.
        if (name != "T 22,22 x 3,18")
            Check.Near(iy, q.Iy * 1e8, relative: 0.03);
        Check.Near(x, (q.Height - q.CentroidY) * 1e2, relative: 0.01);
    }

    [Fact]
    public void Series_europeias_fecham_com_as_propriedades_tabeladas()
    {
        // EN 10365:2017 (I, H e U laminados) e EN 10056-1:2017 (cantoneiras de abas desiguais): área e
        // momentos de inércia tabelados, transcritos da biblioteca de perfis do CYPE 3D.
        var catalog = ProfileCatalogs.European;
        Assert.Equal("Europa", catalog.Origin);
        Assert.False(catalog.IsBrazilian);
        var table = TestData.Table("europa-en-tabela.json");
        var checkedCount = 0;
        foreach (var p in catalog.Profiles)
        {
            if (!table.TryGetValue(p.Designation, out var tab)) continue; // barras: sem tabela
            var q = p.Properties;
            Rel(tab["A"] * 1e-4, q.Area, 0.007, p, "A");
            Rel(tab["Iy"] * 1e-8, q.Iy, 0.009, p, "Iy");
            // Nestes perfis a área tabelada corresponde ao raio da norma (20, 12,7 e 15,2 mm), mas a
            // inércia tabelada foi calculada com outro raio; vale o raio que fecha a área.
            var inconsistent = p.Designation.StartsWith("UB 610 x") || p.Designation.StartsWith("UB 686 x 254")
                || p.Designation is "HL 1100 A" or "HL 1100 B" or "HL 1100 M";
            Rel(tab["Ix"] * 1e-8, q.Ix, inconsistent ? 0.022 : 0.005, p, "Ix");
            checkedCount++;
        }
        Assert.Equal(642, checkedCount);

        // Perfis de mesas paralelas: J e Cw também fecham (El Darwish e Johnston; Cw = Iy·h0²/4).
        foreach (var name in new[] { "IPE 300", "HE 200 B", "HE 300 A", "UC 203 x 203 x 46" })
        {
            var p = catalog.Find(name);
            Rel(table[name]["J"] * 1e-8, p.Properties.J, 0.02, p, "J");
            Rel(table[name]["Cw"] * 1e-12, p.Properties.Cw!.Value, 0.012, p, "Cw");
        }
    }

    [Fact]
    public void Europa_J_e_Cw_contra_a_tabela_em_todos_os_perfis()
    {
        // Auditoria de 22/12/2026, mesma tabela do teste acima. Mesas paralelas (El Darwish e Johnston; Cw = Iy·h0²/4):
        // até 2 %, menos os casos registrados em docs/limitacoes.md ("J e Cw dos perfis europeus").
        var table = TestData.Table("europa-en-tabela.json");
        var jOutside = new Dictionary<string, double>
        {
            // HE AA de mesa fina: a tabela fica acima também da solução numérica de Prandtl.
            ["HE 340 AA"] = 0.04, ["HE 360 AA"] = 0.06,
            // Tabela com J de outro raio de concordância (como no Ix do teste acima).
            ["HL 1100 A"] = 0.07, ["HL 1100 B"] = 0.06, ["HL 1100 M"] = 0.05,
        };
        var cwOutside = new Dictionary<string, double>
        {
            ["IPE A 80"] = 0.04, ["IPE AA 80"] = 0.04, // tabela com dois algarismos (90 cm⁶)
            // Na tabela o HE 900 M repete o Cw do HE 800 M (27 780 000 cm⁶); Iy·h0²/4 dá 25,7 % mais.
            ["HE 900 M"] = 0.26,
        };
        var checkedCount = 0;
        foreach (var p in ProfileCatalogs.European.Profiles)
        {
            if (!table.TryGetValue(p.Designation, out var tab) || !tab.ContainsKey("J")) continue;
            var q = p.Properties;
            var d = p.Designation;
            var (jErr, cwErr) = (q.J / (tab["J"] * 1e-8) - 1, q.Cw!.Value / (tab["Cw"] * 1e-12) - 1);
            if (d.StartsWith("IPN") || d.StartsWith("UPN") || d.StartsWith("UPE") || d.StartsWith("PFC"))
            {
                // U e mesa inclinada: J sem a concordância fica de 9 % a 23 % abaixo da tabela (a solução de Prandtl
                // com malha fina fecha com ela dentro de 6 %), e Cw do U fica até 16 % acima. Registrado, sem fonte
                // para a correção; o teste só segura a faixa.
                Assert.InRange(jErr, -0.24, 0.0);
                Assert.InRange(cwErr, -0.04, 0.16);
            }
            else
            {
                var inconsistent = d.StartsWith("UB 610 x") || d.StartsWith("UB 686 x 254");
                Assert.True(Math.Abs(jErr) <= (inconsistent ? 0.12 : jOutside.GetValueOrDefault(d, 0.02)), $"{d}, J: {jErr:P1}");
                Assert.True(Math.Abs(cwErr) <= cwOutside.GetValueOrDefault(d, 0.02), $"{d}, Cw: {cwErr:P1}");
            }
            checkedCount++;
        }
        Assert.True(checkedCount > 600, $"{checkedCount} perfis conferidos");
    }

    [Fact]
    public void Mesa_inclinada_com_tf_medido_fora_do_meio_do_balanco()
    {
        // No IPN a norma mede tf a um quarto da largura da mesa; no meio do balanço a espessura é
        // tf − inclinação·tw/4 (solução fechada da mesa em cunha).
        var p = ProfileCatalogs.European.Find("IPN 200");
        var section = Assert.IsType<TaperedISection>(p.Section);
        Check.Near((p["tf"] - 0.14 * p["tw"] / 4) * 1e-3, section.Tf);
        Check.Near(0.14, section.Slope);
    }

    [Fact]
    public void Formados_a_frio_area_do_contorno_igual_a_espessura_vezes_a_tira()
    {
        // Solução fechada: numa chapa dobrada de espessura constante, A = t · comprimento desenvolvido
        // da linha média (retas mais arcos de raio ri + t/2). Confere o contorno com dobras
        // arredondadas de todos os perfis U, UE e L formados a frio cadastrados.
        var count = 0;
        foreach (var p in ProfileCatalogs.All.SelectMany(c => c.Profiles))
        {
            if (p.Section is not ColdFormedSectionBase cf) continue;
            Near(cf.T * cf.DevelopedLength, p.Properties.Area, relative: 1e-6);
            Near(cf.DevelopedLength * Math.Pow(cf.T, 3) / 3, p.Properties.J);
            count++;
        }
        Assert.Equal(48 + 52 + 317 + 140 + 470 + 37 + 35 + 23 + 25 + 7 + 24, count);
    }

    [Fact]
    public void Tubos_retangulares_area_pela_formula_fechada()
    {
        // A = 2t(b + h − 2t) − (4 − π)(ro² − ri²), com ro o raio externo dos cantos e ri = ro − t.
        foreach (var p in ProfileCatalogs.ArcelorMittalTubesAndColdFormed.Profiles.Where(x => x.Shape == ProfileShape.RectangularTube))
        {
            double b = p["b"] * 1e-3, h = p["h"] * 1e-3, t = p["t"] * 1e-3, ro = p["r"] * 1e-3, ri = ro - t;
            Near(2 * t * (b + h - 2 * t) - (4 - Math.PI) * (ro * ro - ri * ri), p.Properties.Area, relative: 1e-6);
            Assert.Equal(2 * p["t"], p["r"]);
        }
    }

    [Fact]
    public void Catalogo_do_usuario_e_so_formato_e_cotas()
    {
        const string json = """
        {
          "catalogo": "Meu catálogo", "fabricante": "Sardo", "fonte": "teste", "unidade": "mm",
          "familias": [
            {"familia": "VS", "descricao": "Viga soldada", "formato": "I", "cotas": ["d", "bf", "tw", "tf"],
             "perfis": [["VS 400 x 49", 400, 200, 6.3, 9.5]]},
            {"familia": "Tubo", "formato": "tubo-retangular", "cotas": ["b", "h", "t", "r"],
             "perfis": [["Tubo 80 x 120 x 4", 80, 120, 4, 8, "meu tubo"]]}
          ]
        }
        """;
        var catalog = ProfileCatalog.Load(new MemoryStream(Encoding.UTF8.GetBytes(json)));

        var vs = catalog.Find("vs 400x49");
        var soldado = new ISection(0.400, 0.200, 0.0063, 0.0095).Properties;
        Near(soldado.Area, vs.Properties.Area);
        Near(soldado.Ix, vs.Properties.Ix);
        Near(soldado.J, vs.Properties.J);
        Near(49, vs.MassPerMeter, relative: 2e-2);
        Assert.Equal("meu tubo", catalog.Find("Tubo 80 x 120 x 4").Alias);
        Assert.Equal(2, catalog.Families.Count);

        var invalid = json.Replace("\"formato\": \"I\"", "\"formato\": \"estrela\"");
        Assert.Throws<InvalidDataException>(() => ProfileCatalog.Load(new MemoryStream(Encoding.UTF8.GetBytes(invalid))));
        var repeated = json.Replace("[\"VS 400 x 49\", 400, 200, 6.3, 9.5]", "[\"VS 400 x 49\", 400, 200, 6.3, 9.5], [\"VS 400 x 49,0\", 400, 200, 6.3, 9.5]");
        Assert.Throws<InvalidDataException>(() => ProfileCatalog.Load(new MemoryStream(Encoding.UTF8.GetBytes(repeated))));
    }

    private static string CatalogFile(ProfileCatalog c) =>
        c == ProfileCatalogs.Gerdau ? "gerdau-w-hp"
        : c == ProfileCatalogs.ArcelorMittalRolled ? "arcelormittal-perfis"
        : c == ProfileCatalogs.ArcelorMittalBars ? "arcelormittal-barras"
        : c == ProfileCatalogs.ArcelorMittalTubesAndColdFormed ? "arcelormittal-tubos-dobrados"
        : c == ProfileCatalogs.ArcelorMittalSpiralTubes ? "arcelormittal-tubos-helicoidais"
        : c == ProfileCatalogs.Nbr15980 ? "abnt-nbr-15980"
        : c == ProfileCatalogs.Nbr5884 ? "abnt-nbr-5884"
        : c == ProfileCatalogs.Nbr15279 ? "abnt-nbr-15279"
        : c == ProfileCatalogs.Nbr6355 ? "abnt-nbr-6355"
        : c == ProfileCatalogs.Meincol ? "meincol"
        : c == ProfileCatalogs.AcoCearense ? "aco-cearense"
        : c == ProfileCatalogs.CypeComplement ? "cype-complemento"
        : c == ProfileCatalogs.European ? "europa-en"
        : c == ProfileCatalogs.GerdauBarsAndShapes ? "gerdau-barras-perfis"
        : c == ProfileCatalogs.Nbr7590 ? "abnt-nbr-7590"
        : c == ProfileCatalogs.AiscAngles ? "aisc-cantoneiras"
        : c == ProfileCatalogs.Aluminum ? "aluminio-aa"
        : c == ProfileCatalogs.Comiaco ? "comiaco"
        : "isoeste";

    [Theory]
    [InlineData("Z 100 x 50 x 1,52", 100, 50, 1.52)]
    [InlineData("Z 350 x 90 x 3,00", 350, 90, 3.00)]
    public void Comiaco_Z_simples_area_pela_linha_media(string designation, double h, double b, double t)
    {
        // Solução fechada: trechos retos da linha média mais os dois cantos de raio médio rm = ri + t/2 (ri = t).
        var p = ProfileCatalogs.Comiaco.Find(designation)!;
        Assert.Equal(ProfileShape.ColdFormedZ, p.Shape);
        var rm = 1.5 * t;
        var area = t * ((h - 4 * t) + 2 * (b - 2 * t) + Math.PI * rm);
        Near(area * 1e-6, p.Properties.Area, relative: 1e-3);
    }

    private static void Rel(double expected, double actual, double tol, CatalogProfile p, string what) =>
        Assert.True(Math.Abs(actual / expected - 1) <= tol,
            $"{p.Designation}, {what}: tabelado {expected}, calculado {actual} (tolerância {tol:P1}).");
}
