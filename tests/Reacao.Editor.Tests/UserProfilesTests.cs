using System.Globalization;
using Reacao.Catalogs.Profiles;
using Reacao.Core.Model;
using Reacao.Editor.Catalog;
using Reacao.Editor.Scene;
using Xunit;

namespace Reacao.Editor.Tests;

// Cadastro de perfis do usuário. Não há cálculo novo: as propriedades vêm das mesmas classes de seção dos catálogos
// embutidos (testadas em Reacao.Catalogs.Tests). Aqui se confere que o perfil cadastrado pelas cotas dá exatamente o
// mesmo resultado que a linha do catálogo, a gravação no formato de docs/catalogos.md e as validações da tela.

public class UserProfilesTests
{
    private static UserProfile W150() => new("Meu W 150", "I",
        new Dictionary<string, double> { ["d"] = 148, ["bf"] = 100, ["tw"] = 4.3, ["tf"] = 4.9, ["r"] = 10 });

    private static readonly Func<string, IReadOnlyList<CatalogProfile>> NoEmbedded = _ => [];

    [Fact]
    public void Profile_registered_by_dimensions_matches_the_catalog_row()
    {
        // Cotas da linha "W 150 x 13,0" do catálogo Gerdau embutido (gerdau-w-hp.json).
        var (profile, error) = UserProfiles.Build(W150(), []);
        Assert.Null(error);
        var reference = ProfileCatalogs.Gerdau.Find("W 150 x 13,0").Properties;
        Assert.Equal(reference.Area, profile!.Properties.Area, 12);
        Assert.Equal(reference.Ix, profile.Properties.Ix, 15);
        Assert.Equal(reference.Iy, profile.Properties.Iy, 15);
        Assert.Equal(reference.J, profile.Properties.J, 15);
    }

    [Fact]
    public void Cold_formed_profile_matches_the_nbr_6355_row()
    {
        var p = new UserProfile("Ue teste", "UE-dobrado",
            new Dictionary<string, double> { ["bw"] = 50, ["bf"] = 25, ["D"] = 10, ["t"] = 1.2, ["ri"] = 1.2 });
        var (profile, error) = UserProfiles.Build(p, [], NoEmbedded);
        Assert.Null(error);
        var reference = ProfileCatalogs.Nbr6355.Find("Ue 50 x 25 x 10 x 1,20").Properties;
        Assert.Equal(reference.Area, profile!.Properties.Area, 12);
        Assert.Equal(reference.Ix, profile.Properties.Ix, 15);
    }

    [Fact]
    public void Json_round_trip_keeps_profiles_and_follows_the_catalog_format()
    {
        var list = new List<UserProfile>
        {
            W150(),
            new("Tubo 100x50", "tubo-retangular", new Dictionary<string, double> { ["b"] = 50, ["h"] = 100, ["t"] = 3, ["r"] = 6 }),
            new("Ch 50x6", "chata", new Dictionary<string, double> { ["b"] = 50, ["t"] = 6 }),
            new("I sem raio", "I", new Dictionary<string, double> { ["d"] = 200, ["bf"] = 100, ["tw"] = 5, ["tf"] = 8 }),
        };
        var json = UserProfiles.ToJson(list);
        Assert.Contains("\"formato\": \"tubo-retangular\"", json);
        Assert.Contains("\"unidade\": \"mm\"", json);

        var back = UserProfiles.FromJson(json);
        Assert.Equal(4, back.Count);
        var w = back.Single(p => p.Designation == "Meu W 150");
        Assert.Equal(4.9, w.Dimensions["tf"]);
        Assert.Equal(10, w.Dimensions["r"]);
        // A cota opcional que ficou em branco continua em branco depois de gravar e ler.
        Assert.False(back.Single(p => p.Designation == "I sem raio").Dimensions.ContainsKey("r"));

        var catalog = UserProfiles.ToCatalog(back);
        Assert.Equal(UserProfiles.Manufacturer, catalog.Manufacturer);
        Assert.True(catalog.TryFind("Tubo 100x50", out var tube));
        Assert.Equal(ProfileShape.RectangularTube, tube.Shape);
    }

    [Fact]
    public void Validation_rejects_missing_dimensions_repeated_names_and_impossible_geometry()
    {
        var p = W150();
        Assert.Contains("já existe no catálogo", UserProfiles.Build(p with { Designation = "W 150 x 13,0" }, []).Error);
        Assert.Contains("Já existe um perfil do usuário", UserProfiles.Build(p, ["meu w 150"], NoEmbedded).Error);
        Assert.Contains("designação", UserProfiles.Build(p with { Designation = "  " }, [], NoEmbedded).Error);

        var missing = new Dictionary<string, double>(p.Dimensions);
        missing.Remove("tw");
        Assert.Contains("tw", UserProfiles.Build(p with { Dimensions = missing }, [], NoEmbedded).Error);

        var negative = new Dictionary<string, double>(p.Dimensions) { ["bf"] = -1 };
        Assert.Contains("bf", UserProfiles.Build(p with { Dimensions = negative }, [], NoEmbedded).Error);

        // Mesas mais grossas que a altura: a seção não existe.
        var thick = new Dictionary<string, double>(p.Dimensions) { ["tf"] = 80 };
        Assert.NotNull(UserProfiles.Build(p with { Dimensions = thick }, [], NoEmbedded).Error);
    }

    [Fact]
    public void Defaults_follow_the_conventions_of_the_embedded_catalogs()
    {
        var ue = UserProfiles.Shape("UE-dobrado");
        Assert.Equal(2.0, ue.Defaults(new Dictionary<string, double> { ["t"] = 2 })["ri"]);
        Assert.Equal(12.0, ue.Defaults(new Dictionary<string, double> { ["t"] = 8 })["ri"]); // 1,5t acima de 6,3 mm
        Assert.Equal(6.0, UserProfiles.Shape("tubo-retangular").Defaults(new Dictionary<string, double> { ["t"] = 3 })["r"]);
        Assert.Empty(UserProfiles.Shape("I").Defaults(new Dictionary<string, double> { ["t"] = 3 }));
    }

    [Fact]
    public void Registry_adds_user_series_to_the_library_and_the_outline_source()
    {
        var registry = new UserProfileRegistry();
        var outlines = new CatalogOutlineSource(registry);
        var section = new Section("Meu W 150", 1, 1, 1, 1);
        Assert.True(outlines.Find(section)!.IsEquivalent); // ainda não cadastrado: retângulo equivalente
        Assert.Same(ProfileLibrary.Embedded, registry.Library);

        registry.Set([W150()]);
        Assert.NotNull(registry.Find("Meu W 150"));
        Assert.NotNull(registry.Find("W 150 x 13,0"));
        Assert.Contains(registry.Library.Series(Fabrication.Rolled, ProfileShape.ParallelFlangeI),
            s => s.Catalog.Manufacturer == UserProfiles.Manufacturer);
        Assert.False(outlines.Find(section)!.IsEquivalent); // o cache é refeito quando a lista muda

        registry.Set([]);
        Assert.True(outlines.Find(section)!.IsEquivalent);
    }

    [Fact]
    public void Description_lists_dimensions_in_catalog_order()
    {
        Assert.Equal("d = 148 · bf = 100 · tw = 4,3 · tf = 4,9 · r = 10",
            UserProfiles.Describe(W150(), CultureInfo.GetCultureInfo("pt-BR")));
    }
}

// Material dos perfis do usuário: a massa linear sai da densidade do material do catálogo (CatalogProfile.Density,
// testada em Reacao.Catalogs.Tests/ProfileMaterialTests.cs). Aqui se confere que o cadastro grava e lê material e classe.
public class UserProfileMaterialTests
{
    private static readonly Func<string, IReadOnlyList<CatalogProfile>> NoEmbedded = _ => [];

    private static UserProfile Board(string name, ProfileMaterial m, string? cl = null) =>
        new(name, "chata", new Dictionary<string, double> { ["b"] = 150, ["t"] = 50 }, m, cl);

    [Fact]
    public void Material_and_class_survive_the_json_and_set_the_density()
    {
        var list = new List<UserProfile>
        {
            Board("Aço 150x50", ProfileMaterial.Steel),
            Board("Tábua D30", ProfileMaterial.Timber, "D30"),
            Board("Tábua sem classe", ProfileMaterial.Timber),
            Board("Alu 150x50", ProfileMaterial.Aluminium),
            Board("Viga 15x5", ProfileMaterial.Concrete),
        };
        var json = UserProfiles.ToJson(list);
        Assert.Contains("\"classe\": \"D30\"", json);
        var back = UserProfiles.FromJson(json);
        Assert.Equal(ProfileMaterial.Timber, back.Single(p => p.Designation == "Tábua D30").Material);
        Assert.Equal("D30", back.Single(p => p.Designation == "Tábua D30").TimberClass);
        Assert.Null(back.Single(p => p.Designation == "Tábua sem classe").TimberClass);

        var catalog = UserProfiles.ToCatalog(back);
        Assert.Equal(CatalogProfile.SteelDensity, catalog.Find("Aço 150x50").Density);
        Assert.Equal(625, catalog.Find("Tábua D30").Density); // D30, NBR 7190-1:2022, densidade a 12 %
        Assert.Equal(CatalogProfile.TimberDensity, catalog.Find("Tábua sem classe").Density);
        Assert.Equal(CatalogProfile.AluminiumDensity, catalog.Find("Alu 150x50").Density);
        Assert.Equal(CatalogProfile.ReinforcedConcreteDensity, catalog.Find("Viga 15x5").Density);
    }

    [Fact]
    public void Unknown_timber_class_is_rejected()
    {
        var (_, error) = UserProfiles.Build(Board("Tábua", ProfileMaterial.Timber, "D99"), [], NoEmbedded);
        Assert.Contains("D99", error);
    }
}

// Trilho e variantes do Z no cadastro: o perfil cadastrado pelas cotas dá o mesmo que a linha do catálogo embutido.
public class UserProfileRailAndZTests
{
    private static readonly Func<string, IReadOnlyList<CatalogProfile>> NoEmbedded = _ => [];

    [Fact]
    public void Rail_registered_by_dimensions_matches_the_nbr_7590_tr37()
    {
        // Cotas da linha TR37 de abnt-nbr-7590.json (ABNT NBR 7590:2012, Anexo A); i = 0,2309 é a tangente de 13°.
        var dims = new Dictionary<string, double>
        {
            ["h"] = 122.24, ["b"] = 122.24, ["c"] = 62.72, ["tw"] = 13.49, ["hc"] = 36.12, ["hp"] = 21.43, ["i"] = 0.2309,
            ["rc"] = 6.35, ["rp"] = 6.35, ["rb"] = 7.94, ["ra"] = 304.8, ["ya"] = 53.78, ["rt"] = 304.8,
        };
        var (profile, error) = UserProfiles.Build(new UserProfile("Meu TR37", "trilho", dims), [], NoEmbedded);
        Assert.Null(error);
        var reference = ProfileCatalogs.Nbr7590.Find("TR37").Properties;
        Assert.Equal(reference.Area, profile!.Properties.Area, 12);
        Assert.Equal(reference.Ix, profile.Properties.Ix, 15);
    }

    [Fact]
    public void Z45_and_unequal_z_survive_the_json_and_match_the_catalog()
    {
        var z45 = new UserProfile("Meu Z45", "ZE45-dobrado",
            new Dictionary<string, double> { ["bw"] = 100, ["bf"] = 50, ["D"] = 17, ["t"] = 1.2, ["ri"] = 1.2 });
        var unequal = new UserProfile("Z desigual", "Z-dobrado-desigual",
            new Dictionary<string, double> { ["bw"] = 200, ["bfs"] = 75, ["bfi"] = 70, ["t"] = 2, ["ri"] = 2 });
        var lipped = new UserProfile("Ze desigual", "ZE-dobrado-desigual",
            new Dictionary<string, double> { ["bw"] = 200, ["bfs"] = 75, ["bfi"] = 70, ["Ds"] = 20, ["Di"] = 18, ["t"] = 2, ["ri"] = 2 });

        var json = UserProfiles.ToJson([z45, unequal, lipped]);
        Assert.Contains("\"anguloEnrijecedor\": 45", json);
        var back = UserProfiles.FromJson(json);
        Assert.Equal("ZE45-dobrado", back.Single(p => p.Designation == "Meu Z45").ShapeKey);
        Assert.Equal("Z-dobrado-desigual", back.Single(p => p.Designation == "Z desigual").ShapeKey);
        Assert.Equal("ZE-dobrado-desigual", back.Single(p => p.Designation == "Ze desigual").ShapeKey);

        // Mesma linha "Z45 100 x 50 x 17 x 1,20" da NBR 6355:2012, Tabela A.5.
        var catalog = UserProfiles.ToCatalog(back);
        var reference = ProfileCatalogs.Nbr6355.Find("Z45 100 x 50 x 17 x 1,20").Properties;
        Assert.Equal(reference.Area, catalog.Find("Meu Z45").Properties.Area, 12);
        Assert.Equal(reference.Ix, catalog.Find("Meu Z45").Properties.Ix, 15);
        Assert.True(catalog.Find("Ze desigual").Properties.Area > catalog.Find("Z desigual").Properties.Area);
    }
}
