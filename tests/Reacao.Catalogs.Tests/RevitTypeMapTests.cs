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
        var (name, values) = RevitTypeMap.TypeFor(p, new Dictionary<string, string> { ["d"] = "Altura", ["bf"] = "Largura", ["tf"] = "Espessura da mesa", ["x"] = "Inexistente" });
        Assert.Equal("W 310 x 38,7", name);
        Assert.Equal(3, values.Count);
        Assert.Equal(0.310, values["Altura"], 9);
        Assert.Equal(0.165, values["Largura"], 9);
        Assert.Equal(0.0097, values["Espessura da mesa"], 9);
    }
}
