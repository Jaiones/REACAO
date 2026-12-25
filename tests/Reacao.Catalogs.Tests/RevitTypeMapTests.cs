using Reacao.Catalogs.Profiles;

namespace Reacao.Catalogs.Tests;

/// <summary>Correspondência entre os tipos de família do Revit e os perfis do catálogo.</summary>
public class RevitTypeMapTests
{
    // W 310 x 38,7 (Gerdau, tabela de bitolas): d 310, bf 165, tw 5,8, tf 9,7 mm; em polegadas, W 12 x 26.
    private static readonly Dictionary<string, double> W310 = new() { ["d"] = 0.310, ["bf"] = 0.165, ["tw"] = 0.0058, ["tf"] = 0.0097 };

    [Theory]
    [InlineData("W310X38.7")]
    [InlineData("W 310x38,70")]
    [InlineData("W12X26")]
    public void Tipo_achado_pelo_nome_ou_pela_designacao_em_polegadas(string revitType)
    {
        Assert.Equal("W 310 x 38,7", RevitTypeMap.Find(revitType)!.Designation);
        Assert.Equal("W 310 x 38,7", RevitTypeMap.Find(revitType, W310)!.Designation);
    }

    [Fact]
    public void Cotas_conferem_o_nome_e_acham_o_perfil_de_nome_livre()
    {
        // Nome livre do template: as quatro cotas acham o perfil.
        Assert.Equal("W 310 x 38,7", RevitTypeMap.Find("Viga I 310", W310)!.Designation);

        // Nome de um perfil, cotas de outro: vale o perfil das cotas.
        var other = new Dictionary<string, double>(W310) { ["tf"] = 0.0108, ["tw"] = 0.0058, ["bf"] = 0.165, ["d"] = 0.313 };
        Assert.NotEqual("W 310 x 38,7", RevitTypeMap.Find("W310X38.7", other)?.Designation);

        // Cotas que não existem no catálogo, ou poucas cotas para separar as bitolas: nada.
        Assert.Null(RevitTypeMap.Find("Viga I 310", new Dictionary<string, double>(W310) { ["tf"] = 0.0123 }));
        Assert.Null(RevitTypeMap.Find("Viga", new Dictionary<string, double> { ["d"] = 0.310 }));
    }

    [Fact]
    public void Parametros_para_criar_o_tipo_em_metros()
    {
        var p = RevitTypeMap.Find("W 310 x 38,7")!;
        var (name, values) = RevitTypeMap.TypeFor(p, new Dictionary<string, string> { ["Altura"] = "d", ["Largura"] = "bf", ["Espessura da mesa"] = "tf", ["Inexistente"] = "x" });
        Assert.Equal("W 310 x 38,7", name);
        Assert.Equal(3, values.Count);
        Assert.Equal(0.310, values["Altura"], 9);
        Assert.Equal(0.165, values["Largura"], 9);
        Assert.Equal(0.0097, values["Espessura da mesa"], 9);
    }

    // Nomes dos tipos do template do João (projeto do Supermercado Dubairro, lista em /mnt/project-files/revit/).
    [Theory]
    [InlineData("C100x50x17x2.65", "UE 100 x 50 x 17 x 2,65")]
    [InlineData("▢ C150x70x30x3.00 mm", null)]
    [InlineData("H80x40x2.00", "Tubo 80 x 40 x 2,00")]
    [InlineData("U127x50x3.00", "U 127 x 50 x 3,00")]
    [InlineData("▢150x50x4.75", "U 150 x 50 x 4,75")]
    [InlineData("L 1 x 3/16\"", "L 25,40 x 4,76")]
    [InlineData("└ ┘ 1.1/2 x 1/8\"", "L 38,10 x 3,17")]
    [InlineData("└ ┘ 2  x 3/16\"", "L 50,80 x 4,76")]
    [InlineData("3/8\"", "Redondo 9,53")]
    [InlineData("UC305x305x97", "UC 305 x 305 x 97")]
    [InlineData("W200X35.9", "W 200 x 35,9")]
    public void Nomes_do_template_do_Joao(string revitType, string? designation) =>
        Assert.Equal(designation, RevitTypeMap.Find(revitType)?.Designation);

    [Fact]
    public void Disposicao_pelo_simbolo_do_nome()
    {
        Assert.Equal(CompositeArrangement.DoubleBox, RevitTypeMap.Arrangement("▢127x50x3.00"));
        Assert.Equal(CompositeArrangement.DoubleTee, RevitTypeMap.Arrangement("└ ┘ 2  x 3/16\""));
        Assert.Equal(CompositeArrangement.Single, RevitTypeMap.Arrangement("U127x50x3.00"));
    }

    [Fact]
    public void Polegadas_em_mm()
    {
        Assert.Equal(38.1, RevitTypeMap.Inch("1.1/2"), 9);
        Assert.Equal(4.7625, RevitTypeMap.Inch("3/16"), 9);
        Assert.Equal(50.8, RevitTypeMap.Inch("2"), 9);
    }

    [Fact]
    public void Parametros_da_familia_C_do_template()
    {
        // Tipo C100x50x17x2.65 do template: D 100, B 50, d 17, t e r 2,65, R 5,3 (raio externo = ri + t).
        var (_, v) = RevitTypeMap.TypeFor(RevitTypeMap.Find("C100x50x17x2.65")!, RevitTypeMap.TemplateFamilies["Perfil Tipo C - Simples"]);
        Assert.Equal(0.100, v["D"], 9);
        Assert.Equal(0.050, v["B"], 9);
        Assert.Equal(0.017, v["d"], 9);
        Assert.Equal(0.00265, v["t"], 9);
        Assert.Equal(0.00265, v["r"], 9);
        Assert.Equal(0.0053, v["R"], 9);
    }
}
