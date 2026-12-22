using System.Text;
using Reacao.Catalogs.Slabs;
using Xunit;

namespace Reacao.Catalogs.Tests;

/// <summary>Catálogo de componentes de laje (ADR 0132) e tabelas de capacidade do fabricante.</summary>
public class SlabCatalogTests
{
    private static Stream Json(string s) => new MemoryStream(Encoding.UTF8.GetBytes(s));

    [Fact]
    public void Catalogo_embutido_com_fonte_em_cada_item()
    {
        var c = SlabCatalog.Embedded;
        Assert.Equal(22, c.LatticeGirders.Count);
        Assert.Equal(18, c.RibForms.Count);
        Assert.Equal(12, c.HollowCorePanels.Count);
        Assert.Equal(6, c.SteelDecks.Count);
        // Enchimentos genéricos do Gibi de Lajes Treliçadas (Gerdau, p. 7): lajota 7 alturas x 3 larguras, EPS idem.
        Assert.Equal(42, c.FillerBlocks.Count);
        Assert.Equal(250, c.FillerBlocks.Single(b => b.Designation == "EPS H25 47x100").Height);
        Assert.All(c.FillerBlocks, x => Assert.False(string.IsNullOrWhiteSpace(x.Source)));
        Assert.All(c.Designations, d => Assert.NotNull(c.Find(d)));
        Assert.All(c.LatticeGirders, x => Assert.False(string.IsNullOrWhiteSpace(x.Source)));
        Assert.All(c.HollowCorePanels, x => Assert.False(string.IsNullOrWhiteSpace(x.Source)));
        Assert.All(c.RibForms, x => Assert.False(string.IsNullOrWhiteSpace(x.Source)));
        Assert.All(c.SteelDecks, x => Assert.False(string.IsNullOrWhiteSpace(x.Source)));

        // TB 8L: banzos inferiores 2 × Ø4,2 → 2·π·4,2²/4 = 27,71 mm²; superior Ø6 → 28,27 mm² (solução fechada).
        var tb = Assert.IsType<LatticeGirder>(c.Find("tb 8l"));
        Assert.Equal(80, tb.Height);
        Assert.Equal(27.709e-6, tb.BottomChordArea, 9);
        Assert.Equal(28.274e-6, tb.TopChordArea, 9);

        // BPM LAB 20: 276 kg/m² × 9,80665 = 2,707 kN/m².
        Assert.Equal(2.707, Assert.IsType<HollowCorePanel>(c.Find("BPM LAB 20")).SelfWeight, 3);
        Assert.Null(c.Find("TB 99"));
    }

    [Fact]
    public void Treliças_TR_conferem_com_o_codigo_da_designacao()
    {
        // TR hh s d i: altura em cm e os diâmetros dos banzos e da diagonal em mm (4 = 4,2 mm), como na NBR 14862.
        static double D(char c) => c == '4' ? 4.2 : c - '0';
        var tr = SlabCatalog.Embedded.LatticeGirders.Where(t => t.Designation.StartsWith("TR ")).ToList();
        Assert.Equal(10, tr.Count);
        Assert.All(tr, t =>
        {
            var code = t.Designation[3..];
            Assert.Equal(int.Parse(code[..2]) * 10, t.Height);
            Assert.Equal(D(code[2]), t.TopChord);
            Assert.Equal(D(code[3]), t.Diagonal);
            Assert.Equal(D(code[4]), t.BottomChord);
        });
    }

    [Fact]
    public void Cubetas_Atex_consumo_de_concreto_e_vazio_pela_geometria()
    {
        var c = SlabCatalog.Embedded;
        // Atex 610, molde de 16 cm (catálogo Atex, tabela da 610): volume de concreto 0,091 / 0,116 / 0,141 m³/m²
        // com lâmina de 5 / 7,5 / 10 cm.
        var h16 = ((RibForm)c.Find("Atex 610")!).At(160)!;
        Assert.Equal(0.091, h16.ConcreteVolume(50), 3);
        Assert.Equal(0.141, h16.ConcreteVolume(100), 3);
        // Atex 610U, molde de 16 cm: peso próprio 1,80 kN/m² com lâmina de 5 cm e concreto de 25 kN/m³ → 0,072 m³/m².
        Assert.Equal(0.072, ((RibForm)c.Find("Atex 610U")!).At(160)!.ConcreteVolume(50), 3);

        // O vazio confere com a fôrma de tronco de pirâmide (bidirecional) ou de prisma trapezoidal (unidirecional) no
        // entre-eixo da designação: (s − br)²·h/s² ou (s − br)·h/s. A 600U (5 a 10 % a mais) fica de fora.
        Assert.All(c.RibForms.Where(f => f.Designation != "Atex 600U"), f => Assert.All(f.Heights, h =>
        {
            var gap = (f.RibSpacing - h.RibMean) / f.RibSpacing;
            var estimate = (f.Bidirectional ? gap * gap : gap) * h.Height * 1e-3;
            Assert.True(Math.Abs(estimate / h.Void - 1) < 0.04, $"{f.Designation} h {h.Height}: {estimate:F4} × {h.Void}");
        }));
    }

    [Fact]
    public void Steel_deck_massa_pela_chapa_desenvolvida()
    {
        // SD 73/850: nervura de 73 mm, mesa superior 118, base 166, passo 284 → 1,3721 m de chapa por metro de largura
        // (linha média, cantos vivos). Massa = t · comprimento · 7850 kg/m³; a tabela fica até 3 % acima (mossas e aba).
        var d = (SteelDeck)SlabCatalog.Embedded.Find("SD 73/850")!;
        Assert.Equal(1.3721, d.DevelopedPerMeter!.Value, 4);
        for (var i = 0; i < d.Thicknesses.Count; i++)
        {
            var mass = d.Thicknesses[i] * 1e-3 * d.DevelopedPerMeter.Value * 7850;
            Assert.InRange(d.Masses![i] / mass, 1.0, 1.04);
        }
        Assert.Null(((SteelDeck)SlabCatalog.Embedded.Find("MBP-SD-75")!).DevelopedPerMeter);
    }

    [Fact]
    public void Steel_deck_MBP_do_site()
    {
        // MBP-SD-67 (desenho em mbp.com.br, 22/12/2026): passo 300, mesa 122, base 185, nervura 67 →
        // por passo 122 + (300 − 185) + 2·√(31,5² + 67²) = 385,07 mm, ou 1,2836 m de chapa por metro.
        var sd67 = (SteelDeck)SlabCatalog.Embedded.Find("MBP-SD-67")!;
        Assert.Equal(1.2836, sd67.DevelopedPerMeter!.Value, 4);

        // MBP-SD-50: tabela de propriedades físicas do site, sem o centro geométrico.
        var sd50 = (SteelDeck)SlabCatalog.Embedded.Find("MBP-SD-50")!;
        var props = sd50.Properties!;
        Assert.Equal([912.0, 1092, 1452], props.Select(q => q.Area));
        Assert.Equal(432545, props[0].Inertia);
        Assert.All(props, q => Assert.Null(q.Centroid));
    }

    [Fact]
    public void Steel_deck_Metform_propriedades_conferem_com_a_geometria()
    {
        // MF-75 (catálogo Metform): nervura de 75 mm, mesa 119, base 155, passo 274 → 1,4316 m de chapa por metro.
        // Área de aço pela espessura de projeto (0,76 mm): 1088 mm²/m contra 1112 da tabela (mossas, 2 %).
        var mf75 = (SteelDeck)SlabCatalog.Embedded.Find("MF-75")!;
        Assert.Equal(1.4316, mf75.DevelopedPerMeter!.Value, 4);
        for (var i = 0; i < mf75.Thicknesses.Count; i++)
        {
            var q = mf75.Properties![i];
            Assert.InRange(q.Area / (q.DesignThickness * mf75.DevelopedPerMeter.Value * 1000), 1.0, 1.04);
        }

        // Nervura simétrica (mesas iguais em cima e embaixo): centro de gravidade perto da meia altura (a altura total da
        // tabela passa um pouco da nominal). O módulo da tabela é o efetivo, abaixo de I / CG (flambagem local).
        foreach (var name in new[] { "MF-50", "MF-75" })
        {
            var d = (SteelDeck)SlabCatalog.Embedded.Find(name)!;
            Assert.All(d.Properties!, q =>
            {
                Assert.InRange(q.Centroid!.Value / (d.RibHeight / 2), 0.99, 1.06);
                Assert.True(q.SectionModulus < q.Inertia / q.Centroid.Value);
            });
        }
    }

    [Theory]
    [InlineData("""{"steelDeck": [{"designacao": "D", "alturaNervura": 73, "larguraUtil": 850, "espessuras": [0.8, 0.95], "fabricante": "x", "fonte": "y", "propriedades": [{"espessuraProjeto": 0.76, "area": 1112, "inercia": 1017138, "modulo": 22710, "centroide": 37.49}]}]}""")]
    [InlineData("""{"steelDeck": [{"designacao": "D", "alturaNervura": 73, "larguraUtil": 850, "espessuras": [0.8], "fabricante": "x", "fonte": "y", "passo": 284}]}""")]
    [InlineData("""{"steelDeck": [{"designacao": "D", "alturaNervura": 73, "larguraUtil": 850, "espessuras": [0.8], "fabricante": "x", "fonte": "y", "passo": 284, "larguraSuperior": 170, "larguraInferior": 166}]}""")]
    [InlineData("""{"steelDeck": [{"designacao": "D", "alturaNervura": 73, "larguraUtil": 850, "espessuras": [0.8, 0.95], "fabricante": "x", "fonte": "y", "massas": [8.87]}]}""")]
    [InlineData("""{"cubetas": [{"designacao": "C", "bidirecional": true, "entreEixo": 610, "alturas": [{"altura": 160, "nervuraInferior": 700, "nervuraSuperior": 99, "vazio": 0.1}], "fabricante": "x", "fonte": "y"}]}""")]
    public void Geometria_incoerente_e_recusada(string json) =>
        Assert.Throws<InvalidDataException>(() => SlabCatalog.Load(Json(json)));

    [Theory]
    [InlineData("""{"trelicas": [{"designacao": "T1", "altura": 0, "banzoSuperior": 6, "diagonal": 4.2, "banzoInferior": 5, "massa": 1, "fabricante": "x", "fonte": "y"}]}""")]
    [InlineData("""{"enchimentos": [{"designacao": "B1", "material": "isopor", "altura": 80, "largura": 300, "comprimento": 1000, "fabricante": "x", "fonte": "y"}]}""")]
    [InlineData("""{"steelDeck": [{"designacao": "D", "alturaNervura": 50, "larguraUtil": 915, "espessuras": [], "fabricante": "x", "fonte": "y"}], "cubetas": []}""")]
    [InlineData("""{"enchimentos": [{"designacao": "B1", "material": "EPS", "altura": 80, "largura": 300, "comprimento": 1000, "fabricante": "x", "fonte": "y"}, {"designacao": "b1", "material": "EPS", "altura": 120, "largura": 300, "comprimento": 1000, "fabricante": "x", "fonte": "y"}]}""")]
    public void Itens_invalidos_sao_recusados(string json) =>
        Assert.Throws<InvalidDataException>(() => SlabCatalog.Load(Json(json)));

    [Fact]
    public void Catalogo_do_usuario_com_vigota_e_enchimento()
    {
        var c = SlabCatalog.Load(Json("""
            {"vigotas": [{"designacao": "VT 12", "largura": 120, "altura": 30, "barras": 2, "diametro": 6.3, "fabricante": "Usuário", "fonte": "medida na obra"}],
             "enchimentos": [{"designacao": "EPS H8 30", "material": "EPS", "altura": 80, "largura": 300, "comprimento": 1000, "fabricante": "Usuário", "fonte": "medida na obra"}]}
            """));
        Assert.Equal(2, Assert.IsType<PrecastJoist>(c.Find("VT 12")).Bars);
        Assert.Equal("EPS", Assert.IsType<FillerBlock>(c.Find("EPS H8 30")).Material);
    }

    [Fact]
    public void Tabela_de_capacidade_interpola_entre_vaos()
    {
        var t = CapacityTable.Load(Json("""
            {"item": "TATU 20", "grandeza": "sobrecarga", "condicao": "capa de 5 cm", "vaos": [4, 5, 6], "valores": [10, 6, 3], "fonte": "teste"}
            """));
        Assert.Equal(10, t.At(4));
        Assert.Equal(8, t.At(4.5)!.Value, 12);
        Assert.Equal(4.5, t.At(5.5)!.Value, 12);
        Assert.Equal(3, t.At(6));
        Assert.Null(t.At(3.9));
        Assert.Null(t.At(6.1));
    }

    [Theory]
    [InlineData("""{"item": "x", "grandeza": "flecha", "vaos": [4], "valores": [1], "fonte": "t"}""")]
    [InlineData("""{"item": "x", "grandeza": "momento", "vaos": [5, 4], "valores": [1, 2], "fonte": "t"}""")]
    [InlineData("""{"item": "x", "grandeza": "momento", "vaos": [4, 5], "valores": [1], "fonte": "t"}""")]
    public void Tabela_de_capacidade_invalida_e_recusada(string json) =>
        Assert.Throws<InvalidDataException>(() => CapacityTable.Load(Json(json)));
}
