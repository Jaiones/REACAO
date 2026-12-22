using Reacao.Catalogs.Profiles;
using Reacao.Core.Model;

namespace Reacao.Catalogs.Tests;

/// <summary>Seção sem referência ao catálogo (arquivo antigo, importado) ligada pelo nome e conferida pelas propriedades.</summary>
public class CatalogLinkTests
{
    // W 360 x 32,9 como gravado no exemplo galpao-20x18 (propriedades do catálogo, sem a referência).
    private static Section W360(string name = "W 360 x 32,9", double area = 0.004208210657883068) =>
        new(name, area, 8.357675235242163e-05, 2.911749469215415e-06, 9.157135802512282e-08, 0, 0, 8.439724034955065e-08);

    [Theory]
    [InlineData("W 360 x 32,9")]
    [InlineData("W360X32.9")]
    public void Nome_e_propriedades_ligam_ao_catalogo(string name)
    {
        var linked = CatalogLink.Linked(W360(name))!;
        Assert.Equal("W 360 x 32,9", linked.Profile!.Designation);
        Assert.Equal(SectionAxis.X, linked.AxisOnLocalY);
        Assert.Equal(W360().Area, linked.Area); // as propriedades ficam como estavam
    }

    [Fact]
    public void Propriedades_diferentes_ou_nome_desconhecido_nao_ligam()
    {
        Assert.Null(CatalogLink.Linked(W360(area: 0.005)));
        Assert.Null(CatalogLink.Linked(W360("Viga 1")));
        var already = CatalogLink.Linked(W360())!;
        Assert.Null(CatalogLink.Linked(already));
    }
}
