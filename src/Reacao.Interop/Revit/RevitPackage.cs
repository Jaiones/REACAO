// Este arquivo é compilado também no add-in (src/Reacao.Revit, .NET 8): só biblioteca padrão, nada do núcleo.
using System.Globalization;
using System.Text.Json;
using System.Text.Json.Serialization;
using System.Text.RegularExpressions;

namespace Reacao.Interop.Revit;

/// <summary>Papel da barra no Revit: decide a categoria (pilar ou quadro estrutural) ao criar.</summary>
public enum RevitBarKind
{
    Beam,
    Column,
    Brace,
}

/// <summary>Contorno da seção no Revit, para montar a seção que não está no catálogo.</summary>
public enum RevitShape
{
    Other,
    Rectangle,
    Round,
}

/// <summary>Material como o Revit classifica.</summary>
public enum RevitMaterialKind
{
    Other,
    Steel,
    Concrete,
    PrecastConcrete,
    Timber,
    Aluminum,
}

/// <summary>Ponto da seção sobre a linha da barra (justificação em z do Revit), sempre no centro da largura.</summary>
public enum RevitJustification
{
    Centroid,
    Top,
    Center,
    Bottom,
}

/// <summary>Ponto ou direção em metros, nos eixos do modelo (Z para cima, como nos dois programas).</summary>
public sealed record RevitPoint(double X, double Y, double Z)
{
    public double DistanceTo(RevitPoint o) => Math.Sqrt((X - o.X) * (X - o.X) + (Y - o.Y) * (Y - o.Y) + (Z - o.Z) * (Z - o.Z));
}

public sealed record RevitLevel(string Name, double Elevation);

/// <summary>Eixo reto em planta.</summary>
public sealed record RevitGrid(string Name, double StartX, double StartY, double EndX, double EndY);

/// <summary>Tipo de família. Cotas em m e propriedades em m², m⁴ e m⁶; zero = o Revit não informou.</summary>
/// <param name="StrongInertia">Inércia no eixo de maior rigidez.</param>
public sealed record RevitSection(string Name, string Family = "", RevitShape Shape = RevitShape.Other, double Width = 0, double Height = 0,
    double Area = 0, double StrongInertia = 0, double WeakInertia = 0, double Torsion = 0, double Warping = 0)
{
    /// <summary>Espessuras da mesa e da alma do perfil I; zero nos outros formatos.</summary>
    public double FlangeThickness { get; init; }

    public double WebThickness { get; init; }

    /// <summary>Segundo nome do perfil ("W 18 x 55" para o W 460 x 82,0): o template do Revit pode usar qualquer um dos dois.</summary>
    public string Alias { get; init; } = "";

    /// <summary>Cotas do tipo no Revit (m), pelo nome do parâmetro. Só no pacote que sai do Revit.</summary>
    public IReadOnlyDictionary<string, double> Parameters { get; init; } = new Dictionary<string, double>();

    /// <summary>Famílias do template que fazem esta seção, para o add-in criar o tipo que falta. Só no pacote que sai do Reação.</summary>
    public IReadOnlyList<RevitTypeRecipe> Recipes { get; init; } = [];

    /// <summary>
    /// Contorno da seção (m, eixos centroidais): cada laço é x, y, x, y..., externo no sentido anti-horário e furo no horário. Só na seção que nenhuma
    /// família do template faz, para o add-in criar a família dela.
    /// </summary>
    public IReadOnlyList<IReadOnlyList<double>> Contour { get; init; } = [];

    /// <summary>
    /// Parâmetros que fazem esta seção na família do tipo <paramref name="loaded"/>; nulo se a família não serve. O concreto usa
    /// b e h em qualquer família de concreto da mesma forma (só b na de pilar quadrado e na redonda).
    /// </summary>
    /// <param name="concrete">A família e o material da barra são de concreto.</param>
    public RevitTypeRecipe? RecipeFor(RevitSection loaded, bool concrete)
    {
        if (Recipes.FirstOrDefault(r => r.Family == loaded.Family) is { } recipe)
            return recipe;
        if (!concrete || Shape == RevitShape.Other || Shape != loaded.Shape || !(Height > 0) || !loaded.Parameters.ContainsKey("b"))
            return null;
        if (Shape == RevitShape.Round)
            return new RevitTypeRecipe(loaded.Family, new Dictionary<string, double> { ["b"] = Height });
        if (loaded.Parameters.ContainsKey("h"))
            return new RevitTypeRecipe(loaded.Family, new Dictionary<string, double> { ["b"] = Width, ["h"] = Height });
        return Math.Abs(Width - Height) < 0.0005 && Math.Abs(loaded.Width - loaded.Height) < 0.0005
            ? new RevitTypeRecipe(loaded.Family, new Dictionary<string, double> { ["b"] = Width })
            : null;
    }

    /// <summary>
    /// A mesma seção: um dos nomes bate, as cotas batem no retângulo e no círculo ("300 x 450mm" do Revit é o "Ret 30x45" do
    /// Reação) ou o tipo é da família do template com as mesmas cotas ("C100x50x17x2.65" é o "UE 100 x 50 x 17 x 2,65").
    /// </summary>
    public bool Matches(RevitSection o) =>
        RevitNames.Key(Name) == RevitNames.Key(o.Name)
        || (Alias.Length > 0 && RevitNames.Key(Alias) == RevitNames.Key(o.Name))
        || (o.Alias.Length > 0 && RevitNames.Key(o.Alias) == RevitNames.Key(Name))
        || (Shape != RevitShape.Other && Shape == o.Shape && Height > 0 && Math.Abs(Height - o.Height) < 0.0005
            && (Shape == RevitShape.Round || Math.Abs(Width - o.Width) < 0.0005))
        || Recipes.Any(r => r.Fits(o))
        || o.Recipes.Any(r => r.Fits(this));

    /// <summary>
    /// A família do template abre para o lado contrário ao do Reação (medido no Revit em 26/12: alma do U e canto da cantoneira no lado positivo).
    /// Meia volta em torno do eixo acerta as duas: o U é simétrico na altura, e a cantoneira tem abas iguais.
    /// </summary>
    public static bool IsTurned(string family) => family is "Perfil Tipo U - Simples" or "Perfil Tipo C - Simples" or "Cantoneira - Simples";
}

/// <summary>Família do Revit e as cotas (m) dos parâmetros de tipo que dão a seção nela.</summary>
public sealed record RevitTypeRecipe(string Family, IReadOnlyDictionary<string, double> Parameters)
{
    /// <summary>Valores que acompanham o tipo criado, mas não o identificam (raios e centroide).</summary>
    public IReadOnlyDictionary<string, double> Derived { get; init; } = new Dictionary<string, double>();

    /// <summary>O tipo é desta família e tem estas cotas: meio milímetro nas medidas e um décimo na espessura, que separa 2,65 de 3,00.</summary>
    public bool Fits(RevitSection type) => type.Family == Family && Parameters.Count > 0
        && Parameters.All(p => type.Parameters.TryGetValue(p.Key, out var v) && Math.Abs(v - p.Value) < (p.Key == "t" ? 0.0001 : 0.0005));
}

/// <summary>Material com E e G em kN/m², γ em kN/m³ e fck em MPa; zero = o Revit não informou.</summary>
public sealed record RevitMaterial(string Name, RevitMaterialKind Kind = RevitMaterialKind.Other, double ElasticModulus = 0, double ShearModulus = 0,
    double UnitWeight = 0, double ThermalExpansion = 0, double Fck = 0)
{
    /// <summary>Escoamento do aço (kN/m²); 0 = o pacote não traz.</summary>
    public double Fy { get; init; }

    /// <summary>Ruptura do aço (kN/m²); 0 = o pacote não traz.</summary>
    public double Fu { get; init; }

    /// <summary>O mesmo material: o nome bate, um aço contém o nome do outro ("Aço ASTM A992" e "ASTM A992") ou os dois são concreto de mesmo fck.</summary>
    public bool Matches(RevitMaterial o)
    {
        var (a, b) = (RevitNames.MaterialKey(Name), RevitNames.MaterialKey(o.Name));
        return a == b
            || (Kind == RevitMaterialKind.Steel && o.Kind == Kind && a.Length > 0 && b.Length > 0 && (a.Contains(b) || b.Contains(a)))
            || (Kind == o.Kind && Fck > 0 && Math.Abs(Fck - o.Fck) < 0.1);
    }
}

/// <summary>Barra física: um elemento do Revit, que pode passar por vários nós.</summary>
/// <param name="Id">
/// Número da barra no Reação. O add-in grava esse número no elemento do Revit; é ele que casa as duas pontas da troca.
/// </param>
/// <param name="Up">Direção da altura da seção (a alma do perfil I), unitária e perpendicular ao eixo.</param>
public sealed record RevitBar(int Id, RevitBarKind Kind, RevitPoint Start, RevitPoint End, RevitPoint Up, string Section, string Material)
{
    public RevitJustification Justification { get; init; }

    /// <summary>Liberações no início (Fx, Fy, Fz, Mx, My, Mz; verdadeiro = solto); nulo = nada solto.</summary>
    public IReadOnlyList<bool>? ReleasesAtStart { get; init; }

    /// <summary>Liberações no fim, na mesma ordem.</summary>
    public IReadOnlyList<bool>? ReleasesAtEnd { get; init; }

    /// <summary>Terça ou longarina: a viga leva esse uso estrutural no Revit, e as ligações de terça dependem dele.</summary>
    public bool Purlin { get; init; }

    /// <summary>
    /// Do eixo da barra ao meio da caixa da seção (m, no sentido de <see cref="Up"/>): o centroide da cantoneira fora do meio, a terça apoiada em cima
    /// da viga. O Revit põe na linha o meio da caixa.
    /// </summary>
    public double Offset { get; init; }

    /// <summary>O mesmo para o lado (m, no sentido de <see cref="Up"/> x direção da barra): o centroide do U fica perto da alma.</summary>
    public double Side { get; init; }

    /// <summary>Quanto falta para a seção chegar ao início e ao fim da barra (m): o banzo soldado na face do pilar para nela, e o eixo vai até o nó.</summary>
    public double CutAtStart { get; init; }

    public double CutAtEnd { get; init; }

    /// <summary>
    /// Do início e do fim da barra à face vertical em que ela termina (m, pelo eixo), na diagonal soldada no pilar; zero = ponta em esquadro.
    /// O recuo então deixa a seção passar da face, e o add-in corta a sobra no plano dela.
    /// </summary>
    public double FaceAtStart { get; init; }

    public double FaceAtEnd { get; init; }

    /// <summary>Nome da barra no projeto (V12, P3), que vira a marca no Revit; vazio se o modelo não a nomeia.</summary>
    public string Mark { get; init; } = "";

    [JsonIgnore]
    public double Length => Start.DistanceTo(End);
}

/// <summary>Apoio pontual: Ux, Uy, Uz, Rx, Ry, Rz (verdadeiro = fixo), nos eixos globais.</summary>
public sealed record RevitSupport(RevitPoint Point, IReadOnlyList<bool> Fixed);

/// <summary>
/// Armadura de uma barra de concreto, para virar Rebar no Revit. Com <see cref="Radius"/> zero, <see cref="Points"/> é o eixo
/// (barra reta: dois pontos; estribo: polígono sem repetir o primeiro ponto, que é o canto dos ganchos; grampo: estribo de
/// dois pontos, com gancho em cada um); com raio, é o centro do estribo circular.
/// </summary>
/// <param name="Bar">Número da barra (elemento do Revit) que recebe a armadura; dentro de um <see cref="RevitSlab"/>, o número dele.</param>
/// <param name="Direction">Direção da repetição; no estribo, também a normal do plano.</param>
/// <param name="HookAngle">Ângulo do gancho nas duas pontas do estribo (rad); zero = sem gancho.</param>
/// <param name="Steel">Aço, "CA-50" por exemplo, para escolher o tipo de vergalhão.</param>
/// <param name="Layer">Camada da longitudinal da viga: 1 junto à face; zero = não se aplica.</param>
public sealed record RevitRebar(int Bar, string Mark, bool Stirrup, double Diameter, string Steel, IReadOnlyList<RevitPoint> Points, RevitPoint Direction,
    int Count = 1, double Spacing = 0, double HookAngle = 0, double Radius = 0, int Layer = 0)
{
    /// <summary>
    /// Eixo da segunda barra em diante, quando as do conjunto não ficam em passo igual (as costelas dos dois lados da viga, os negativos entre os do
    /// pilar). O conjunto nasce com <see cref="Count"/>, <see cref="Spacing"/> e <see cref="Direction"/>, e cada barra é levada ao lugar dela.
    /// </summary>
    public IReadOnlyList<IReadOnlyList<RevitPoint>> Places { get; init; } = [];

    internal bool IsValid => Mark is not null && Steel is not null && Direction is not null && Points is not null && Points.All(p => p is not null)
        && Diameter > 0 && Count >= 1 && (Count == 1 || Spacing > 0) && Radius >= 0
        && Places is not null && (Places.Count == 0 || Places.Count == Count - 1) && Places.All(b => b is not null && b.Count == Points.Count && b.All(p => p is not null))
        && Points.Count >= (Radius > 0 ? 1 : 2);
}

/// <summary>
/// Elemento de concreto horizontal, de espessura constante ou piramidal, com a armadura dele: no Revit, laje de fundação (sapata e bloco) ou piso.
/// Fica fora da numeração das barras: a fundação 1 e a barra 1 são elementos diferentes.
/// </summary>
/// <param name="Outline">Contorno da face de cima, sem repetir o primeiro ponto; na sapata e no bloco, o primeiro lado é o da direção a.</param>
public sealed record RevitSlab(int Number, bool Foundation, IReadOnlyList<RevitPoint> Outline, double Thickness, string Material)
{
    /// <summary>Armadura; em <see cref="RevitRebar.Bar"/>, o número deste elemento.</summary>
    public IReadOnlyList<RevitRebar> Rebars { get; init; } = [];

    /// <summary>Topo de cada estaca, na face de baixo do bloco.</summary>
    public IReadOnlyList<RevitPoint> Piles { get; init; } = [];

    public double PileDiameter { get; init; }

    /// <summary>Aberturas da laje: contornos na face de cima, como o dela.</summary>
    public IReadOnlyList<IReadOnlyList<RevitPoint>> Openings { get; init; } = [];

    /// <summary>Altura na borda da sapata piramidal; zero = altura constante.</summary>
    public double EdgeThickness { get; init; }

    /// <summary>Topo plano da sapata piramidal, na face de cima: dele, os panos descem até a borda.</summary>
    public IReadOnlyList<RevitPoint> Plateau { get; init; } = [];

    /// <summary>
    /// Pilarete de concreto entre a sapata e a placa de base do pilar de aço, como um pilar vertical com o topo no nó. O número é o da fundação com sinal
    /// negativo: ele não é barra do Reação, e a leitura do Revit o pula.
    /// </summary>
    public RevitBar? Pedestal { get; init; }

    /// <summary>Armadura que fica toda acima da face de cima, dentro do pilarete: os estribos dele.</summary>
    public bool InPedestal(RevitRebar rebar) => Pedestal is not null && rebar.Points.All(p => p.Z > Outline[0].Z);

    /// <summary>Camada de baixo da laje aliviada (nervuras, vigotas, painel ou chapa), dentro de <see cref="Thickness"/>; zero = maciça. A de cima, de concreto, é o resto.</summary>
    public double LowerThickness { get; init; }

    /// <summary>Nome da camada de baixo, que vira material no Revit ("Nervuras 9/49 cm").</summary>
    public string LowerMaterial { get; init; } = "";

    /// <summary>Esforços da fundação para a planta de locação; nulo sem resultados de serviço ou com mais de um pilar nela.</summary>
    public RevitFoundationLoads? Loads { get; init; }

    /// <summary>Parte do volume da laje que é concreto (0 a 1): menor que 1 na nervurada, que no Revit é um piso cheio. Zero na aliviada = o Reação não sabe.</summary>
    public double ConcreteShare { get; init; }

    internal bool IsValid => ConcreteShare is >= 0 and <= 1 && LowerThickness >= 0 && LowerThickness < Thickness && (LowerThickness == 0 || LowerMaterial is { Length: > 0 }) && Number >= 1 && Outline is { Count: >= 3 } && Outline.All(p => p is not null) && Thickness > 0 && Material is not null
        && Rebars is not null && Rebars.All(r => r is { IsValid: true }) && Piles is not null && Piles.All(p => p is not null) && (Piles.Count == 0 || PileDiameter > 0)
        && EdgeThickness >= 0 && EdgeThickness < Thickness && Plateau is not null && Plateau.All(p => p is not null) && Plateau.Count == (EdgeThickness > 0 ? 4 : 0)
        && Openings is not null && Openings.All(o => o is { Count: >= 3 } && o.All(p => p is not null))
        && (Pedestal is null || (Foundation && Pedestal is { Kind: RevitBarKind.Column, Start: not null, End: not null, Up: not null, Section: not null, Material: not null } && Pedestal.Id == -Number));
}

/// <summary>
/// Extremos do que o pilar aplica no topo da fundação, nos eixos X e Y do modelo, em kN e kN·m: compressão positiva, momento pela regra da mão
/// direita em torno do eixo. O maior dos horizontais e momentos é zero ou mais, e o menor, zero ou menos.
/// </summary>
public sealed record RevitFoundationLoads(double NMax, double NMin, double MxMax, double MxMin, double MyMax, double MyMin, double FxMax, double FxMin, double FyMax, double FyMin)
{
    /// <summary>Extremos de várias combinações; nulo sem nenhuma.</summary>
    public static RevitFoundationLoads? Of(IReadOnlyCollection<(double N, double Mx, double My, double Fx, double Fy)> loads)
    {
        ArgumentNullException.ThrowIfNull(loads);
        if (loads.Count == 0)
            return null;
        double Max(Func<(double N, double Mx, double My, double Fx, double Fy), double> of) => Math.Max(0, loads.Max(of));
        double Min(Func<(double N, double Mx, double My, double Fx, double Fy), double> of) => Math.Min(0, loads.Min(of));
        return new(loads.Max(l => l.N), loads.Min(l => l.N), Max(l => l.Mx), Min(l => l.Mx), Max(l => l.My), Min(l => l.My), Max(l => l.Fx), Min(l => l.Fx), Max(l => l.Fy), Min(l => l.Fy));
    }
}

/// <summary>Ligação padrão do Revit (Structural Connection). Medidas em m, com as chaves neutras de RevitConnections ("plate.thickness").</summary>
/// <param name="Number">Número da ligação no Reação.</param>
/// <param name="Type">Nome do tipo na biblioteca do Revit, em inglês.</param>
/// <param name="Bars">Elementos do Revit pelo número da barra, na ordem que o catálogo do Revit pede para o tipo; fora dela a ligação sai sem peças.</param>
/// <param name="Point">Nó da ligação: diz em que ponta das barras ela fica.</param>
public sealed record RevitConnection(int Number, string Type, IReadOnlyList<int> Bars, RevitPoint Point, IReadOnlyDictionary<string, double> Values,
    IReadOnlyDictionary<string, string> Texts)
{
    /// <summary>Identificador do tipo no Revit, igual em todos os idiomas.</summary>
    public Guid TypeId { get; init; }

    /// <summary>A cartela que o tipo do Revit não monta, com a forma do cálculo; nula quando o tipo serve.</summary>
    public RevitGusset? Gusset { get; init; }

    internal bool IsValid => Type is { Length: > 0 } && Bars is { Count: > 0 } && Point is not null && Values is not null && Texts is not null
        && Gusset is null or { Contour.Count: >= 3, Normal: not null, WeldStart: not null, WeldEnd: not null, Bolts: not null };
}

/// <summary>
/// Cartela num plano que não contém o eixo do apoio (dentro do U, soldada na alma): a "Gusset plate at one diagonal" põe a chapa sempre no plano das
/// duas barras, a 90° desta. O add-in a cria com as peças de aço do Revit.
/// </summary>
/// <param name="Contour">Contorno da chapa no meio da espessura.</param>
/// <param name="Normal">Normal da chapa.</param>
/// <param name="WeldStart">Começo da borda soldada no apoio, no meio da espessura.</param>
/// <param name="WeldEnd">Fim dela.</param>
/// <param name="Bolts">Centro do grupo de parafusos.</param>
/// <param name="Cut">Do nó à ponta da diagonal, que é cortada antes do apoio; zero sem corte.</param>
public sealed record RevitGusset(IReadOnlyList<RevitPoint> Contour, RevitPoint Normal, RevitPoint WeldStart, RevitPoint WeldEnd, RevitPoint Bolts, double Cut);

/// <summary>Chapa soldada numa barra sem ligação padrão do Revit que a leve: as que prolongam as abas do banzo U no nó da treliça.</summary>
/// <param name="Bar">Elemento do Revit em que ela é soldada, pelo número da barra.</param>
/// <param name="Contour">Contorno da chapa no meio da espessura.</param>
/// <param name="Normal">Normal da chapa.</param>
public sealed record RevitPlate(int Bar, IReadOnlyList<RevitPoint> Contour, RevitPoint Normal, double Thickness, string Steel)
{
    /// <summary>Marca das chapas no Revit.</summary>
    public const string Mark = "Chapa do nó";

    /// <summary>Centro da caixa que a envolve.</summary>
    [JsonIgnore]
    public RevitPoint Center => new((Contour.Min(p => p.X) + Contour.Max(p => p.X)) / 2, (Contour.Min(p => p.Y) + Contour.Max(p => p.Y)) / 2, (Contour.Min(p => p.Z) + Contour.Max(p => p.Z)) / 2);

    internal bool IsValid => Contour is { Count: >= 3 } && Contour.All(p => p is not null) && Normal is not null && Thickness > 0 && Steel is not null;
}

/// <summary>Pacote de troca entre o Reação e o add-in do Revit (ADR 0180), em JSON, com metros, kN e radianos.</summary>
public sealed record RevitPackage
{
    /// <summary>Extensão do arquivo, sem ponto.</summary>
    public const string Extension = "rvtreacao";

    /// <summary>Versão do pacote que este código escreve e a mais nova que lê.</summary>
    public const int CurrentVersion = 2;

    private static readonly JsonSerializerOptions Options = new()
    {
        WriteIndented = true,
        PropertyNamingPolicy = JsonNamingPolicy.CamelCase,
        Encoder = System.Text.Encodings.Web.JavaScriptEncoder.UnsafeRelaxedJsonEscaping,
        Converters = { new JsonStringEnumConverter(JsonNamingPolicy.CamelCase) },
    };

    public int Version { get; init; } = CurrentVersion;
    public string Project { get; init; } = "";
    public IReadOnlyList<RevitLevel> Levels { get; init; } = [];
    public IReadOnlyList<RevitGrid> Grids { get; init; } = [];
    public IReadOnlyList<RevitSection> Sections { get; init; } = [];
    public IReadOnlyList<RevitMaterial> Materials { get; init; } = [];
    public IReadOnlyList<RevitBar> Bars { get; init; } = [];
    public IReadOnlyList<RevitSupport> Supports { get; init; } = [];

    /// <summary>Armaduras das barras de concreto; só no pacote que sai do Reação.</summary>
    public IReadOnlyList<RevitRebar> Rebars { get; init; } = [];

    /// <summary>Lajes maciças e fundações, com a armadura delas; só no pacote que sai do Reação.</summary>
    public IReadOnlyList<RevitSlab> Slabs { get; init; } = [];

    public IReadOnlyList<RevitConnection> Connections { get; init; } = [];

    /// <summary>Chapas soltas dos nós de treliça de U; só no pacote que sai do Reação.</summary>
    public IReadOnlyList<RevitPlate> Plates { get; init; } = [];

    /// <summary>Maior número de barra usado; no pacote do Reação, contando os trechos entre nós.</summary>
    public int LastNumber { get; init; }

    /// <summary>O que quem escreveu o pacote não conseguiu levar.</summary>
    public IReadOnlyList<string> Warnings { get; init; } = [];

    /// <summary>Seção da barra; só com o nome quando o pacote não a descreve.</summary>
    public RevitSection SectionOf(RevitBar bar) => Sections.FirstOrDefault(s => s.Name == bar.Section) ?? new RevitSection(bar.Section);

    /// <summary>Material da barra; só com o nome quando o pacote não o descreve.</summary>
    public RevitMaterial MaterialOf(RevitBar bar) => MaterialNamed(bar.Material);

    public RevitMaterial MaterialNamed(string name) => Materials.FirstOrDefault(m => m.Name == name) ?? new RevitMaterial(name);

    public string ToJson() => JsonSerializer.Serialize(this, Options);

    /// <summary>Lê o pacote; lança <see cref="InvalidDataException"/> se o arquivo não serve.</summary>
    public static RevitPackage FromJson(string json)
    {
        RevitPackage? p;
        try
        {
            p = JsonSerializer.Deserialize<RevitPackage>(json, Options);
        }
        catch (JsonException e)
        {
            throw new InvalidDataException($"O arquivo não é um pacote do Revit para o Reação: {e.Message}", e);
        }

        if (p is null || p.Version < 1)
            throw new InvalidDataException("O arquivo não é um pacote do Revit para o Reação.");
        if (p.Version > CurrentVersion)
            throw new InvalidDataException($"O pacote é da versão {p.Version}, mais nova que a {CurrentVersion} que este programa lê. Atualize o programa.");
        if (p.Levels is null || p.Grids is null || p.Sections is null || p.Materials is null || p.Bars is null || p.Supports is null || p.Rebars is null || p.Slabs is null || p.Connections is null || p.Plates is null || p.Warnings is null
            || p.Levels.Any(l => l?.Name is null) || p.Grids.Any(g => g?.Name is null) || p.Sections.Any(s => s?.Name is null || s.Alias is null || s.Parameters is null || s.Recipes is null || s.Recipes.Any(r => r?.Family is null || r.Parameters is null || r.Derived is null)) || p.Materials.Any(m => m?.Name is null)
            || p.Supports.Any(s => s?.Point is null || s.Fixed is not { Count: 6 }))
            throw new InvalidDataException("O pacote do Revit está incompleto.");
        foreach (var b in p.Bars)
        {
            if (b?.Start is null || b.End is null || b.Up is null || b.Section is null || b.Material is null || b.Id < 1
                || b.ReleasesAtStart is { Count: not 6 } || b.ReleasesAtEnd is { Count: not 6 })
                throw new InvalidDataException($"A barra {b?.Id} do pacote do Revit está incompleta.");
        }

        if (p.Rebars.Any(r => r is not { IsValid: true }))
            throw new InvalidDataException("O pacote do Revit tem armadura incompleta.");
        if (p.Slabs.Any(s => s is not { IsValid: true }))
            throw new InvalidDataException("O pacote do Revit tem laje ou fundação incompleta.");
        if (p.Slabs.GroupBy(s => (s.Foundation, s.Number)).FirstOrDefault(g => g.Count() > 1) is { } twice)
            throw new InvalidDataException($"O pacote do Revit tem mais de uma {(twice.Key.Foundation ? "fundação" : "laje")} com o número {twice.Key.Number}.");
        if (p.Connections.Any(c => c is not { IsValid: true }))
            throw new InvalidDataException("O pacote do Revit tem ligação incompleta.");
        if (p.Plates.Any(c => c is not { IsValid: true }))
            throw new InvalidDataException("O pacote do Revit tem chapa incompleta.");
        if (p.Bars.GroupBy(b => b.Id).FirstOrDefault(g => g.Count() > 1) is { } repeated)
            throw new InvalidDataException($"O pacote do Revit tem mais de uma barra com o número {repeated.Key}.");
        return p;
    }
}

/// <summary>O que muda no Revit ao receber um pacote do Reação. Nada é apagado: a sobra só é listada.</summary>
/// <param name="Create">Barras que o Revit ainda não tem.</param>
/// <param name="Update">Barras com geometria, seção, material ou giro diferentes.</param>
/// <param name="OnlyInRevit">Números das barras do Revit que o pacote não traz.</param>
/// <param name="MissingSections">Seções sem tipo de família, nem família para criar o tipo: as barras delas ficam fora de Create e Update.</param>
public sealed record RevitPlan(IReadOnlyList<RevitBar> Create, IReadOnlyList<RevitBar> Update, int Unchanged, IReadOnlyList<int> OnlyInRevit,
    IReadOnlyList<string> MissingSections)
{
    /// <summary>Diferença de posição que conta como mudança (m): a leitura no Reação encosta pontas até 5 mm, e isso não pode mover o Revit.</summary>
    public const double Tolerance = 0.005001;

    /// <param name="current">O que está no Revit agora.</param>
    /// <param name="incoming">O que veio do Reação.</param>
    /// <param name="hasType">O projeto do Revit tem o tipo de família da barra ou pode criá-lo.</param>
    public static RevitPlan Compare(RevitPackage current, RevitPackage incoming, Func<RevitBar, bool> hasType)
    {
        var here = current.Bars.ToDictionary(b => b.Id);
        var (create, update, missing, unchanged) = (new List<RevitBar>(), new List<RevitBar>(), new SortedSet<string>(StringComparer.Ordinal), 0);
        foreach (var b in incoming.Bars)
        {
            var old = here.GetValueOrDefault(b.Id);
            if (old is not null && SamePlace(old, b) && current.SectionOf(old).Matches(incoming.SectionOf(b)) && current.MaterialOf(old).Matches(incoming.MaterialOf(b)))
                unchanged++;
            else if (!hasType(b))
                missing.Add(b.Section);
            else
                (old is null ? create : update).Add(b);
        }

        var ids = incoming.Bars.Select(b => b.Id).ToHashSet();
        return new RevitPlan(create, update, unchanged, here.Keys.Where(id => !ids.Contains(id)).OrderBy(id => id).ToList(), missing.ToList());
    }

    private static bool SamePlace(RevitBar a, RevitBar b)
    {
        // Sentido trocado é a mesma barra.
        var ends = (a.Start.DistanceTo(b.Start) <= Tolerance && a.End.DistanceTo(b.End) <= Tolerance)
            || (a.Start.DistanceTo(b.End) <= Tolerance && a.End.DistanceTo(b.Start) <= Tolerance);
        // Sentido trocado troca também as pontas do recuo.
        var (start, end) = a.Start.DistanceTo(b.Start) <= Tolerance ? (a.CutAtStart, a.CutAtEnd) : (a.CutAtEnd, a.CutAtStart);
        // Afastamento e recuo postos à mão no Revit ficam, se o Reação não pede outros.
        bool Same(double here, double asked) => asked == 0 || Math.Abs(here - asked) <= Tolerance;
        var side = a.Start.DistanceTo(b.Start) <= Tolerance ? a.Side : -a.Side;
        return ends && Same(a.Offset, b.Offset) && Same(side, b.Side) && Same(start, b.CutAtStart) && Same(end, b.CutAtEnd) && a.Up.X * b.Up.X + a.Up.Y * b.Up.Y + a.Up.Z * b.Up.Z > 0.9999;
    }
}

/// <summary>Comparação de nomes de perfil e de material entre os dois programas.</summary>
public static class RevitNames
{
    /// <summary>"W 310 x 38,7", "W310X38.7" e "w310×38.70" dão a mesma chave.</summary>
    public static string Key(string name)
    {
        var s = Regex.Replace(name.ToUpperInvariant().Replace("×", "X"), @"\d+(?:[.,]\d+)?",
            m => double.Parse(m.Value.Replace(',', '.'), CultureInfo.InvariantCulture).ToString("0.####", CultureInfo.InvariantCulture));
        return Regex.Replace(s, @"\s+", "");
    }

    /// <summary>Como <see cref="Key"/>, com "Grade" e "Grau" iguais.</summary>
    public static string MaterialKey(string name) => Key(name).Replace("GRADE", "GRAU");
}

/// <summary>Numeração das barras no Revit (ADR 0180).</summary>
public static class RevitNumbering
{
    /// <summary>
    /// Números das barras na ordem dada (a mais antiga primeiro). Quem já tem número fica com ele; a cópia de um
    /// elemento traz o mesmo número e recebe outro. Os novos começam depois de <paramref name="mark"/>, e a marca
    /// devolvida deixa uma folga acima deles para os trechos e as barras que o Reação criar.
    /// </summary>
    public static (IReadOnlyList<int> Numbers, int Mark) Assign(IReadOnlyList<int?> stored, int mark)
    {
        var used = new HashSet<int>();
        var numbers = stored.Select(n => n is { } v && v > 0 && used.Add(v) ? v : 0).ToArray();
        var next = Math.Max(mark, used.DefaultIfEmpty(0).Max());
        if (!numbers.Contains(0))
            return (numbers, next);
        for (var i = 0; i < numbers.Length; i++)
        {
            if (numbers[i] == 0)
                numbers[i] = ++next;
        }

        return (numbers, next + 1000 + 10 * numbers.Length);
    }
}
