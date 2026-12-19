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
        Assert.Equal(8, c.RibForms.Count);
        Assert.Equal(12, c.HollowCorePanels.Count);
        Assert.Equal(4, c.SteelDecks.Count);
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
