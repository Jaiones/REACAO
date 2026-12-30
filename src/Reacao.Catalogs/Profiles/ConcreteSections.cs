using System.Globalization;
using System.Text.RegularExpressions;

namespace Reacao.Catalogs.Profiles;

/// <summary>Cota de uma seção paramétrica: nome (o mesmo do catálogo JSON, em milímetros) e descrição para a tela.</summary>
public sealed record ParametricDimension(string Name, string Description);

/// <summary>
/// Formato de seção montado pelas cotas, sem série de catálogo: a chave do campo <c>formato</c> do catálogo JSON, o
/// formato do Reação, a fabricação em que aparece na biblioteca e as cotas na ordem da designação.
/// </summary>
public sealed record ParametricShape(string Key, ProfileShape Shape, Fabrication Fabrication, string Label,
    IReadOnlyList<ParametricDimension> Dimensions)
{
    /// <summary>Monta a seção pelas cotas em milímetros (ver <see cref="ConcreteSections.Create"/>).</summary>
    public CatalogProfile Create(IReadOnlyDictionary<string, double> dimensionsMm) => ConcreteSections.Create(Shape, dimensionsMm);
}

/// <summary>
/// Seções paramétricas (ADR 0240): de concreto (retangular, circular, T, L, U, I e as vazadas), perfis soldados fora das
/// tabelas da ABNT NBR 5884:2013 (série PS, item 5.1.4, <c>PS 400 x 200 x 8 x 12,5</c>, e série PSM, item 5.2.2,
/// <c>PSM 400 x 200 x 12,5 x 150 x 9,5 x 8</c>, cotas em milímetros) e de madeira (retangular, <c>Mad 6x16</c>, e roliça,
/// <c>Mad Ø20</c>), montadas pelas cotas, com as
/// propriedades da seção bruta calculadas como as dos perfis de catálogo. Massa linear com o concreto armado
/// (2.500 kg/m³, ABNT NBR 6118:2023, item 8.2.2). Armadura, homogeneização e estádios ficam para a frente de
/// concreto (etapa C1).
/// <para>
/// A designação é gerada pelas cotas, em centímetros, e volta às cotas por <see cref="TryParse"/>: é por ela que o
/// documento guarda a seção e que <see cref="ProfileCatalogs.FindAll"/> encontra a seção para o desenho em perfil
/// real. Formatos: <c>Ret 20x50</c> (b × h), <c>Cir Ø40</c> (d), <c>T 20x60 mesa 80x12</c> (bw × h, mesa bf × hf),
/// <c>L 20x60 mesa 50x12</c>, <c>U 20x220 mesa 220x20</c> e <c>I 20x100 mesas 60x15 40x20</c> (bw × h, mesa superior bfs × hfs, inferior
/// bfi × hfi), <c>Ret 60x120 vazada 15</c> (b × h, parede t) e <c>Cir Ø80 vazada 15</c> (d, parede t).
/// </para>
/// <para>
/// As vazadas usam as seções de tubo, com cantos vivos. A torção do caixão é a de Bredt pela linha média da parede,
/// aproximada para parede grossa; o tubo circular é exato. shortcut: parede de espessura única, trocar por cotas
/// separadas de mesa e alma quando a C1 pedir caixão de ponte.
/// </para>
/// </summary>
public static partial class ConcreteSections
{
    /// <summary>Família dos perfis montados aqui (aparece em <see cref="CatalogProfile.Family"/>).</summary>
    public const string FamilyName = "Concreto (paramétrica)";

    /// <summary>Os formatos, na ordem em que a escolha de seção os mostra.</summary>
    public static IReadOnlyList<ParametricShape> Shapes { get; } =
    [
        new("concreto-retangular", ProfileShape.ConcreteRectangle, Fabrication.Concrete, "Retangular",
            [new("b", "Largura"), new("h", "Altura")]),
        new("concreto-circular", ProfileShape.ConcreteCircle, Fabrication.Concrete, "Circular",
            [new("d", "Diâmetro")]),
        new("concreto-T", ProfileShape.ConcreteTee, Fabrication.Concrete, "T",
            [new("bw", "Largura da alma"), new("h", "Altura total"), new("bf", "Largura da mesa"), new("hf", "Espessura da mesa")]),
        new("concreto-L", ProfileShape.ConcreteL, Fabrication.Concrete, "L",
            [new("bw", "Largura da alma"), new("h", "Altura total"), new("bf", "Largura da mesa, com a alma"), new("hf", "Espessura da mesa")]),
        new("concreto-U", ProfileShape.ConcreteU, Fabrication.Concrete, "U",
            [new("bw", "Largura da alma"), new("h", "Altura total"), new("bf", "Comprimento das mesas, com a alma"), new("hf", "Espessura das mesas")]),
        new("concreto-I", ProfileShape.ConcreteI, Fabrication.Concrete, "I",
            [new("bw", "Largura da alma"), new("h", "Altura total"), new("bfs", "Largura da mesa superior"),
             new("hfs", "Espessura da mesa superior"), new("bfi", "Largura da mesa inferior"), new("hfi", "Espessura da mesa inferior")]),
        new("concreto-retangular-vazada", ProfileShape.ConcreteHollowRectangle, Fabrication.Concrete, "Retangular vazada",
            [new("b", "Largura"), new("h", "Altura"), new("t", "Espessura da parede")]),
        new("concreto-circular-vazada", ProfileShape.ConcreteHollowCircle, Fabrication.Concrete, "Circular vazada",
            [new("d", "Diâmetro externo"), new("t", "Espessura da parede")]),
        new("concreto-caixao", ProfileShape.ConcreteCellularBox, Fabrication.Concrete, "Caixão celular",
            [new("b", "Largura"), new("h", "Altura"), new("ts", "Espessura da laje superior"), new("ti", "Espessura da laje inferior"),
             new("tw", "Espessura das almas"), new("n", "Número de células")]),
        new("soldado-PS", ProfileShape.ParallelFlangeI, Fabrication.Welded, "I soldado (PS)",
            [new("d", "Altura"), new("bf", "Largura das mesas"), new("tw", "Espessura da alma"), new("tf", "Espessura das mesas")]),
        new("soldado-PSM", ProfileShape.MonosymmetricI, Fabrication.Welded, "I soldado monossimétrico (PSM)",
            [new("d", "Altura"), new("bfs", "Largura da mesa superior"), new("tfs", "Espessura da mesa superior"),
             new("bfi", "Largura da mesa inferior"), new("tfi", "Espessura da mesa inferior"), new("tw", "Espessura da alma")]),
        new("madeira-retangular", ProfileShape.TimberRectangle, Fabrication.Timber, "Retangular",
            [new("b", "Largura"), new("h", "Altura")]),
        new("madeira-circular", ProfileShape.TimberCircle, Fabrication.Timber, "Roliça",
            [new("d", "Diâmetro")]),
    ];

    /// <summary>Formato paramétrico do <paramref name="shape"/>, ou nulo se ele só existe em séries de catálogo.</summary>
    public static ParametricShape? Find(ProfileShape shape) => Shapes.FirstOrDefault(s => s.Shape == shape);

    /// <summary>Indica um formato de concreto.</summary>
    public static bool IsConcrete(ProfileShape shape) => Find(shape)?.Fabrication == Fabrication.Concrete;

    /// <summary>
    /// Monta a seção pelas cotas em milímetros. Lança <see cref="ArgumentException"/> quando falta cota, alguma não é
    /// positiva ou a geometria é impossível (mesa mais estreita que a alma, mesas maiores que a altura).
    /// </summary>
    public static CatalogProfile Create(ProfileShape shape, IReadOnlyDictionary<string, double> dimensionsMm)
    {
        ArgumentNullException.ThrowIfNull(dimensionsMm);
        var parametric = Find(shape) ?? throw new ArgumentException($"O formato {shape} não é uma seção de concreto paramétrica.", nameof(shape));
        var dims = new Dictionary<string, double>();
        foreach (var d in parametric.Dimensions)
        {
            if (!dimensionsMm.TryGetValue(d.Name, out var v))
                throw new ArgumentException($"Falta a cota {d.Name} ({d.Description.ToLowerInvariant()}).", nameof(dimensionsMm));
            if (!(v > 0) || !double.IsFinite(v))
                throw new ArgumentException($"A cota {d.Name} precisa ser positiva.", nameof(dimensionsMm));
            dims[d.Name] = v;
        }

        var family = parametric.Fabrication == Fabrication.Concrete ? FamilyName : $"{parametric.Label} (paramétrica)";
        var profile = new CatalogProfile(Designation(shape, dims), family, shape, dims, null, 0);
        _ = profile.Properties; // valida a geometria agora, e não no primeiro uso
        return profile;
    }

    /// <summary>
    /// Seção intermediária de uma mísula: cada cota varia linearmente entre a seção <paramref name="from"/> (fração 0)
    /// e a <paramref name="to"/> (fração 1), do mesmo formato. Dá as seções em pontos da barra para
    /// <c>Member.SectionStations</c> (ADR 00192); o motor interpola as propriedades entre elas, então pontos mais
    /// próximos seguem melhor a inércia, que não varia linearmente com a altura.
    /// </summary>
    public static CatalogProfile Interpolate(CatalogProfile from, CatalogProfile to, double fraction)
    {
        ArgumentNullException.ThrowIfNull(from);
        ArgumentNullException.ThrowIfNull(to);
        if (from.Shape != to.Shape || Find(from.Shape) is null)
            throw new ArgumentException("A mísula liga duas seções paramétricas do mesmo formato.", nameof(to));
        if (!(fraction >= 0 && fraction <= 1))
            throw new ArgumentOutOfRangeException(nameof(fraction), "A fração vai de 0 a 1.");
        return Create(from.Shape, from.Dimensions.ToDictionary(d => d.Key, d => d.Value + fraction * (to.Dimensions[d.Key] - d.Value)));
    }

    /// <summary>
    /// Seções ao longo de uma barra de concreto com mísulas por cota: a seção do vão (<paramref name="span"/>) cresce
    /// em altura, linearmente, até <paramref name="start"/>.Depth a mais na ponta inicial e <paramref name="end"/>.Depth
    /// a mais na final (largura e mesas iguais às do vão). Comprimentos ao longo da barra em metros, alturas em
    /// milímetros, como as cotas. Devolve a seção na posição 0, os pontos de cada mísula (<paramref name="divisions"/>
    /// trechos, porque a inércia não varia linearmente com a altura), a seção do vão onde a mísula acaba e a seção na
    /// posição <paramref name="memberLength"/>: o primeiro vai em <c>Member.Section</c>, o último em
    /// <c>Member.SectionAtEnd</c> e os do meio em <c>Member.SectionStations</c> (ADR 00192).
    /// </summary>
    public static IReadOnlyList<(double Position, CatalogProfile Profile)> HaunchStations(CatalogProfile span, double memberLength,
        (double Length, double Depth) start, (double Length, double Depth) end, int divisions = 4)
    {
        ArgumentNullException.ThrowIfNull(span);
        if (!IsConcrete(span.Shape) || !span.Dimensions.ContainsKey("h"))
            throw new ArgumentException("A mísula por cota vale para as seções de concreto com altura h (retangular, T, L, I e caixão).", nameof(span));
        if (!(memberLength > 0) || divisions < 1)
            throw new ArgumentOutOfRangeException(nameof(memberLength), "Informe o comprimento da barra (positivo) e ao menos um trecho por mísula.");
        foreach (var (l, d) in new[] { start, end })
            if (!(l >= 0 && d >= 0) || l > 0 != d > 0)
                throw new ArgumentException("Cada mísula tem comprimento e altura positivos, ou os dois em zero (sem mísula).");
        if (start.Length + end.Length > memberLength + 1e-9)
            throw new ArgumentException("As duas mísulas juntas não cabem no comprimento da barra.");

        CatalogProfile Deeper(double extra) => extra == 0 ? span
            : Create(span.Shape, span.Dimensions.ToDictionary(k => k.Key, k => k.Key == "h" ? k.Value + extra : k.Value));
        var result = new List<(double, CatalogProfile)>();
        void Add(double x, CatalogProfile p)
        {
            if (result.Count == 0 || x > result[^1].Item1 + 1e-9) result.Add((x, p));
        }
        for (var i = 0; i <= divisions && start.Length > 0; i++)
            Add(start.Length * i / divisions, Deeper(start.Depth * (1 - (double)i / divisions)));
        Add(0, span);
        Add(memberLength - end.Length, span);
        for (var i = 1; i <= divisions && end.Length > 0; i++)
            Add(memberLength - end.Length * (1 - (double)i / divisions), Deeper(end.Depth * i / divisions));
        Add(memberLength, span);
        return result;
    }

    /// <summary>Designação gerada pelas cotas em milímetros, escrita em centímetros (ex.: "T 20x60 mesa 80x12").</summary>
    public static string Designation(ProfileShape shape, IReadOnlyDictionary<string, double> dimensionsMm)
    {
        string C(string k) => (dimensionsMm[k] / 10).ToString("0.##", PtBr);
        string M(string k) => dimensionsMm[k].ToString("0.##", PtBr);
        return shape switch
        {
            ProfileShape.ConcreteRectangle => $"Ret {C("b")}x{C("h")}",
            ProfileShape.ConcreteCircle => $"Cir Ø{C("d")}",
            ProfileShape.ConcreteTee => $"T {C("bw")}x{C("h")} mesa {C("bf")}x{C("hf")}",
            ProfileShape.ConcreteL => $"L {C("bw")}x{C("h")} mesa {C("bf")}x{C("hf")}",
            ProfileShape.ConcreteU => $"U {C("bw")}x{C("h")} mesa {C("bf")}x{C("hf")}",
            ProfileShape.ConcreteI => $"I {C("bw")}x{C("h")} mesas {C("bfs")}x{C("hfs")} {C("bfi")}x{C("hfi")}",
            ProfileShape.ConcreteHollowRectangle => $"Ret {C("b")}x{C("h")} vazada {C("t")}",
            ProfileShape.ConcreteHollowCircle => $"Cir Ø{C("d")} vazada {C("t")}",
            ProfileShape.ConcreteCellularBox => $"Caixão {C("b")}x{C("h")} lajes {C("ts")} {C("ti")} almas {C("tw")} células {dimensionsMm["n"]:0}",
            ProfileShape.ParallelFlangeI => $"PS {M("d")} x {M("bf")} x {M("tw")} x {M("tf")}",
            ProfileShape.MonosymmetricI => $"PSM {M("d")} x {M("bfs")} x {M("tfs")} x {M("bfi")} x {M("tfi")} x {M("tw")}",
            ProfileShape.TimberRectangle => $"Mad {C("b")}x{C("h")}",
            ProfileShape.TimberCircle => $"Mad Ø{C("d")}",
            _ => throw new ArgumentException($"O formato {shape} não é uma seção de concreto paramétrica.", nameof(shape)),
        };
    }

    /// <summary>
    /// Lê uma designação gerada por <see cref="Designation"/> (aceita vírgula ou ponto decimal, "x" ou "×" e espaços
    /// em volta do "x") e monta a seção. Devolve falso se o texto não é de seção de concreto ou se as cotas não formam
    /// uma seção válida.
    /// </summary>
    public static bool TryParse(string? designation, out CatalogProfile? profile)
    {
        profile = string.IsNullOrWhiteSpace(designation) ? null : Parsed.GetOrAdd(designation, Parse);
        return profile is not null;
    }

    // As propriedades da T e da L (torção por elementos finitos) levam até 0,3 s, e a verificação lê a designação a cada barra.
    private static readonly System.Collections.Concurrent.ConcurrentDictionary<string, CatalogProfile?> Parsed = new();

    private static CatalogProfile? Parse(string designation)
    {
        var s = designation.Trim().Replace('×', 'x');
        Dictionary<string, double>? dims = null;
        ProfileShape shape = default;
        Match m;
        if ((m = WeldedPattern().Match(s)).Success)
            (shape, dims) = (ProfileShape.ParallelFlangeI, Mm(m, 0.1, "d", "bf", "tw", "tf"));
        else if ((m = WeldedMonoPattern().Match(s)).Success)
            (shape, dims) = (ProfileShape.MonosymmetricI, Mm(m, 0.1, "d", "bfs", "tfs", "bfi", "tfi", "tw"));
        else if ((m = TimberRectanglePattern().Match(s)).Success)
            (shape, dims) = (ProfileShape.TimberRectangle, Mm(m, "b", "h"));
        else if ((m = TimberCirclePattern().Match(s)).Success)
            (shape, dims) = (ProfileShape.TimberCircle, Mm(m, "d"));
        else if ((m = CellularBoxPattern().Match(s)).Success)
        {
            (shape, dims) = (ProfileShape.ConcreteCellularBox, Mm(m, "b", "h", "ts", "ti", "tw"));
            dims["n"] = int.Parse(m.Groups["n"].Value, CultureInfo.InvariantCulture);
        }
        else if ((m = HollowRectanglePattern().Match(s)).Success)
            (shape, dims) = (ProfileShape.ConcreteHollowRectangle, Mm(m, "b", "h", "t"));
        else if ((m = HollowCirclePattern().Match(s)).Success)
            (shape, dims) = (ProfileShape.ConcreteHollowCircle, Mm(m, "d", "t"));
        else if ((m = RectanglePattern().Match(s)).Success)
            (shape, dims) = (ProfileShape.ConcreteRectangle, Mm(m, "b", "h"));
        else if ((m = CirclePattern().Match(s)).Success)
            (shape, dims) = (ProfileShape.ConcreteCircle, Mm(m, "d"));
        else if ((m = FlangedPattern().Match(s)).Success)
            (shape, dims) = (m.Groups["k"].Value.ToUpperInvariant() switch { "T" => ProfileShape.ConcreteTee, "L" => ProfileShape.ConcreteL, _ => ProfileShape.ConcreteU }, Mm(m, "bw", "h", "bf", "hf"));
        else if ((m = IPattern().Match(s)).Success)
            (shape, dims) = (ProfileShape.ConcreteI, Mm(m, "bw", "h", "bfs", "hfs", "bfi", "hfi"));
        if (dims is null)
            return null;
        try
        {
            return Create(shape, dims);
        }
        catch (ArgumentException)
        {
            return null;
        }
    }

    private static Dictionary<string, double> Mm(Match m, params string[] names) => Mm(m, 1, names);

    /// <summary>Cotas lidas em centímetros (escala 1) ou em milímetros (escala 0,1), devolvidas em milímetros.</summary>
    private static Dictionary<string, double> Mm(Match m, double cmScale, params string[] names) =>
        names.ToDictionary(n => n, n => 10 * cmScale * double.Parse(m.Groups[n].Value.Replace(',', '.'), CultureInfo.InvariantCulture));

    [GeneratedRegex($@"^ps\s+(?<d>{Num})\s*x\s*(?<bf>{Num})\s*x\s*(?<tw>{Num})\s*x\s*(?<tf>{Num})$", RegexOptions.IgnoreCase)]
    private static partial Regex WeldedPattern();

    [GeneratedRegex($@"^psm\s+(?<d>{Num})\s*x\s*(?<bfs>{Num})\s*x\s*(?<tfs>{Num})\s*x\s*(?<bfi>{Num})\s*x\s*(?<tfi>{Num})\s*x\s*(?<tw>{Num})$", RegexOptions.IgnoreCase)]
    private static partial Regex WeldedMonoPattern();

    private static readonly CultureInfo PtBr = CultureInfo.GetCultureInfo("pt-BR");

    private const string Num = @"\d+(?:[.,]\d+)?";

    [GeneratedRegex($@"^ret\s+(?<b>{Num})\s*x\s*(?<h>{Num})$", RegexOptions.IgnoreCase)]
    private static partial Regex RectanglePattern();

    [GeneratedRegex($@"^mad\s+(?<b>{Num})\s*x\s*(?<h>{Num})$", RegexOptions.IgnoreCase)]
    private static partial Regex TimberRectanglePattern();

    [GeneratedRegex($@"^mad\s+[ØøΦφ]\s*(?<d>{Num})$", RegexOptions.IgnoreCase)]
    private static partial Regex TimberCirclePattern();

    [GeneratedRegex($@"^ret\s+(?<b>{Num})\s*x\s*(?<h>{Num})\s+vazada\s+(?<t>{Num})$", RegexOptions.IgnoreCase)]
    private static partial Regex HollowRectanglePattern();

    [GeneratedRegex($@"^caix[ãa]o\s+(?<b>{Num})\s*x\s*(?<h>{Num})\s+lajes\s+(?<ts>{Num})\s+(?<ti>{Num})\s+almas\s+(?<tw>{Num})\s+c[ée]lulas\s+(?<n>\d+)$", RegexOptions.IgnoreCase)]
    private static partial Regex CellularBoxPattern();

    [GeneratedRegex($@"^cir\s+[ØøΦφ]?\s*(?<d>{Num})\s+vazada\s+(?<t>{Num})$", RegexOptions.IgnoreCase)]
    private static partial Regex HollowCirclePattern();

    [GeneratedRegex($@"^cir\s+[ØøΦφ]?\s*(?<d>{Num})$", RegexOptions.IgnoreCase)]
    private static partial Regex CirclePattern();

    [GeneratedRegex($@"^(?<k>[TLU])\s+(?<bw>{Num})\s*x\s*(?<h>{Num})\s+mesa\s+(?<bf>{Num})\s*x\s*(?<hf>{Num})$", RegexOptions.IgnoreCase)]
    private static partial Regex FlangedPattern();

    [GeneratedRegex($@"^I\s+(?<bw>{Num})\s*x\s*(?<h>{Num})\s+mesas\s+(?<bfs>{Num})\s*x\s*(?<hfs>{Num})\s+(?<bfi>{Num})\s*x\s*(?<hfi>{Num})$", RegexOptions.IgnoreCase)]
    private static partial Regex IPattern();
}
