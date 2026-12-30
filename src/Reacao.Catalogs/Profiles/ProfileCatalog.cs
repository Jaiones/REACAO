using System.Diagnostics.CodeAnalysis;
using System.Globalization;
using System.Reflection;
using System.Text.Json;
using System.Text.RegularExpressions;
using Reacao.Catalogs.Materials;
using Reacao.Catalogs.Sections;

namespace Reacao.Catalogs.Profiles;

/// <summary>
/// Catálogo de perfis de um fabricante. O arquivo de dados traz só o formato e as cotas de cada
/// perfil; o Reação calcula as propriedades. Cadastrar um perfil novo é acrescentar uma linha de cotas.
/// </summary>
public sealed partial class ProfileCatalog
{
    private readonly Dictionary<string, CatalogProfile> _byKey = new();

    private ProfileCatalog(string name, string manufacturer, string origin, string source, IReadOnlyList<ProfileFamily> families)
    {
        Name = name;
        Manufacturer = manufacturer;
        Origin = origin;
        Source = source;
        Families = families;
        Profiles = families.SelectMany(f => f.Profiles).ToList();
        foreach (var p in Profiles)
        {
            if (!_byKey.TryAdd(Key(p.Designation), p))
                throw new InvalidDataException($"Designação repetida no catálogo {name}: {p.Designation}.");
        }
    }

    public string Name { get; }
    public string Manufacturer { get; }

    /// <summary>
    /// Origem das séries: "Brasil" (padrão) ou outra região, como "Europa". No arquivo de dados é o
    /// campo <c>origem</c> do catálogo. Séries de fora do Brasil ficam marcadas na biblioteca.
    /// </summary>
    public string Origin { get; }

    /// <summary>Indica série de norma ou fabricante brasileiro.</summary>
    public bool IsBrazilian => Origin == "Brasil";

    /// <summary>Documento de onde as cotas foram transcritas.</summary>
    public string Source { get; }

    public IReadOnlyList<ProfileFamily> Families { get; }

    /// <summary>Todos os perfis, na ordem do catálogo.</summary>
    public IReadOnlyList<CatalogProfile> Profiles { get; }

    /// <summary>
    /// Procura pela designação, tolerando espaços, maiúsculas, ponto ou vírgula decimal, zeros à
    /// direita, o símbolo Ø e o sufixo "(H)". "W 310 x 38,7" e "w310x38.70" acham o mesmo perfil.
    /// </summary>
    public bool TryFind(string designation, [NotNullWhen(true)] out CatalogProfile? profile) =>
        _byKey.TryGetValue(Key(designation), out profile);

    /// <summary>Como <see cref="TryFind"/>, mas lança <see cref="KeyNotFoundException"/> se não achar.</summary>
    public CatalogProfile Find(string designation) =>
        TryFind(designation, out var p)
            ? p
            : throw new KeyNotFoundException($"Perfil \"{designation}\" não encontrado no catálogo {Name}.");

    /// <summary>Família pelo nome (sem diferenciar maiúsculas).</summary>
    public ProfileFamily Family(string name) =>
        Families.FirstOrDefault(f => string.Equals(f.Name, name.Trim(), StringComparison.OrdinalIgnoreCase))
        ?? throw new KeyNotFoundException($"Família \"{name}\" não encontrada no catálogo {Name}.");

    public override string ToString() => Name;

    /// <summary>
    /// Chave de comparação de designações: maiúsculas, sem espaços, "×" como "X", vírgula como ponto e sem zeros à direita
    /// ("W 310x38,70" e "W310X38.7" dão a mesma chave). Serve para achar o perfil por nomes escritos de outro jeito.
    /// </summary>
    public static string Key(string? designation)
    {
        // Guardada: as verificações procuram o perfil da barra a cada combinação, em todos os catálogos, e refazer a chave
        // chegou a tomar metade do tempo de gerar as ligações do prédio de aço.
        designation ??= "";
        if (Keys.TryGetValue(designation, out var known))
            return known;
        if (Keys.Count > MaxKeys) // nomes sorteados (seção de concreto pelas cotas) não crescem sem fim
            Keys.Clear();
        return Keys[designation] = MakeKey(designation);
    }

    private const int MaxKeys = 20_000;
    private static readonly System.Collections.Concurrent.ConcurrentDictionary<string, string> Keys = new(StringComparer.Ordinal);

    private static string MakeKey(string designation)
    {
        var s = designation.ToUpperInvariant();
        s = s.Replace("(H)", "").Replace("*", "").Replace("Ø", "").Replace("×", "X").Replace("\"", "").Replace("”", "");
        s = NumberPattern().Replace(s, m =>
            double.Parse(m.Value.Replace(',', '.'), CultureInfo.InvariantCulture).ToString("0.####", CultureInfo.InvariantCulture));
        return WhitespacePattern().Replace(s, "");
    }

    [GeneratedRegex(@"\d+(?:[.,]\d+)?")]
    private static partial Regex NumberPattern();

    [GeneratedRegex(@"\s+")]
    private static partial Regex WhitespacePattern();

    /// <summary>Lê um catálogo em JSON (mesmo formato dos arquivos embutidos em Data).</summary>
    public static ProfileCatalog Load(Stream json)
    {
        using var doc = JsonDocument.Parse(json);
        var root = doc.RootElement;
        var unit = root.TryGetProperty("unidade", out var u) ? u.GetString() : "mm";
        if (unit != "mm") throw new InvalidDataException($"Unidade de catálogo não suportada: {unit}. Use mm.");

        var families = new List<ProfileFamily>();
        foreach (var f in root.GetProperty("familias").EnumerateArray())
        {
            var familyName = f.GetProperty("familia").GetString()!;
            var shape = ParseShape(f.GetProperty("formato").GetString()!);
            var names = f.GetProperty("cotas").EnumerateArray().Select(e => e.GetString()!).ToArray();
            var slope = f.TryGetProperty("inclinacao", out var s) ? s.GetDouble() : TaperedISection.StandardSlope;
            var lipAngle = f.TryGetProperty("anguloEnrijecedor", out var la) ? la.GetDouble() : 90;
            var flangeGauge = f.TryGetProperty("tfMedidoEm", out var fg)
                ? fg.GetString() switch
                {
                    "meio-do-balanco" => 0.0,
                    "quarto-da-mesa" => 0.25,
                    "meio-da-mesa" => 0.5,
                    var other => throw new InvalidDataException($"Posição de tf desconhecida: \"{other}\"."),
                }
                : 0.0;
            var fabrication = f.TryGetProperty("fabricacao", out var fab)
                ? ProfileLibrary.ParseFabrication(fab.GetString()!)
                : ProfileLibrary.DefaultFabrication(shape);
            var material = f.TryGetProperty("material", out var mat) ? ParseMaterial(mat.GetString()!) : (ProfileMaterial?)null;
            TimberClass? timberClass = null;
            if (f.TryGetProperty("classe", out var cl))
            {
                if (material != ProfileMaterial.Timber)
                    throw new InvalidDataException($"A família {familyName} tem classe, que só vale com material \"madeira\".");
                timberClass = TimberClasses.Find(cl.GetString()!)
                    ?? throw new InvalidDataException($"Classe de madeira desconhecida: \"{cl.GetString()}\" (use D20 a D60).");
            }

            var profiles = new List<CatalogProfile>();
            foreach (var row in f.GetProperty("perfis").EnumerateArray())
            {
                var n = row.GetArrayLength();
                var designation = row[0].GetString()!;
                if (n < names.Length + 1)
                    throw new InvalidDataException($"Faltam cotas no perfil {designation} da família {familyName}.");
                var dims = new Dictionary<string, double>(names.Length);
                for (var i = 0; i < names.Length; i++) dims[names[i]] = row[i + 1].GetDouble();
                var alias = n > names.Length + 1 ? row[names.Length + 1].GetString() : null;
                profiles.Add(new CatalogProfile(designation, familyName, shape, dims, alias, slope, lipAngle, flangeGauge, fabrication, material, timberClass));
            }

            families.Add(new ProfileFamily(
                familyName,
                f.TryGetProperty("descricao", out var d) ? d.GetString()! : familyName,
                shape,
                fabrication,
                f.TryGetProperty("norma", out var st) ? st.GetString()! : "",
                f.TryGetProperty("observacao", out var o) ? o.GetString() : null,
                names,
                profiles));
        }

        return new ProfileCatalog(
            root.GetProperty("catalogo").GetString()!,
            root.TryGetProperty("fabricante", out var m) ? m.GetString()! : "",
            root.TryGetProperty("origem", out var og) ? og.GetString()! : "Brasil",
            root.TryGetProperty("fonte", out var src) ? src.GetString()! : "",
            families);
    }

    internal static ProfileCatalog LoadEmbedded(string file)
    {
        var resource = $"Reacao.Catalogs.Data.{file}";
        using var stream = Assembly.GetExecutingAssembly().GetManifestResourceStream(resource)
            ?? throw new InvalidOperationException($"Recurso embutido não encontrado: {resource}.");
        return Load(stream);
    }

    private static ProfileMaterial ParseMaterial(string material) => material switch
    {
        "aco" => ProfileMaterial.Steel,
        "aluminio" => ProfileMaterial.Aluminium,
        "madeira" => ProfileMaterial.Timber,
        "concreto" => ProfileMaterial.Concrete,
        _ => throw new InvalidDataException($"Material desconhecido: \"{material}\" (use aco, aluminio, madeira ou concreto)."),
    };

    private static ProfileShape ParseShape(string formato) => formato switch
    {
        "I" => ProfileShape.ParallelFlangeI,
        "I-monossimetrico" => ProfileShape.MonosymmetricI,
        "I-inclinado" => ProfileShape.TaperedFlangeI,
        "U-inclinado" => ProfileShape.TaperedFlangeChannel,
        "T" => ProfileShape.Tee,
        "trilho" => ProfileShape.Rail,
        "L" => ProfileShape.Angle,
        "redondo" => ProfileShape.RoundBar,
        "chata" => ProfileShape.FlatBar,
        "tubo-circular" => ProfileShape.CircularTube,
        "tubo-retangular" => ProfileShape.RectangularTube,
        "U-dobrado" => ProfileShape.ColdFormedChannel,
        "UE-dobrado" => ProfileShape.ColdFormedLippedChannel,
        "L-dobrado" => ProfileShape.ColdFormedAngle,
        "ZE-dobrado" => ProfileShape.ColdFormedLippedZ,
        "cartola" => ProfileShape.ColdFormedHat,
        "Z-dobrado" => ProfileShape.ColdFormedZ,
        "LE-dobrado" => ProfileShape.ColdFormedLippedAngle,
        "cartola-inclinada" => ProfileShape.ColdFormedTrapezoidalHat,
        "concreto-retangular" => ProfileShape.ConcreteRectangle,
        "concreto-circular" => ProfileShape.ConcreteCircle,
        "concreto-T" => ProfileShape.ConcreteTee,
        "concreto-L" => ProfileShape.ConcreteL,
        "concreto-U" => ProfileShape.ConcreteU,
        "concreto-I" => ProfileShape.ConcreteI,
        "concreto-retangular-vazada" => ProfileShape.ConcreteHollowRectangle,
        "concreto-circular-vazada" => ProfileShape.ConcreteHollowCircle,
        "concreto-caixao" => ProfileShape.ConcreteCellularBox,
        "madeira-retangular" => ProfileShape.TimberRectangle,
        "madeira-circular" => ProfileShape.TimberCircle,
        _ => throw new InvalidDataException($"Formato de perfil desconhecido: \"{formato}\"."),
    };
}

/// <summary>Catálogos de perfis que acompanham o Reação.</summary>
public static class ProfileCatalogs
{
    private static readonly Lazy<ProfileCatalog> GerdauLazy = new(() => ProfileCatalog.LoadEmbedded("gerdau-w-hp.json"));
    private static readonly Lazy<ProfileCatalog> RolledLazy = new(() => ProfileCatalog.LoadEmbedded("arcelormittal-perfis.json"));
    private static readonly Lazy<ProfileCatalog> BarsLazy = new(() => ProfileCatalog.LoadEmbedded("arcelormittal-barras.json"));
    private static readonly Lazy<ProfileCatalog> TubesLazy = new(() => ProfileCatalog.LoadEmbedded("arcelormittal-tubos-dobrados.json"));
    private static readonly Lazy<ProfileCatalog> SpiralLazy = new(() => ProfileCatalog.LoadEmbedded("arcelormittal-tubos-helicoidais.json"));
    private static readonly Lazy<ProfileCatalog> IsoesteLazy = new(() => ProfileCatalog.LoadEmbedded("isoeste.json"));
    private static readonly Lazy<ProfileCatalog> MeincolLazy = new(() => ProfileCatalog.LoadEmbedded("meincol.json"));
    private static readonly Lazy<ProfileCatalog> ComiacoLazy = new(() => ProfileCatalog.LoadEmbedded("comiaco.json"));
    private static readonly Lazy<ProfileCatalog> AcoCearenseLazy = new(() => ProfileCatalog.LoadEmbedded("aco-cearense.json"));
    private static readonly Lazy<ProfileCatalog> CypeComplementLazy = new(() => ProfileCatalog.LoadEmbedded("cype-complemento.json"));
    private static readonly Lazy<ProfileCatalog> EuropeanLazy = new(() => ProfileCatalog.LoadEmbedded("europa-en.json"));
    private static readonly Lazy<ProfileCatalog> AluminumLazy = new(() => ProfileCatalog.LoadEmbedded("aluminio-aa.json"));
    private static readonly Lazy<ProfileCatalog> AiscAnglesLazy = new(() => ProfileCatalog.LoadEmbedded("aisc-cantoneiras.json"));
    private static readonly Lazy<ProfileCatalog> GerdauBarsLazy = new(() => ProfileCatalog.LoadEmbedded("gerdau-barras-perfis.json"));
    private static readonly Lazy<ProfileCatalog> Nbr7590Lazy = new(() => ProfileCatalog.LoadEmbedded("abnt-nbr-7590.json"));
    private static readonly Lazy<ProfileCatalog> Nbr6355Lazy = new(() => ProfileCatalog.LoadEmbedded("abnt-nbr-6355.json"));
    private static readonly Lazy<ProfileCatalog> Nbr15980Lazy = new(() => ProfileCatalog.LoadEmbedded("abnt-nbr-15980.json"));
    private static readonly Lazy<ProfileCatalog> Nbr5884Lazy = new(() => ProfileCatalog.LoadEmbedded("abnt-nbr-5884.json"));
    private static readonly Lazy<ProfileCatalog> Nbr15279Lazy = new(() => ProfileCatalog.LoadEmbedded("abnt-nbr-15279.json"));

    /// <summary>Gerdau: perfis laminados W e HP (tabela de bitolas, revisão 11/2018).</summary>
    public static ProfileCatalog Gerdau => GerdauLazy.Value;

    /// <summary>ArcelorMittal: cantoneiras de abas iguais e perfis U e I padrão americano.</summary>
    public static ProfileCatalog ArcelorMittalRolled => RolledLazy.Value;

    /// <summary>ArcelorMittal: barras laminadas redondas e chatas.</summary>
    public static ProfileCatalog ArcelorMittalBars => BarsLazy.Value;

    /// <summary>ArcelorMittal Contagem: tubos redondos, quadrados e retangulares, U e U enrijecido formados a frio.</summary>
    public static ProfileCatalog ArcelorMittalTubesAndColdFormed => TubesLazy.Value;

    /// <summary>ArcelorMittal Projects: tubos de grande diâmetro com solda helicoidal.</summary>
    public static ProfileCatalog ArcelorMittalSpiralTubes => SpiralLazy.Value;

    /// <summary>Isoeste Metálica: U, U enrijecido e cantoneiras formados a frio.</summary>
    public static ProfileCatalog Isoeste => IsoesteLazy.Value;

    /// <summary>voestalpine Meincol (Metsec): terças Z e C enrijecidas formadas a frio.</summary>
    public static ProfileCatalog Meincol => MeincolLazy.Value;

    /// <summary>Comiaço: Z simples formado a frio (cotas h e b da tabela do fabricante).</summary>
    public static ProfileCatalog Comiaco => ComiacoLazy.Value;

    /// <summary>Grupo Aço Cearense (Sinobras): U e U enrijecido formados a frio, cantoneiras, barras, tubos e metalons.</summary>
    public static ProfileCatalog AcoCearense => AcoCearenseLazy.Value;

    /// <summary>Gerdau, Barras e Perfis: perfil T laminado.</summary>
    public static ProfileCatalog GerdauBarsAndShapes => GerdauBarsLazy.Value;

    /// <summary>ABNT NBR 7590:2012: trilhos Vignole TR37, TR45, TR50, TR57 e TR68.</summary>
    public static ProfileCatalog Nbr7590 => Nbr7590Lazy.Value;

    /// <summary>ABNT NBR 6355:2012: séries comerciais de perfis formados a frio (L, U, Ue, Z90, Z45 e cartola).</summary>
    public static ProfileCatalog Nbr6355 => Nbr6355Lazy.Value;

    /// <summary>ABNT NBR 15980:2011: perfis laminados U e I de mesas inclinadas (Tabelas A.2 e A.3).</summary>
    public static ProfileCatalog Nbr15980 => Nbr15980Lazy.Value;

    /// <summary>ABNT NBR 5884:2013: perfis I soldados das séries CS, CVS, VS e VSM (Anexo B).</summary>
    public static ProfileCatalog Nbr5884 => Nbr5884Lazy.Value;

    /// <summary>ABNT NBR 15279 (cancelada): perfis eletrossoldados das séries CE, CVE e VE.</summary>
    public static ProfileCatalog Nbr15279 => Nbr15279Lazy.Value;

    /// <summary>
    /// Perfis de séries brasileiras da biblioteca do CYPE 3D que não constam dos outros catálogos:
    /// U, U enrijecido, Z, tubos, uma cantoneira e barras redondas.
    /// </summary>
    public static ProfileCatalog CypeComplement => CypeComplementLazy.Value;

    /// <summary>
    /// Perfis laminados europeus e britânicos (EN 10365, EN 10056-1, EN 10058 e EN 10059): IPE, HE, HD, HL,
    /// HP, UB, UC, IPN, UPN, UPE, PFC, cantoneiras de abas desiguais e barras. Origem "Europa".
    /// </summary>
    public static ProfileCatalog European => EuropeanLazy.Value;

    /// <summary>Cantoneiras laminadas de abas desiguais da série americana (AISC, ASTM A6/A6M). Origem "EUA".</summary>
    public static ProfileCatalog AiscAngles => AiscAnglesLazy.Value;

    /// <summary>Perfis de alumínio da Aluminum Association: cantoneiras, I, U e tubos. Origem "EUA"; designações com "Al".</summary>
    public static ProfileCatalog Aluminum => AluminumLazy.Value;

    /// <summary>Todos os catálogos embutidos.</summary>
    /// <summary>
    /// Catálogo dos perfis que o usuário cadastrou (o Editor o põe aqui ao carregar o cadastro); nulo sem perfis. Fica
    /// fora de <see cref="All"/>, que são só os catálogos embutidos.
    /// </summary>
    public static ProfileCatalog? User
    {
        get => Scoped.Value is { } scope ? scope.Catalog : _user;
        set => _user = value;
    }

    private static ProfileCatalog? _user;
    private static readonly AsyncLocal<UserScope?> Scoped = new();

    private sealed record UserScope(ProfileCatalog? Catalog);

    /// <summary>
    /// Troca o catálogo do usuário só para o fluxo atual (a thread e as tarefas que ela cria) até o descarte: a
    /// verificação de um documento acha os perfis dele, e não os de outro documento aberto ao mesmo tempo.
    /// </summary>
    public static IDisposable UseUser(ProfileCatalog? catalog)
    {
        var old = Scoped.Value;
        Scoped.Value = new UserScope(catalog);
        return new Restore(old);
    }

    /// <summary>Como <see cref="UseUser"/>, sem devolver: vale até o fim do fluxo assíncrono atual (um pedido do servidor MCP).</summary>
    public static void EnterUser(ProfileCatalog? catalog) => Scoped.Value = new UserScope(catalog);

    private sealed class Restore(UserScope? old) : IDisposable
    {
        public void Dispose() => Scoped.Value = old;
    }

    /// <summary>
    /// Os catálogos embutidos e o do usuário: para achar o perfil de uma referência gravada na seção (verificação, troca
    /// de perfil, ligações), que pode ser de um perfil cadastrado pelo usuário.
    /// </summary>
    public static IEnumerable<ProfileCatalog> WithUser => User is { } u ? All.Append(u) : All;

    public static IReadOnlyList<ProfileCatalog> All => new[]
    {
        Gerdau, ArcelorMittalRolled, ArcelorMittalBars, ArcelorMittalTubesAndColdFormed, ArcelorMittalSpiralTubes, Isoeste, Meincol, AcoCearense, GerdauBarsAndShapes, Nbr6355, Nbr15980, Nbr5884, Nbr15279, Nbr7590, CypeComplement, European, AiscAngles, Aluminum, Comiaco,
    };

    /// <summary>Procura a designação em todos os catálogos e devolve todos os perfis que casam.</summary>
    public static IReadOnlyList<CatalogProfile> FindAll(string designation)
    {
        var found = new List<CatalogProfile>();
        foreach (var catalog in All)
        {
            if (catalog.TryFind(designation, out var p)) found.Add(p);
        }

        // Seção de concreto paramétrica: não está em catálogo, a designação traz as cotas (ADR 0240).
        if (found.Count == 0 && ConcreteSections.TryParse(designation, out var concrete))
            found.Add(concrete!);
        return found;
    }
}
