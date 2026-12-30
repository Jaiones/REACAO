using Reacao.Catalogs.Materials;
using Reacao.Catalogs.Sections;

namespace Reacao.Catalogs.Profiles;

/// <summary>Formato do perfil de catálogo, que define quais cotas ele tem e como a seção é montada.</summary>
public enum ProfileShape
{
    /// <summary>I ou H de mesas paralelas. Cotas: d, bf, tw, tf, r.</summary>
    ParallelFlangeI,

    /// <summary>
    /// I monossimétrico soldado. Cotas: d, bf, tw, tfs, tfi (mesas de mesma largura) ou d, bfs, bfi,
    /// tw, tfs, tfi (s = mesa superior, i = mesa inferior).
    /// </summary>
    MonosymmetricI,

    /// <summary>I de mesas inclinadas (padrão americano). Cotas: d, bf, tw, tf.</summary>
    TaperedFlangeI,

    /// <summary>U de mesas inclinadas (padrão americano). Cotas: d, bf, tw, tf.</summary>
    TaperedFlangeChannel,

    /// <summary>T laminado de cantos vivos. Cotas: d (altura total), bf, tw, tf.</summary>
    Tee,

    /// <summary>
    /// Trilho Vignole. Cotas: h, b (patim), c (boleto), tw, hc (altura do boleto no eixo), hp (altura do
    /// patim no eixo), i (inclinação das superfícies de ajuste); opcionais rc e rp (concordâncias da
    /// alma com o boleto e com o patim), rb (cantos do boleto), ra e ya (raio das faces da alma e altura do
    /// seu centro) e rt (raio de coroamento do topo do boleto).
    /// </summary>
    Rail,

    /// <summary>Cantoneira laminada. Cotas: b, t (abas iguais) ou a, b, t; opcionais r1 (raio interno) e r2 (raio das pontas).</summary>
    Angle,

    /// <summary>Barra redonda. Cota: d.</summary>
    RoundBar,

    /// <summary>Barra chata. Cotas: b (largura), t.</summary>
    FlatBar,

    /// <summary>Tubo circular. Cotas: d, t.</summary>
    CircularTube,

    /// <summary>Tubo quadrado ou retangular. Cotas: b, h, t, r (raio externo dos cantos).</summary>
    RectangularTube,

    /// <summary>U simples formado a frio. Cotas: bw, bf, t, ri.</summary>
    ColdFormedChannel,

    /// <summary>U enrijecido formado a frio. Cotas: bw, bf, D, t, ri.</summary>
    ColdFormedLippedChannel,

    /// <summary>Cantoneira formada a frio. Cotas: a, b, t, ri.</summary>
    ColdFormedAngle,

    /// <summary>
    /// Z enrijecido formado a frio. Cotas: bw, bf, D, t, ri (abas iguais) ou bw, bfs, bfi (abas superior
    /// e inferior), Ds, Di (enrijecedores), t, ri. O ângulo do enrijecedor é da família (90° ou 45°).
    /// </summary>
    ColdFormedLippedZ,

    /// <summary>Cartola formada a frio. Cotas: bw, bf, D, t, ri.</summary>
    ColdFormedHat,

    /// <summary>Z simples formado a frio. Cotas: bw, bf, t, ri (abas iguais) ou bw, bfs, bfi, t, ri.</summary>
    ColdFormedZ,

    /// <summary>Cantoneira enrijecida formada a frio. Cotas: a, b, D, t, ri.</summary>
    ColdFormedLippedAngle,

    /// <summary>
    /// Cartola (ômega) de almas inclinadas formada a frio. Cotas: h, bt (mesa superior), bb (largura
    /// na base), bf (aba), t, ri; opcional D (enrijecedor na ponta das abas).
    /// </summary>
    ColdFormedTrapezoidalHat,

    /// <summary>Seção retangular de concreto. Cotas: b (largura), h (altura).</summary>
    ConcreteRectangle,

    /// <summary>Seção circular de concreto. Cota: d.</summary>
    ConcreteCircle,

    /// <summary>Viga T de concreto. Cotas: bw (alma), h (altura total), bf (largura da mesa), hf (espessura da mesa).</summary>
    ConcreteTee,

    /// <summary>
    /// Viga L de concreto (mesa de um lado só, para a direita da alma). Cotas: bw, h, bf (largura da mesa com a alma), hf.
    /// </summary>
    ConcreteL,

    /// <summary>Seção I de concreto. Cotas: bw, h, bfs, hfs (mesa superior), bfi, hfi (mesa inferior).</summary>
    ConcreteI,

    /// <summary>Seção retangular vazada (caixão) de concreto, parede de espessura única. Cotas: b, h, t.</summary>
    ConcreteHollowRectangle,

    /// <summary>Seção circular vazada (tubo) de concreto. Cotas: d (externo), t (parede).</summary>
    ConcreteHollowCircle,

    /// <summary>Peça de madeira serrada retangular. Cotas: b (largura), h (altura).</summary>
    TimberRectangle,

    /// <summary>Peça de madeira roliça. Cota: d.</summary>
    TimberCircle,

    /// <summary>
    /// Caixão de concreto de uma ou várias células, com lajes e almas de espessuras próprias. Cotas: b, h, ts (laje
    /// superior), ti (laje inferior), tw (almas), n (células).
    /// </summary>
    ConcreteCellularBox,

    /// <summary>
    /// Seção U de concreto, de caixa de escada ou elevador: alma com duas mesas iguais para a direita. Cotas: bw (alma),
    /// h (altura total), bf (comprimento das mesas com a alma), hf (espessura das mesas).
    /// </summary>
    ConcreteU,
}

/// <summary>Material do perfil, que dá a massa específica. No JSON: "aco", "aluminio", "madeira" ou "concreto".</summary>
public enum ProfileMaterial
{
    Steel,
    Aluminium,
    Timber,
    Concrete,
}

/// <summary>
/// Perfil de catálogo: guarda só a designação, o formato e as cotas em milímetros. Todas as
/// propriedades geométricas são calculadas pelo Reação a partir dessas cotas, em metros.
/// </summary>
public sealed class CatalogProfile : ISectionShape
{
    /// <summary>Massa específica do aço usada na massa linear: 7850 kg/m³.</summary>
    public const double SteelDensity = 7850.0;

    /// <summary>Massa específica do concreto armado, em kg/m³ (ABNT NBR 6118:2023, item 8.2.2).</summary>
    public const double ReinforcedConcreteDensity = 2500.0;

    /// <summary>
    /// Massa específica aparente de referência da madeira, 600 kg/m³ (classe C30 das coníferas, ABNT NBR 7190; citada
    /// de memória); vale quando a família não informa a classe (D20 a D60).
    /// </summary>
    public const double TimberDensity = 600.0;

    /// <summary>Massa específica do alumínio, 2700 kg/m³ (Aluminum Design Manual, valor nominal das ligas estruturais).</summary>
    public const double AluminiumDensity = 2700.0;

    private readonly double _slope;
    private readonly double _lipAngle;
    private readonly double _flangeGauge;
    private readonly Fabrication? _fabrication;
    private readonly ProfileMaterial? _material;
    private ISectionShape? _section;

    internal CatalogProfile(string designation, string family, ProfileShape shape,
        IReadOnlyDictionary<string, double> dimensions, string? alias, double slope, double lipAngle = 90, double flangeGauge = 0,
        Fabrication? fabrication = null, ProfileMaterial? material = null, TimberClass? timberClass = null)
    {
        _fabrication = fabrication;
        _material = material;
        TimberClass = timberClass;
        Designation = designation;
        Family = family;
        Shape = shape;
        Dimensions = dimensions;
        Alias = alias;
        _slope = slope;
        _lipAngle = lipAngle;
        _flangeGauge = flangeGauge;
    }

    /// <summary>Designação do catálogo. Ex.: "W 310 x 38,7", "L 50,80 x 6,35", "Tubo 100 x 50 x 2,00".</summary>
    public string Designation { get; }

    /// <summary>Família dentro do catálogo. Ex.: "W", "HP", "Tubo redondo".</summary>
    public string Family { get; }

    public ProfileShape Shape { get; }

    /// <summary>Cotas em milímetros, pelo nome usado no arquivo de dados (d, bf, tw, tf, r, b, t...).</summary>
    public IReadOnlyDictionary<string, double> Dimensions { get; }

    /// <summary>Designação alternativa, em geral em polegadas. Ex.: "W 12 x 26", "2\" x 1/4\"".</summary>
    public string? Alias { get; }

    /// <summary>
    /// Chaves de busca da designação e da designação em polegadas (<see cref="ProfileCatalog.Key"/>), guardadas para a
    /// busca a cada tecla não refazer a normalização de milhares de perfis.
    /// </summary>
    public (string Designation, string? Alias) SearchKeys => _searchKeys ??= (ProfileCatalog.Key(Designation), Alias is null ? null : ProfileCatalog.Key(Alias));

    private (string, string?)? _searchKeys;

    public string Name => Designation;

    /// <summary>Seção paramétrica montada com as cotas do perfil, em metros.</summary>
    public ISectionShape Section => _section ??= Build();

    /// <summary>Propriedades calculadas a partir das cotas, em metros.</summary>
    public SectionProperties Properties => Section.Properties;

    /// <summary>Massa linear calculada, em kg/m: área vezes a massa específica (<see cref="Density"/>).</summary>
    public double MassPerMeter => Properties.Area * Density;

    /// <summary>
    /// Material do perfil: o campo <c>material</c> da família ou, sem ele, o da fabricação (alumínio, concreto, madeira;
    /// aço nas demais). Os perfis do usuário informam o material.
    /// </summary>
    public ProfileMaterial Material => _material ?? (_fabrication ?? ConcreteSections.Find(Shape)?.Fabrication) switch
    {
        Fabrication.Aluminium => ProfileMaterial.Aluminium,
        Fabrication.Concrete => ProfileMaterial.Concrete,
        Fabrication.Timber => ProfileMaterial.Timber,
        _ => ProfileMaterial.Steel,
    };

    /// <summary>Classe de madeira (D20 a D60) do campo <c>classe</c> da família; nula se não informada.</summary>
    public TimberClass? TimberClass { get; }

    /// <summary>Massa específica usada na massa linear, pelo material (kg/m³); madeira com classe usa a densidade da classe.</summary>
    public double Density => Material switch
    {
        ProfileMaterial.Aluminium => AluminiumDensity,
        ProfileMaterial.Concrete => ReinforcedConcreteDensity,
        ProfileMaterial.Timber => TimberClass?.Density ?? TimberDensity,
        _ => SteelDensity,
    };

    /// <summary>Cota em milímetros pelo nome.</summary>
    public double this[string dimension] =>
        Dimensions.TryGetValue(dimension, out var v)
            ? v
            : throw new KeyNotFoundException($"O perfil {Designation} não tem a cota \"{dimension}\".");

    private double M(string dimension) => this[dimension] * 1e-3;

    /// <summary>Número de células do caixão: inteiro, não uma cota em milímetros.</summary>
    private int Cells() => this["n"] is var n && n == Math.Round(n) && n >= 1
        ? (int)n
        : throw new ArgumentException($"O número de células precisa ser inteiro e positivo (veio {n}).");

    private double M(string dimension, double fallbackMm) =>
        (Dimensions.TryGetValue(dimension, out var v) ? v : fallbackMm) * 1e-3;

    /// <summary>
    /// Espessura da mesa inclinada no meio do balanço, que é a cota da seção paramétrica. Quando a
    /// norma mede tf a um quarto ou à metade da largura total da mesa (a partir da ponta), o ponto
    /// fica tw/4 ou tw/2 além do meio do balanço e a espessura ali é maior: desconta-se a diferença.
    /// </summary>
    private double MidOutstandThickness() => M("tf") - _slope * M("tw") * _flangeGauge;

    private ISectionShape Build() => Shape switch
    {
        ProfileShape.ParallelFlangeI => new ISection(M("d"), M("bf"), M("tw"), M("tf"), M("r", 0), Designation),
        ProfileShape.MonosymmetricI => Dimensions.ContainsKey("bf")
            ? new MonosymmetricISection(M("d"), M("bf"), M("tfs"), M("bf"), M("tfi"), M("tw"), Designation)
            : new MonosymmetricISection(M("d"), M("bfs"), M("tfs"), M("bfi"), M("tfi"), M("tw"), Designation),
        ProfileShape.TaperedFlangeI => new TaperedISection(M("d"), M("bf"), M("tw"), MidOutstandThickness(), _slope, M("r1", 0), M("r2", 0), Designation),
        ProfileShape.TaperedFlangeChannel => new TaperedChannelSection(M("d"), M("bf"), M("tw"), MidOutstandThickness(), _slope, M("r1", 0), M("r2", 0), Designation),
        ProfileShape.Tee => new TeeSection(M("d"), M("bf"), M("tw"), M("tf"), Designation),
        ProfileShape.Rail => new RailSection(M("h"), M("b"), M("c"), M("tw"), M("hc"), M("hp"), this["i"],
            M("rc", 0), M("rp", 0), M("rb", 0), M("ra", 0), M("ya", 0), M("rt", 0), Designation,
            Dimensions.TryGetValue("ib", out var ib) ? ib : 0, M("rt2", 0), M("bt", 0)),
        ProfileShape.Angle => Dimensions.ContainsKey("a")
            ? new AngleSection(M("a"), M("b"), M("t"), M("r1", 0), M("r2", 0), Designation)
            : new AngleSection(M("b"), M("b"), M("t"), M("r1", 0), M("r2", 0), Designation),
        ProfileShape.RoundBar => new CircleSection(M("d"), Designation),
        ProfileShape.FlatBar => new RectangleSection(M("t"), M("b"), Designation), // largura na vertical
        ProfileShape.CircularTube => new CircularTubeSection(M("d"), M("t"), Designation),
        ProfileShape.RectangularTube => new RectangularTubeSection(M("b"), M("h"), M("t"), M("r", 0), Designation),
        ProfileShape.ColdFormedChannel => new ColdFormedChannelSection(M("bw"), M("bf"), M("t"), M("ri"), Designation),
        ProfileShape.ColdFormedLippedChannel => new ColdFormedLippedChannelSection(M("bw"), M("bf"), M("D"), M("t"), M("ri"), Designation),
        ProfileShape.ColdFormedAngle => new ColdFormedAngleSection(M("a"), M("b"), M("t"), M("ri"), Designation),
        ProfileShape.ColdFormedLippedZ => Dimensions.ContainsKey("bf")
            ? new ColdFormedLippedZSection(M("bw"), M("bf"), M("D"), M("t"), M("ri"), _lipAngle, Designation)
            : new ColdFormedLippedZSection(M("bw"), M("bfs"), M("bfi"), M("Ds"), M("Di"), M("t"), M("ri"), _lipAngle, Designation),
        ProfileShape.ColdFormedHat => new ColdFormedHatSection(M("bw"), M("bf"), M("D"), M("t"), M("ri"), Designation),
        ProfileShape.ColdFormedZ => Dimensions.ContainsKey("bf")
            ? new ColdFormedZSection(M("bw"), M("bf"), M("t"), M("ri"), Designation)
            : new ColdFormedZSection(M("bw"), M("bfs"), M("bfi"), M("t"), M("ri"), Designation),
        ProfileShape.ColdFormedLippedAngle => new ColdFormedLippedAngleSection(M("a"), M("b"), M("D"), M("t"), M("ri"), Designation),
        ProfileShape.ColdFormedTrapezoidalHat => new ColdFormedTrapezoidalHatSection(M("h"), M("bt"), M("bb"), M("bf"), M("t"), M("ri"), M("D", 0), Designation),
        ProfileShape.ConcreteRectangle => new RectangleSection(M("b"), M("h"), Designation),
        ProfileShape.ConcreteCircle => new CircleSection(M("d"), Designation),
        ProfileShape.ConcreteTee => FlangedConcreteSection.Tee(M("h"), M("bw"), M("bf"), M("hf"), Designation),
        ProfileShape.ConcreteL => FlangedConcreteSection.L(M("h"), M("bw"), M("bf"), M("hf"), Designation),
        ProfileShape.ConcreteU => FlangedConcreteSection.U(M("h"), M("bw"), M("bf"), M("hf"), Designation),
        ProfileShape.ConcreteI => FlangedConcreteSection.I(M("h"), M("bw"), M("bfs"), M("hfs"), M("bfi"), M("hfi"), Designation),
        ProfileShape.ConcreteHollowRectangle => new RectangularTubeSection(M("b"), M("h"), M("t"), name: Designation),
        ProfileShape.ConcreteCellularBox => new CellularBoxSection(M("b"), M("h"), M("ts"), M("ti"), M("tw"), Cells(), Designation),
        ProfileShape.ConcreteHollowCircle => new CircularTubeSection(M("d"), M("t"), Designation),
        ProfileShape.TimberRectangle => new RectangleSection(M("b"), M("h"), Designation),
        ProfileShape.TimberCircle => new CircleSection(M("d"), Designation),
        _ => throw new InvalidOperationException($"Formato de perfil sem seção associada: {Shape}."),
    };

    public override string ToString() => Designation;
}

/// <summary>Família de perfis de um catálogo: mesmo formato e mesmas cotas.</summary>
public sealed class ProfileFamily
{
    internal ProfileFamily(string name, string description, ProfileShape shape, Fabrication fabrication, string standard, string? note,
        IReadOnlyList<string> dimensionNames, IReadOnlyList<CatalogProfile> profiles)
    {
        Name = name;
        Description = description;
        Shape = shape;
        Fabrication = fabrication;
        Standard = standard;
        Note = note;
        DimensionNames = dimensionNames;
        Profiles = profiles;
    }

    public string Name { get; }
    public string Description { get; }
    public ProfileShape Shape { get; }

    /// <summary>Processo de fabricação: o primeiro nível da biblioteca de perfis.</summary>
    public Fabrication Fabrication { get; }

    /// <summary>Norma de dimensões citada pelo catálogo.</summary>
    public string Standard { get; }

    /// <summary>Observação sobre as cotas (por exemplo, raios adotados que o catálogo não informa).</summary>
    public string? Note { get; }

    /// <summary>Nomes das cotas, na ordem do arquivo de dados.</summary>
    public IReadOnlyList<string> DimensionNames { get; }

    public IReadOnlyList<CatalogProfile> Profiles { get; }

    public override string ToString() => Name;
}
