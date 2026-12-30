namespace Reacao.Catalogs.Profiles;

/// <summary>
/// Processo de fabricação (ou material) do perfil: é o primeiro nível da biblioteca, antes do
/// formato e da série. No arquivo de dados é o campo <c>fabricacao</c> da família.
/// </summary>
public enum Fabrication
{
    /// <summary>Aço laminado a quente: perfis I, H, U, cantoneiras e barras. Arquivo: "laminado".</summary>
    Rolled,

    /// <summary>Aço soldado: perfis compostos de chapas e tubos de solda helicoidal. Arquivo: "soldado".</summary>
    Welded,

    /// <summary>Aço formado a frio: perfis dobrados ou perfilados e tubos com costura. Arquivo: "formado-a-frio".</summary>
    ColdFormed,

    /// <summary>Madeira. Arquivo: "madeira".</summary>
    Timber,

    /// <summary>Alumínio. Arquivo: "aluminio".</summary>
    Aluminium,

    /// <summary>Concreto. Arquivo: "concreto".</summary>
    Concrete,

    /// <summary>Seção genérica, de qualquer material. Arquivo: "generico".</summary>
    Generic,
}

/// <summary>Série de perfis dentro da biblioteca: uma família de um catálogo (fabricante ou norma).</summary>
/// <param name="Catalog">Catálogo de origem.</param>
/// <param name="Family">Família do catálogo, com os perfis.</param>
public sealed record LibrarySeries(ProfileCatalog Catalog, ProfileFamily Family)
{
    /// <summary>Nome para listas: fabricante ou norma e o nome da família. Ex.: "Gerdau — W".</summary>
    public string Label => Catalog.IsBrazilian
        ? $"{Catalog.Manufacturer} — {Family.Name}"
        : $"{Catalog.Manufacturer} — {Family.Name} ({Catalog.Origin})";

    /// <summary>Origem da série ("Brasil", "Europa"...), para a interface separar ou filtrar.</summary>
    public string Origin => Catalog.Origin;

    public override string ToString() => Label;
}

/// <summary>Um formato de perfil dentro de um processo de fabricação, com as séries que o trazem.</summary>
/// <param name="Parametric">
/// Formato montado pelas cotas (seções de concreto, ADR 0240): presente mesmo sem série, com a lista de cotas para a
/// tela pedir. Nulo nos formatos que só existem em séries de catálogo.
/// </param>
public sealed record LibraryShape(ProfileShape Shape, string Label, IReadOnlyList<LibrarySeries> Series, ParametricShape? Parametric = null)
{
    /// <summary>Total de perfis desse formato.</summary>
    public int ProfileCount => Series.Sum(s => s.Family.Profiles.Count);
}

/// <summary>Um processo de fabricação da biblioteca, com os formatos que têm perfis cadastrados.</summary>
public sealed record LibraryGroup(Fabrication Fabrication, string Label, IReadOnlyList<LibraryShape> Shapes)
{
    /// <summary>Total de perfis do grupo.</summary>
    public int ProfileCount => Shapes.Sum(s => s.ProfileCount);
}

/// <summary>
/// Biblioteca de perfis organizada em três níveis: fabricação (laminado, soldado, formado a frio...),
/// formato do perfil e série (fabricante ou norma). Os arquivos de dados continuam um por fonte;
/// a biblioteca é a vista que junta todos (ADR 0014).
/// </summary>
public sealed class ProfileLibrary
{
    private static readonly Lazy<ProfileLibrary> EmbeddedLazy = new(() => new ProfileLibrary(ProfileCatalogs.All));

    /// <summary>Monta a biblioteca com os catálogos dados (embutidos, do usuário ou ambos).</summary>
    public ProfileLibrary(IEnumerable<ProfileCatalog> catalogs)
    {
        var series = catalogs.SelectMany(c => c.Families.Select(f => new LibrarySeries(c, f))).ToList();
        Groups = Enum.GetValues<Fabrication>()
            .Select(fab => new LibraryGroup(fab, Label(fab), Enum.GetValues<ProfileShape>()
                .Select(shape => new LibraryShape(shape, Label(shape),
                    series.Where(s => s.Family.Fabrication == fab && s.Family.Shape == shape).ToList(),
                    ConcreteSections.Find(shape) is { } p && p.Fabrication == fab ? p : null))
                .Where(s => s.Series.Count > 0 || s.Parametric is not null)
                .ToList()))
            .ToList();
    }

    /// <summary>Biblioteca com todos os catálogos embutidos.</summary>
    public static ProfileLibrary Embedded => EmbeddedLazy.Value;

    /// <summary>Todos os processos de fabricação, na ordem da biblioteca; os sem perfis vêm com a lista de formatos vazia.</summary>
    public IReadOnlyList<LibraryGroup> Groups { get; }

    /// <summary>Total de perfis da biblioteca.</summary>
    public int ProfileCount => Groups.Sum(g => g.ProfileCount);

    public LibraryGroup Group(Fabrication fabrication) => Groups.Single(g => g.Fabrication == fabrication);

    /// <summary>Séries de um formato num processo de fabricação (lista vazia se não houver).</summary>
    public IReadOnlyList<LibrarySeries> Series(Fabrication fabrication, ProfileShape shape) =>
        Group(fabrication).Shapes.FirstOrDefault(s => s.Shape == shape)?.Series ?? Array.Empty<LibrarySeries>();

    /// <summary>
    /// Formatos que ainda não têm nenhuma série num processo de fabricação. Os paramétricos (concreto) nunca faltam:
    /// são montados pelas cotas.
    /// </summary>
    public IReadOnlyList<ProfileShape> MissingShapes(Fabrication fabrication)
    {
        var present = Group(fabrication).Shapes.Select(s => s.Shape).ToHashSet();
        return Enum.GetValues<ProfileShape>().Where(s => DefaultFabrication(s) == fabrication && !present.Contains(s)).ToList();
    }

    /// <summary>Nome do processo de fabricação para a interface.</summary>
    public static string Label(Fabrication fabrication) => fabrication switch
    {
        Fabrication.Rolled => "Aço laminado",
        Fabrication.Welded => "Aço soldado",
        Fabrication.ColdFormed => "Aço formado a frio",
        Fabrication.Timber => "Madeira",
        Fabrication.Aluminium => "Alumínio",
        Fabrication.Concrete => "Concreto",
        _ => "Genérico",
    };

    /// <summary>Nome do formato para a interface.</summary>
    public static string Label(ProfileShape shape) => shape switch
    {
        ProfileShape.ParallelFlangeI => "I ou H de mesas paralelas",
        ProfileShape.MonosymmetricI => "I monossimétrico",
        ProfileShape.TaperedFlangeI => "I de mesas inclinadas",
        ProfileShape.TaperedFlangeChannel => "U de mesas inclinadas",
        ProfileShape.Tee => "T",
        ProfileShape.Rail => "Trilho",
        ProfileShape.Angle => "Cantoneira",
        ProfileShape.RoundBar => "Barra redonda",
        ProfileShape.FlatBar => "Barra chata ou quadrada",
        ProfileShape.CircularTube => "Tubo circular",
        ProfileShape.RectangularTube => "Tubo quadrado ou retangular",
        ProfileShape.ColdFormedChannel => "U simples",
        ProfileShape.ColdFormedLippedChannel => "U enrijecido",
        ProfileShape.ColdFormedAngle => "Cantoneira dobrada",
        ProfileShape.ColdFormedLippedZ => "Z enrijecido",
        ProfileShape.ColdFormedHat => "Cartola",
        ProfileShape.ColdFormedZ => "Z simples",
        ProfileShape.ColdFormedLippedAngle => "Cantoneira enrijecida",
        ProfileShape.ColdFormedTrapezoidalHat => "Cartola de almas inclinadas",
        ProfileShape.ConcreteRectangle => "Retangular",
        ProfileShape.ConcreteCircle => "Circular",
        ProfileShape.ConcreteTee => "T",
        ProfileShape.ConcreteL => "L",
        ProfileShape.ConcreteU => "U",
        ProfileShape.ConcreteI => "I",
        ProfileShape.ConcreteHollowRectangle => "Retangular vazada",
        ProfileShape.ConcreteHollowCircle => "Circular vazada",
        ProfileShape.ConcreteCellularBox => "Caixão celular",
        ProfileShape.TimberRectangle => "Retangular",
        ProfileShape.TimberCircle => "Roliça",
        _ => shape.ToString(),
    };

    /// <summary>Processo de fabricação presumido quando o arquivo de dados não traz o campo <c>fabricacao</c>.</summary>
    public static Fabrication DefaultFabrication(ProfileShape shape) => shape switch
    {
        ProfileShape.ParallelFlangeI or ProfileShape.TaperedFlangeI or ProfileShape.TaperedFlangeChannel
            or ProfileShape.Angle or ProfileShape.RoundBar or ProfileShape.FlatBar or ProfileShape.Tee or ProfileShape.Rail => Fabrication.Rolled,
        ProfileShape.MonosymmetricI => Fabrication.Welded,
        ProfileShape.ConcreteRectangle or ProfileShape.ConcreteCircle or ProfileShape.ConcreteTee
            or ProfileShape.ConcreteL or ProfileShape.ConcreteU or ProfileShape.ConcreteI or ProfileShape.ConcreteHollowRectangle
            or ProfileShape.ConcreteHollowCircle or ProfileShape.ConcreteCellularBox => Fabrication.Concrete,
        ProfileShape.TimberRectangle or ProfileShape.TimberCircle => Fabrication.Timber,
        _ => Fabrication.ColdFormed,
    };

    internal static Fabrication ParseFabrication(string value) => value switch
    {
        "laminado" => Fabrication.Rolled,
        "soldado" => Fabrication.Welded,
        "formado-a-frio" => Fabrication.ColdFormed,
        "madeira" => Fabrication.Timber,
        "aluminio" => Fabrication.Aluminium,
        "concreto" => Fabrication.Concrete,
        "generico" => Fabrication.Generic,
        _ => throw new InvalidDataException($"Fabricação desconhecida: \"{value}\"."),
    };
}
