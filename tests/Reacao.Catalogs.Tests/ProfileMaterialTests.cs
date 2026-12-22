using System.Text;
using Reacao.Catalogs.Materials;
using Reacao.Catalogs.Profiles;
using Xunit;

namespace Reacao.Catalogs.Tests;

/// <summary>Material dos perfis do usuário: campo "material" (e "classe" na madeira) da família, que dá a massa linear.</summary>
public class ProfileMaterialTests
{
    private static ProfileCatalog Load(string families) => ProfileCatalog.Load(new MemoryStream(Encoding.UTF8.GetBytes(
        $$"""{"catalogo": "Perfis do usuário", "fabricante": "Usuário", "unidade": "mm", "familias": [{{families}}]}""")));

    [Fact]
    public void Massa_linear_pela_densidade_do_material()
    {
        var c = Load("""
            {"familia": "Chata aço", "formato": "chata", "cotas": ["b", "t"], "perfis": [["CH 100 x 10", 100, 10]]},
            {"familia": "Chata alumínio", "formato": "chata", "cotas": ["b", "t"], "material": "aluminio", "perfis": [["CH Al 100 x 10", 100, 10]]},
            {"familia": "Chata concreto", "formato": "chata", "cotas": ["b", "t"], "material": "concreto", "perfis": [["CH C 100 x 10", 100, 10]]},
            {"familia": "Viga D40", "formato": "madeira-retangular", "cotas": ["b", "h"], "material": "madeira", "classe": "d40", "perfis": [["6 x 16", 60, 160]]},
            {"familia": "Viga madeira", "formato": "madeira-retangular", "cotas": ["b", "h"], "material": "madeira", "perfis": [["6 x 12", 60, 120]]}
            """);

        // Área b·t = 1000 mm² = 1e-3 m²; massa = área × densidade.
        Assert.Equal(ProfileMaterial.Steel, c.Find("CH 100 x 10").Material);
        Assert.Equal(7.85, c.Find("CH 100 x 10").MassPerMeter, 6);
        Assert.Equal(ProfileMaterial.Aluminium, c.Find("CH Al 100 x 10").Material);
        Assert.Equal(2.70, c.Find("CH Al 100 x 10").MassPerMeter, 6);
        Assert.Equal(2.50, c.Find("CH C 100 x 10").MassPerMeter, 6);

        // Madeira D40: 750 kg/m³ (NBR 7190-1:2022, TimberClasses); 0,06 × 0,16 = 9,6e-3 m² → 7,2 kg/m.
        var d40 = c.Find("6 x 16");
        Assert.Same(TimberClasses.D40, d40.TimberClass);
        Assert.Equal(7.2, d40.MassPerMeter, 6);
        // Sem classe, a densidade de referência de 600 kg/m³.
        Assert.Null(c.Find("6 x 12").TimberClass);
        Assert.Equal(600 * 0.06 * 0.12, c.Find("6 x 12").MassPerMeter, 6);
    }

    [Theory]
    [InlineData("""{"familia": "X", "formato": "chata", "cotas": ["b", "t"], "material": "vidro", "perfis": [["X", 100, 10]]}""")]
    [InlineData("""{"familia": "X", "formato": "chata", "cotas": ["b", "t"], "material": "aco", "classe": "D30", "perfis": [["X", 100, 10]]}""")]
    [InlineData("""{"familia": "X", "formato": "madeira-retangular", "cotas": ["b", "h"], "material": "madeira", "classe": "C33", "perfis": [["X", 60, 120]]}""")]
    public void Material_ou_classe_invalidos_sao_recusados(string family) =>
        Assert.Throws<InvalidDataException>(() => Load(family));

    [Fact]
    public void Catalogos_embutidos_seguem_pela_fabricacao()
    {
        Assert.Equal(ProfileMaterial.Steel, ProfileCatalogs.Gerdau.Profiles[0].Material);
        Assert.All(ProfileCatalogs.Aluminum.Profiles, p => Assert.Equal(ProfileMaterial.Aluminium, p.Material));
    }
}
