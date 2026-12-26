using System.Globalization;
using System.Text;
using System.Text.Json;
using System.Text.Json.Nodes;
using System.Collections.Immutable;
using Reacao.Catalogs.Profiles;
using Reacao.Core.Model;
using Reacao.Editor.Document;

namespace Reacao.Editor.Catalog;

/// <summary>
/// Cota de um formato: nome no catálogo (o mesmo de <c>docs/catalogos.md</c>), se pode ficar em branco e se é uma
/// inclinação (tangente, sem unidade) em vez de um comprimento em milímetros.
/// </summary>
public sealed record ShapeDimension(string Name, bool Optional = false, bool Slope = false);

/// <summary>
/// Formato que o usuário pode cadastrar: chave na lista (a mesma do campo <c>formato</c> do catálogo JSON, salvo nas
/// variantes), o formato do Reação e as cotas na ordem do catálogo. As variantes (Z de abas desiguais, Z45) usam o mesmo
/// <see cref="Format"/> com outras cotas ou outro ângulo do enrijecedor. <see cref="Defaults"/> preenche as cotas que
/// os catálogos costumam omitir.
/// </summary>
public sealed record UserShape(string Key, ProfileShape Shape, IReadOnlyList<ShapeDimension> Dimensions, string? CatalogFormat = null,
    double LipAngle = 90)
{
    /// <summary>Valor do campo <c>formato</c> do catálogo.</summary>
    public string Format => CatalogFormat ?? Key;

    /// <summary>Variante de um formato da lista (mesmo campo <c>formato</c>, outras cotas ou outro ângulo).</summary>
    public bool IsVariant => CatalogFormat is not null;

    /// <summary>
    /// Valores sugeridos a partir da espessura: raio interno de dobra igual à espessura nos formados a frio (ABNT NBR
    /// 6355:2012, Anexo A, até 6,3 mm; 1,5t acima) e raio externo dos cantos dos tubos retangulares igual a 2t (adotado,
    /// como nos catálogos embutidos; ver <c>docs/catalogos.md</c>).
    /// </summary>
    public IReadOnlyDictionary<string, double> Defaults(IReadOnlyDictionary<string, double> values)
    {
        var d = new Dictionary<string, double>();
        if (!values.TryGetValue("t", out var t) || t <= 0)
            return d;
        if (Dimensions.Any(x => x.Name == "ri"))
            d["ri"] = t > 6.3 ? 1.5 * t : t;
        if (Shape == ProfileShape.RectangularTube)
            d["r"] = 2 * t;
        return d;
    }
}

/// <summary>
/// Perfil cadastrado pelo usuário: designação, formato (chave do catálogo), cotas em milímetros, material (dá a massa
/// linear) e, na madeira, a classe (D20 a D60; nula usa 600 kg/m³).
/// </summary>
public sealed record UserProfile(string Designation, string ShapeKey, IReadOnlyDictionary<string, double> Dimensions,
    ProfileMaterial Material = ProfileMaterial.Steel, string? TimberClass = null);

/// <summary>
/// Perfis do usuário, guardados num catálogo JSON no mesmo formato dos embutidos (<c>docs/catalogos.md</c>): uma família
/// por formato. O Reação calcula as propriedades pelas cotas, como faz com os catálogos dos fabricantes; o catálogo é
/// lido por <see cref="ProfileCatalog.Load"/>, sem nada novo em <c>Reacao.Catalogs</c>.
/// </summary>
public static class UserProfiles
{
    /// <summary>Nome do catálogo do usuário (aparece na lista de séries como "Usuário — ...").</summary>
    public const string CatalogName = "Perfis do usuário";

    /// <summary>Fabricante do catálogo do usuário.</summary>
    public const string Manufacturer = "Usuário";

    /// <summary>Formatos que a tela oferece, na ordem da lista.</summary>
    public static IReadOnlyList<UserShape> Shapes { get; } =
    [
        new("I", ProfileShape.ParallelFlangeI, [new("d"), new("bf"), new("tw"), new("tf"), new("r", true)]),
        new("I-monossimetrico", ProfileShape.MonosymmetricI, [new("d"), new("bfs"), new("bfi"), new("tw"), new("tfs"), new("tfi")]),
        new("I-inclinado", ProfileShape.TaperedFlangeI, [new("d"), new("bf"), new("tw"), new("tf"), new("r1", true), new("r2", true)]),
        new("U-inclinado", ProfileShape.TaperedFlangeChannel, [new("d"), new("bf"), new("tw"), new("tf"), new("r1", true), new("r2", true)]),
        new("T", ProfileShape.Tee, [new("d"), new("bf"), new("tw"), new("tf")]),
        // Trilho Vignole com a geometria da NBR 7590 (docs/catalogos.md); i e ib são inclinações (tangente).
        new("trilho", ProfileShape.Rail, [new("h"), new("b"), new("c"), new("tw"), new("hc"), new("hp"), new("i", Slope: true),
            new("rc", true), new("rp", true), new("rb", true), new("ra", true), new("ya", true), new("rt", true),
            new("ib", true, true), new("rt2", true), new("bt", true)]),
        new("L", ProfileShape.Angle, [new("a"), new("b"), new("t"), new("r1", true), new("r2", true)]),
        new("redondo", ProfileShape.RoundBar, [new("d")]),
        new("chata", ProfileShape.FlatBar, [new("b"), new("t")]),
        new("tubo-circular", ProfileShape.CircularTube, [new("d"), new("t")]),
        new("tubo-retangular", ProfileShape.RectangularTube, [new("b"), new("h"), new("t"), new("r", true)]),
        new("U-dobrado", ProfileShape.ColdFormedChannel, [new("bw"), new("bf"), new("t"), new("ri")]),
        new("UE-dobrado", ProfileShape.ColdFormedLippedChannel, [new("bw"), new("bf"), new("D"), new("t"), new("ri")]),
        new("L-dobrado", ProfileShape.ColdFormedAngle, [new("a"), new("b"), new("t"), new("ri")]),
        new("LE-dobrado", ProfileShape.ColdFormedLippedAngle, [new("a"), new("b"), new("D"), new("t"), new("ri")]),
        new("Z-dobrado", ProfileShape.ColdFormedZ, [new("bw"), new("bf"), new("t"), new("ri")]),
        new("Z-dobrado-desigual", ProfileShape.ColdFormedZ, [new("bw"), new("bfs"), new("bfi"), new("t"), new("ri")], "Z-dobrado"),
        new("ZE-dobrado", ProfileShape.ColdFormedLippedZ, [new("bw"), new("bf"), new("D"), new("t"), new("ri")]),
        new("ZE-dobrado-desigual", ProfileShape.ColdFormedLippedZ,
            [new("bw"), new("bfs"), new("bfi"), new("Ds"), new("Di"), new("t"), new("ri")], "ZE-dobrado"),
        new("ZE45-dobrado", ProfileShape.ColdFormedLippedZ, [new("bw"), new("bf"), new("D"), new("t"), new("ri")], "ZE-dobrado", 45),
        new("cartola", ProfileShape.ColdFormedHat, [new("bw"), new("bf"), new("D"), new("t"), new("ri")]),
        new("cartola-inclinada", ProfileShape.ColdFormedTrapezoidalHat, [new("h"), new("bt"), new("bb"), new("bf"), new("t"), new("ri"), new("D", true)]),
    ];

    public static UserShape Shape(string key) =>
        Shapes.FirstOrDefault(s => s.Key == key) ?? throw new ArgumentException($"Formato não disponível no cadastro: \"{key}\".", nameof(key));

    /// <summary>
    /// Monta o perfil como o catálogo o leria e calcula a seção. Devolve o perfil ou a mensagem do problema (cota que
    /// falta, valor não positivo, designação em uso, geometria impossível).
    /// </summary>
    /// <param name="others">Designações já cadastradas pelo usuário (a do próprio perfil, ao editar, fica de fora).</param>
    /// <param name="embedded">Procura nos catálogos embutidos; padrão <see cref="ProfileCatalogs.FindAll"/>.</param>
    public static (CatalogProfile? Profile, string? Error) Build(UserProfile p, IEnumerable<string> others,
        Func<string, IReadOnlyList<CatalogProfile>>? embedded = null)
    {
        var designation = p.Designation.Trim();
        if (designation.Length == 0)
            return (null, "Informe a designação do perfil.");
        if (others.Any(o => string.Equals(o.Trim(), designation, StringComparison.OrdinalIgnoreCase)))
            return (null, $"Já existe um perfil do usuário com a designação \"{designation}\".");
        if ((embedded ?? ProfileCatalogs.FindAll)(designation).FirstOrDefault() is { } clash)
            return (null, $"A designação \"{designation}\" já existe no catálogo ({clash.Family}). Use outro nome.");

        var shape = Shapes.FirstOrDefault(s => s.Key == p.ShapeKey);
        if (shape is null)
            return (null, $"Formato não disponível no cadastro: \"{p.ShapeKey}\".");
        foreach (var d in shape.Dimensions)
        {
            if (!p.Dimensions.TryGetValue(d.Name, out var v))
            {
                if (d.Optional)
                    continue;
                return (null, $"Falta a cota {d.Name}.");
            }

            if (!double.IsFinite(v) || v < 0 || (v == 0 && !d.Optional && d.Name is not "ri" && !d.Slope))
                return (null, $"A cota {d.Name} precisa ser positiva.");
        }

        try
        {
            var catalog = ToCatalog([p with { Designation = designation }]);
            var profile = catalog.Profiles[0];
            var props = profile.Properties;
            if (!(props.Area > 0) || !(props.Ix > 0) || !(props.Iy > 0) || !double.IsFinite(props.J))
                return (null, "As cotas não formam uma seção válida (área ou inércia nula).");
            return (profile, null);
        }
        catch (Exception e) when (e is ArgumentException or InvalidOperationException or InvalidDataException or KeyNotFoundException)
        {
            return (null, "As cotas não formam uma seção válida: " + e.Message);
        }
    }

    /// <summary>Catálogo JSON (formato de <c>docs/catalogos.md</c>), uma família por formato, na ordem de <see cref="Shapes"/>.</summary>
    public static string ToJson(IEnumerable<UserProfile> profiles)
    {
        var list = profiles.ToList();
        var families = new JsonArray();
        // Uma família por formato e material (o catálogo guarda material e classe na família).
        foreach (var shape in Shapes)
        foreach (var group in list.Where(p => p.ShapeKey == shape.Key).GroupBy(p => (p.Material, Class: ClassOf(p))))
        {
            var rows = group.ToList();
            // Cotas opcionais entram na família só se algum perfil as usa; quem não usa grava 0 (o mesmo que omitir).
            var names = shape.Dimensions.Where(d => !d.Optional || rows.Any(r => r.Dimensions.ContainsKey(d.Name))).Select(d => d.Name).ToList();
            var perfis = new JsonArray();
            foreach (var r in rows)
            {
                var row = new JsonArray { r.Designation.Trim() };
                foreach (var n in names)
                    row.Add(r.Dimensions.TryGetValue(n, out var v) ? v : 0.0);
                perfis.Add(row);
            }

            var family = new JsonObject
            {
                ["familia"] = FamilyName(shape, group.Key.Material, group.Key.Class),
                ["descricao"] = "Perfis cadastrados pelo usuário",
                ["formato"] = shape.Format,
            };
            if (shape.LipAngle != 90)
                family["anguloEnrijecedor"] = shape.LipAngle;
            if (group.Key.Material != ProfileMaterial.Steel)
                family["material"] = MaterialKey(group.Key.Material);
            if (group.Key.Class is { } cl)
                family["classe"] = cl;
            family["cotas"] = new JsonArray(names.Select(n => (JsonNode)n).ToArray());
            family["perfis"] = perfis;
            families.Add(family);
        }

        var root = new JsonObject
        {
            ["catalogo"] = CatalogName,
            ["fabricante"] = Manufacturer,
            ["fonte"] = "Cadastrado no Reação pelo usuário",
            ["unidade"] = "mm",
            ["familias"] = families,
        };
        return root.ToJsonString(new JsonSerializerOptions { WriteIndented = true, Encoder = System.Text.Encodings.Web.JavaScriptEncoder.UnsafeRelaxedJsonEscaping });
    }

    /// <summary>Lê o catálogo do usuário. Aceita também um catálogo escrito à mão no mesmo formato.</summary>
    public static IReadOnlyList<UserProfile> FromJson(string json)
    {
        var catalog = Load(json);
        var result = new List<UserProfile>();
        foreach (var f in catalog.Families)
        {
            // A família gravada pelo Reação começa pela chave do formato; à mão, vale o formato que tem as mesmas cotas.
            var named = Shapes.FirstOrDefault(s => s.Shape == f.Shape && s.Key == f.Name.Split(' ')[0]);
            foreach (var p in f.Profiles)
            {
                var key = (named ?? Shapes.FirstOrDefault(s => s.Shape == f.Shape && !s.IsVariant && p.Dimensions.Keys.All(k => s.Dimensions.Any(d => d.Name == k)))
                           ?? Shapes.FirstOrDefault(s => s.Shape == f.Shape && p.Dimensions.Keys.All(k => s.Dimensions.Any(d => d.Name == k))))?.Key
                          ?? throw new InvalidDataException($"O cadastro do usuário não aceita o formato da família {f.Name}.");
                var dims = p.Dimensions.Where(kv => !(kv.Value == 0 && IsOptional(key, kv.Key)))
                    .ToDictionary(kv => kv.Key, kv => kv.Value);
                result.Add(new UserProfile(p.Designation, key, dims, p.Material, p.TimberClass?.Name));
            }
        }

        return result;
    }

    /// <summary>Catálogo do Reação com os perfis do usuário (para a biblioteca e o desenho em perfil real).</summary>
    public static ProfileCatalog ToCatalog(IEnumerable<UserProfile> profiles) => Load(ToJson(profiles));

    /// <summary>Texto do perfil para a tela: as cotas na ordem do catálogo ("d = 200 · bf = 100 · ...").</summary>
    public static string Describe(UserProfile p, CultureInfo culture)
    {
        var shape = Shapes.FirstOrDefault(s => s.Key == p.ShapeKey);
        var names = shape?.Dimensions.Select(d => d.Name) ?? p.Dimensions.Keys;
        var sb = new StringBuilder();
        foreach (var n in names)
        {
            if (!p.Dimensions.TryGetValue(n, out var v))
                continue;
            if (sb.Length > 0)
                sb.Append(" · ");
            sb.Append(n).Append(" = ").Append(v.ToString("0.##", culture));
        }

        return sb.ToString();
    }

    private static bool IsOptional(string key, string name) =>
        Shapes.First(s => s.Key == key).Dimensions.Any(d => d.Name == name && d.Optional);

    /// <summary>Registro do arquivo (formato 37): mesma chave de formato, cotas em mm e material pela chave do catálogo.</summary>
    public static ProfileDefinition ToDefinition(UserProfile p) =>
        new(p.Designation, p.ShapeKey, new Dictionary<string, double>(p.Dimensions), MaterialKey(p.Material), ClassOf(p));

    /// <summary>Perfil do usuário a partir do registro do arquivo.</summary>
    public static UserProfile FromDefinition(ProfileDefinition d) =>
        new(d.Designation, d.Shape, new Dictionary<string, double>(d.Dimensions), d.Material switch
        {
            "aluminio" => ProfileMaterial.Aluminium,
            "madeira" => ProfileMaterial.Timber,
            "concreto" => ProfileMaterial.Concrete,
            _ => ProfileMaterial.Steel,
        }, d.TimberClass);

    /// <summary>
    /// Documento com a lista de perfis do usuário que alguma seção usa (perfil simples ou base de composta), para ir no
    /// arquivo e abrir em outro computador. A lista anterior do documento é trocada.
    /// </summary>
    public static ModelDocument WithDefinitions(ModelDocument document, UserProfileRegistry registry)
    {
        var used = document.Members.Values.Select(m => m.Section).Concat(document.Members.Values.Select(m => m.SectionAtEnd).OfType<Section>())
            .Select(s => s.Profile).OfType<CatalogReference>()
            // O segundo perfil da composta vem só pela designação: vai junto se for um perfil do usuário.
            .SelectMany(r => new[] { r.Catalog == CatalogName ? r.Designation : null, r.Second }).OfType<string>().ToHashSet(StringComparer.Ordinal);
        var list = registry.All.Where(p => used.Contains(p.Designation)).Select(ToDefinition)
            // Os que o assistente cadastrou no documento e o computador ainda não conhece também vão.
            .Concat(document.ProfileDefinitions.Where(p => used.Contains(p.Designation) && registry.All.All(r => r.Designation != p.Designation)))
            .ToImmutableList();
        return document.ProfileDefinitions.SequenceEqual(list) ? document : document with { ProfileDefinitions = list };
    }

    /// <summary>Chave do material no campo <c>material</c> do catálogo.</summary>
    public static string MaterialKey(ProfileMaterial m) => m switch
    {
        ProfileMaterial.Aluminium => "aluminio",
        ProfileMaterial.Timber => "madeira",
        ProfileMaterial.Concrete => "concreto",
        _ => "aco",
    };

    // A classe só vale na madeira; em branco fica nula.
    private static string? ClassOf(UserProfile p) =>
        p.Material == ProfileMaterial.Timber && !string.IsNullOrWhiteSpace(p.TimberClass) ? p.TimberClass.Trim() : null;

    private static string FamilyName(UserShape shape, ProfileMaterial material, string? timberClass) =>
        material == ProfileMaterial.Steel ? shape.Key : $"{shape.Key} {MaterialKey(material)}{(timberClass is null ? "" : " " + timberClass)}";

    private static ProfileCatalog Load(string json)
    {
        try
        {
            using var stream = new MemoryStream(Encoding.UTF8.GetBytes(json));
            return ProfileCatalog.Load(stream);
        }
        catch (Exception e) when (e is JsonException or KeyNotFoundException or InvalidOperationException)
        {
            throw new InvalidDataException("O arquivo não é um catálogo de perfis válido: " + e.Message, e);
        }
    }
}

/// <summary>
/// Perfis do usuário em uso nesta sessão do programa: a biblioteca completa (embutidos e do usuário) e a busca pela
/// designação. Estado do programa, fora do modelo: o modelo guarda as propriedades da seção, então um arquivo com perfil
/// do usuário abre em outra máquina (só o desenho em perfil real fica como linha).
/// </summary>
public sealed class UserProfileRegistry
{
    private ProfileCatalog? _catalog;
    private ProfileLibrary? _library;

    // O cache é lido de outras threads (verificação, desenho em perfil real, ligações) enquanto a tela de perfis troca a
    // lista: sem a trava, uma leitura podia guardar um segundo catálogo depois do que foi para ProfileCatalogs.User, e o
    // perfil achado aqui deixava de ser a mesma instância do catálogo da busca (ToCoreSection saía sem Profile).
    private readonly Lock _gate = new();

    private readonly UserProfileRegistry? _computer;
    private IReadOnlyList<UserProfile> _profiles = [];
    private int _computerVersion;

    /// <summary>Registro do programa: o cadastro do computador e os perfis do arquivo aberto na janela.</summary>
    public static UserProfileRegistry Shared { get; } = new();

    public UserProfileRegistry()
    {
    }

    /// <summary>Registro de uma sessão: perfis do arquivo próprios e o cadastro do computador lido de <paramref name="computer"/>.</summary>
    public UserProfileRegistry(UserProfileRegistry computer)
    {
        _computer = computer;
        _computerVersion = computer.Version;
    }

    /// <summary>Cadastro deste computador (o que a tela de perfis do usuário edita e grava nas preferências).</summary>
    public IReadOnlyList<UserProfile> Profiles
    {
        get
        {
            lock (_gate)
            {
                if (_computer is { } c && c.Version != _computerVersion)
                {
                    _computerVersion = c.Version;
                    _catalog = null;
                    _library = null;
                }

                return _computer?.Profiles ?? _profiles;
            }
        }
        private set => _profiles = value;
    }

    /// <summary>Perfis que vieram no arquivo aberto (formato 37); valem sobre os do computador de mesmo nome.</summary>
    public IReadOnlyList<UserProfile> FromFile { get; private set; } = [];

    /// <summary>Os do arquivo e os do computador que o arquivo não traz.</summary>
    public IReadOnlyList<UserProfile> All => FromFile.Count == 0 ? Profiles
        : [.. FromFile, .. Profiles.Where(p => FromFile.All(f => !string.Equals(f.Designation, p.Designation, StringComparison.OrdinalIgnoreCase)))];

    /// <summary>Muda a cada troca da lista (o desenho em perfil real usa para limpar o cache).</summary>
    public int Version { get; private set; }

    public event EventHandler? Changed;

    /// <summary>Catálogo do usuário; nulo sem perfis.</summary>
    public ProfileCatalog? Catalog
    {
        get
        {
            lock (_gate)
            {
                var all = All; // lê o cadastro do computador antes, que pode limpar o guardado
                return all.Count == 0 ? null : _catalog ??= UserProfiles.ToCatalog(all);
            }
        }
    }

    /// <summary>Biblioteca com os catálogos embutidos e, se houver, o do usuário.</summary>
    public ProfileLibrary Library
    {
        get
        {
            lock (_gate)
            {
                var catalog = Catalog;
                return _library ??= catalog is { } c ? new ProfileLibrary(ProfileCatalogs.All.Append(c)) : ProfileLibrary.Embedded;
            }
        }
    }

    public void Set(IReadOnlyList<UserProfile> profiles)
    {
        if (_computer is not null)
            throw new InvalidOperationException("O cadastro do computador muda no registro do programa, não no da sessão.");
        lock (_gate)
            Profiles = profiles;
        Refresh();
    }

    /// <summary>Perfis do arquivo aberto (lista vazia ao abrir um arquivo sem eles ou num projeto novo).</summary>
    public void SetFromFile(IReadOnlyList<UserProfile> profiles)
    {
        lock (_gate)
        {
            if (profiles.Count == 0 && FromFile.Count == 0)
                return;
            FromFile = profiles;
        }

        Refresh();
    }

    private void Refresh()
    {
        lock (_gate)
        {
            _catalog = null;
            _library = null;
            // A verificação, a troca de perfil e as ligações acham o perfil gravado na seção pelos catálogos de Reacao.Catalogs.
            if (ReferenceEquals(this, Shared))
                ProfileCatalogs.User = Catalog;
            Version++;
        }

        Changed?.Invoke(this, EventArgs.Empty);
    }

    /// <summary>Procura a designação nos catálogos embutidos e depois nos do usuário.</summary>
    public CatalogProfile? Find(string designation)
    {
        if (ProfileCatalogs.FindAll(designation).FirstOrDefault() is { } p)
            return p;
        return Catalog is { } c && c.TryFind(designation, out var u) ? u : null;
    }
}
