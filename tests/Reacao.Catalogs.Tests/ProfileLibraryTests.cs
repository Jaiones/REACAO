using System.Text;
using Reacao.Catalogs.Profiles;

namespace Reacao.Catalogs.Tests;

/// <summary>Biblioteca em três níveis: fabricação, formato e série (ADR 0014).</summary>
public class ProfileLibraryTests
{
    [Fact]
    public void Biblioteca_agrupa_todos_os_perfis_por_fabricacao_formato_e_serie()
    {
        var library = ProfileLibrary.Embedded;

        Assert.Equal(Enum.GetValues<Fabrication>(), library.Groups.Select(g => g.Fabrication));
        Assert.Equal(ProfileCatalogs.All.Sum(c => c.Profiles.Count), library.ProfileCount);
        Assert.Equal(ProfileCatalogs.All.Sum(c => c.Families.Count), library.Groups.Sum(g => g.Shapes.Sum(s => s.Series.Count)));
        Assert.Equal("Aço laminado", library.Group(Fabrication.Rolled).Label);
        // Todo formato listado tem série, exceto os paramétricos (concreto), montados pelas cotas.
        Assert.All(library.Groups.SelectMany(g => g.Shapes), s => Assert.True(s.Series.Count > 0 || s.Parametric is not null, s.Label));
    }

    [Fact]
    public void Mesmo_formato_reune_as_series_de_varios_fabricantes()
    {
        var library = ProfileLibrary.Embedded;

        var rolledChannel = library.Series(Fabrication.Rolled, ProfileShape.TaperedFlangeChannel);
        Assert.Equal(new[] { "ABNT", "ArcelorMittal" }, rolledChannel.Where(s => s.Catalog.IsBrazilian).Select(s => s.Catalog.Manufacturer).Order());
        // As séries europeias entram no mesmo formato, marcadas pela origem.
        Assert.Contains(rolledChannel, s => s.Origin == "Europa" && s.Label == "Norma europeia (EN) — UPE (Europa)");

        var coldChannel = library.Series(Fabrication.ColdFormed, ProfileShape.ColdFormedChannel).Select(s => s.Catalog.Manufacturer).Distinct().Order();
        Assert.Equal(new[] { "ABNT", "ArcelorMittal", "Biblioteca CYPE 3D", "Grupo Aço Cearense (Sinobras)", "Isoeste Metálica" }, coldChannel);

        // O mesmo formato I aparece em laminado (W e HP) e em soldado (CS, CVS, VS, CE, CVE, VE).
        Assert.Equal(new[] { "HP", "W" }, library.Series(Fabrication.Rolled, ProfileShape.ParallelFlangeI).Where(s => s.Catalog.IsBrazilian).Select(s => s.Family.Name).Order());
        Assert.Equal(6, library.Series(Fabrication.Welded, ProfileShape.ParallelFlangeI).Count);
        Assert.Equal("Gerdau — W", library.Series(Fabrication.Rolled, ProfileShape.ParallelFlangeI).First(s => s.Family.Name == "W").Label);
    }

    [Fact]
    public void Grupos_sem_perfis_e_formatos_que_faltam()
    {
        var library = ProfileLibrary.Embedded;

        // Madeira só com as seções paramétricas (retangular e roliça), sem séries de catálogo.
        Assert.All(library.Group(Fabrication.Timber).Shapes, x => Assert.Empty(x.Series));
        Assert.Equal(2, library.Group(Fabrication.Timber).Shapes.Count);
        Assert.Equal(5, library.Group(Fabrication.Aluminium).Shapes.Count); // cantoneira, I, U e tubos da Aluminum Association
        Assert.Empty(library.Series(Fabrication.Concrete, ProfileShape.ParallelFlangeI));
        Assert.Empty(library.MissingShapes(Fabrication.Rolled));
        // Formatos que o motor já calcula e ainda não têm série cadastrada.
        Assert.Equal(
            new[] { ProfileShape.ColdFormedZ, ProfileShape.ColdFormedLippedAngle, ProfileShape.ColdFormedTrapezoidalHat },
            library.MissingShapes(Fabrication.ColdFormed));
    }

    [Fact]
    public void Formatos_sem_serie_cadastrada_aceitam_catalogo_do_usuario()
    {
        // Z simples, cantoneira enrijecida e cartola de almas inclinadas: o motor calcula, e o usuário
        // cadastra só o formato e as cotas.
        const string json = """
        {
          "catalogo": "Meus dobrados", "fabricante": "Sardo", "fonte": "teste", "unidade": "mm",
          "familias": [
            {"familia": "Z", "formato": "Z-dobrado", "cotas": ["bw", "bf", "t", "ri"],
             "perfis": [["Z 150 x 50 x 2,00", 150, 50, 2, 2]]},
            {"familia": "Z desigual", "formato": "Z-dobrado", "cotas": ["bw", "bfs", "bfi", "t", "ri"],
             "perfis": [["Z 150 x 60 x 50 x 2,00", 150, 60, 50, 2, 2]]},
            {"familia": "LE", "formato": "LE-dobrado", "cotas": ["a", "b", "D", "t", "ri"],
             "perfis": [["LE 60 x 60 x 15 x 2,00", 60, 60, 15, 2, 2]]},
            {"familia": "Ômega", "formato": "cartola-inclinada", "cotas": ["h", "bt", "bb", "bf", "t", "ri"],
             "perfis": [["G 100 x 50 x 25 x 130 x 1,60", 100, 50, 130, 25, 1.6, 1.6]]},
            {"familia": "Ômega enrijecido", "formato": "cartola-inclinada", "cotas": ["h", "bt", "bb", "bf", "D", "t", "ri"],
             "perfis": [["OA 125 x 75 x 30 x 20 x 2,00", 125, 75, 135, 30, 20, 2, 2]]}
          ]
        }
        """;
        var catalog = ProfileCatalog.Load(new MemoryStream(Encoding.UTF8.GetBytes(json)));
        var library = new ProfileLibrary(new[] { catalog });

        Assert.Equal(2, library.Series(Fabrication.ColdFormed, ProfileShape.ColdFormedZ).Count);
        Assert.Single(library.Series(Fabrication.ColdFormed, ProfileShape.ColdFormedLippedAngle));
        Assert.Equal(2, library.Series(Fabrication.ColdFormed, ProfileShape.ColdFormedTrapezoidalHat).Count);
        Assert.All(catalog.Profiles, p =>
        {
            Assert.True(p.Properties.Area > 0 && p.Properties.Ix > 0 && p.Properties.Iy > 0, p.Designation);
            Assert.True(p.MassPerMeter > 1 && p.MassPerMeter < 10, p.Designation);
        });
        Assert.IsType<Reacao.Catalogs.Sections.ColdFormedTrapezoidalHatSection>(catalog.Find("OA 125 x 75 x 30 x 20 x 2,00").Section);
        Assert.Equal(0.020, ((Reacao.Catalogs.Sections.ColdFormedTrapezoidalHatSection)catalog.Find("OA 125 x 75 x 30 x 20 x 2,00").Section).Lip, 9);
    }

    [Fact]
    public void Catalogo_do_usuario_entra_na_biblioteca_pelo_campo_fabricacao()
    {
        const string json = """
        {
          "catalogo": "Meu catálogo", "fabricante": "Sardo", "fonte": "teste", "unidade": "mm",
          "familias": [
            {"familia": "VS", "formato": "I", "fabricacao": "soldado", "cotas": ["d", "bf", "tw", "tf"],
             "perfis": [["VS 400 x 49", 400, 200, 6.3, 9.5]]},
            {"familia": "W", "formato": "I", "cotas": ["d", "bf", "tw", "tf"],
             "perfis": [["W 200 x 15", 200, 100, 4.3, 5.2]]},
            {"familia": "Tubo", "formato": "tubo-retangular", "cotas": ["b", "h", "t", "r"],
             "perfis": [["Tubo 80 x 120 x 4", 80, 120, 4, 8]]}
          ]
        }
        """;
        var library = new ProfileLibrary(new[] { ProfileCatalog.Load(new MemoryStream(Encoding.UTF8.GetBytes(json))) });

        Assert.Equal("VS", library.Series(Fabrication.Welded, ProfileShape.ParallelFlangeI).Single().Family.Name);
        // Sem o campo, vale a fabricação usual do formato: I laminado, tubo formado a frio.
        Assert.Equal("W", library.Series(Fabrication.Rolled, ProfileShape.ParallelFlangeI).Single().Family.Name);
        Assert.Single(library.Series(Fabrication.ColdFormed, ProfileShape.RectangularTube));
        Assert.Equal(3, library.ProfileCount);

        var invalid = json.Replace("\"soldado\"", "\"fundido\"");
        Assert.Throws<InvalidDataException>(() => ProfileCatalog.Load(new MemoryStream(Encoding.UTF8.GetBytes(invalid))));
    }
}
