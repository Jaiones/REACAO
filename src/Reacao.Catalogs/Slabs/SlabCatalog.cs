using System.Reflection;
using System.Text.Json;
using System.Text.Json.Serialization;

namespace Reacao.Catalogs.Slabs;

/// <summary>Armação treliçada de laje (banzo superior, diagonais e dois banzos inferiores). Cotas em mm, massa em kg/m.</summary>
/// <param name="Mass">Massa linear informada pelo fabricante: o passo das diagonais e a largura da base não vêm no catálogo.</param>
public sealed record LatticeGirder(
    [property: JsonPropertyName("designacao")] string Designation,
    [property: JsonPropertyName("altura")] double Height,
    [property: JsonPropertyName("banzoSuperior")] double TopChord,
    [property: JsonPropertyName("diagonal")] double Diagonal,
    [property: JsonPropertyName("banzoInferior")] double BottomChord,
    [property: JsonPropertyName("massa")] double Mass,
    [property: JsonPropertyName("fabricante")] string Manufacturer,
    [property: JsonPropertyName("fonte")] string Source)
{
    /// <summary>Área de aço dos dois banzos inferiores, em m² (armadura de tração da vigota).</summary>
    public double BottomChordArea => 2 * Math.PI * Math.Pow(BottomChord * 1e-3, 2) / 4;

    /// <summary>Área de aço do banzo superior, em m².</summary>
    public double TopChordArea => Math.PI * Math.Pow(TopChord * 1e-3, 2) / 4;
}

/// <summary>Vigota pré-moldada de concreto armado (trilho): base, altura da sapata e armadura. Cotas em mm.</summary>
public sealed record PrecastJoist(
    [property: JsonPropertyName("designacao")] string Designation,
    [property: JsonPropertyName("largura")] double Width,
    [property: JsonPropertyName("altura")] double Height,
    [property: JsonPropertyName("barras")] int Bars,
    [property: JsonPropertyName("diametro")] double BarDiameter,
    [property: JsonPropertyName("fabricante")] string Manufacturer,
    [property: JsonPropertyName("fonte")] string Source);

/// <summary>Bloco de enchimento (EPS ou cerâmico) da laje treliçada ou de vigota. Cotas em mm.</summary>
public sealed record FillerBlock(
    [property: JsonPropertyName("designacao")] string Designation,
    [property: JsonPropertyName("material")] string Material,
    [property: JsonPropertyName("altura")] double Height,
    [property: JsonPropertyName("largura")] double Width,
    [property: JsonPropertyName("comprimento")] double Length,
    [property: JsonPropertyName("fabricante")] string Manufacturer,
    [property: JsonPropertyName("fonte")] string Source);

/// <summary>
/// Fôrma (cubeta) de laje nervurada. Alturas em mm. Entre-eixo, largura da nervura e consumo de concreto ficam nulos
/// quando o fabricante não os publica fora do catálogo próprio.
/// </summary>
public sealed record RibForm(
    [property: JsonPropertyName("designacao")] string Designation,
    [property: JsonPropertyName("bidirecional")] bool Bidirectional,
    [property: JsonPropertyName("alturas")] IReadOnlyList<double> Heights,
    [property: JsonPropertyName("fabricante")] string Manufacturer,
    [property: JsonPropertyName("fonte")] string Source,
    [property: JsonPropertyName("entreEixo")] double? RibSpacing = null,
    [property: JsonPropertyName("larguraNervura")] double? RibWidth = null);

/// <summary>Painel de laje alveolar. Altura e largura em mm, peso próprio sem capa em kN/m², inércia em cm⁴/m (se publicada).</summary>
public sealed record HollowCorePanel(
    [property: JsonPropertyName("designacao")] string Designation,
    [property: JsonPropertyName("altura")] double Height,
    [property: JsonPropertyName("largura")] double Width,
    [property: JsonPropertyName("pesoProprio")] double SelfWeight,
    [property: JsonPropertyName("fabricante")] string Manufacturer,
    [property: JsonPropertyName("fonte")] string Source,
    [property: JsonPropertyName("inercia")] double? Inertia = null);

/// <summary>Fôrma de aço incorporada (steel deck). Altura da nervura e largura útil em mm, espessuras da chapa em mm.</summary>
public sealed record SteelDeck(
    [property: JsonPropertyName("designacao")] string Designation,
    [property: JsonPropertyName("alturaNervura")] double RibHeight,
    [property: JsonPropertyName("larguraUtil")] double CoverWidth,
    [property: JsonPropertyName("espessuras")] IReadOnlyList<double> Thicknesses,
    [property: JsonPropertyName("fabricante")] string Manufacturer,
    [property: JsonPropertyName("fonte")] string Source);

/// <summary>
/// Catálogo de componentes de laje (ADR 0132): treliças, vigotas, enchimentos, cubetas, painéis alveolares e steel deck.
/// O <c>slabSystem</c> do arquivo guarda só a designação; <see cref="Find"/> devolve o item.
/// </summary>
public sealed class SlabCatalog
{
    [JsonPropertyName("trelicas")] public IReadOnlyList<LatticeGirder> LatticeGirders { get; init; } = [];
    [JsonPropertyName("vigotas")] public IReadOnlyList<PrecastJoist> PrecastJoists { get; init; } = [];
    [JsonPropertyName("enchimentos")] public IReadOnlyList<FillerBlock> FillerBlocks { get; init; } = [];
    [JsonPropertyName("cubetas")] public IReadOnlyList<RibForm> RibForms { get; init; } = [];
    [JsonPropertyName("alveolares")] public IReadOnlyList<HollowCorePanel> HollowCorePanels { get; init; } = [];
    [JsonPropertyName("steelDeck")] public IReadOnlyList<SteelDeck> SteelDecks { get; init; } = [];

    private static readonly Lazy<SlabCatalog> EmbeddedLazy = new(() =>
    {
        using var s = Assembly.GetExecutingAssembly().GetManifestResourceStream("Reacao.Catalogs.Data.lajes.json")
            ?? throw new InvalidOperationException("Recurso embutido não encontrado: lajes.json.");
        return Load(s);
    });

    /// <summary>Catálogo embutido (<c>Data/lajes.json</c>).</summary>
    public static SlabCatalog Embedded => EmbeddedLazy.Value;

    /// <summary>Lê um catálogo de lajes em JSON (mesmo formato do embutido; <c>docs/catalogos.md</c>), com as cotas validadas.</summary>
    public static SlabCatalog Load(Stream json)
    {
        var c = Read<SlabCatalog>(json) ?? throw new InvalidDataException("Catálogo de lajes vazio.");
        foreach (var t in c.LatticeGirders) Positive(t.Designation, t.Height, t.TopChord, t.Diagonal, t.BottomChord, t.Mass);
        foreach (var v in c.PrecastJoists) Positive(v.Designation, v.Width, v.Height, v.Bars, v.BarDiameter);
        foreach (var b in c.FillerBlocks)
        {
            Positive(b.Designation, b.Height, b.Width, b.Length);
            if (b.Material is not ("EPS" or "ceramico" or "concreto"))
                throw new InvalidDataException($"{b.Designation}: material de enchimento desconhecido \"{b.Material}\" (EPS, ceramico ou concreto).");
        }
        foreach (var f in c.RibForms) Positive(f.Designation, [.. f.Heights, f.RibSpacing ?? 1, f.RibWidth ?? 1, f.Heights.Count]);
        foreach (var p in c.HollowCorePanels) Positive(p.Designation, p.Height, p.Width, p.SelfWeight, p.Inertia ?? 1);
        foreach (var d in c.SteelDecks) Positive(d.Designation, [d.RibHeight, d.CoverWidth, .. d.Thicknesses, d.Thicknesses.Count]);
        var repeated = c.Designations.GroupBy(x => x, StringComparer.OrdinalIgnoreCase).FirstOrDefault(g => g.Count() > 1);
        if (repeated is not null)
            throw new InvalidDataException($"Designação repetida no catálogo de lajes: \"{repeated.Key}\".");
        return c;
    }

    /// <summary>Todas as designações do catálogo.</summary>
    public IEnumerable<string> Designations =>
        LatticeGirders.Select(x => x.Designation).Concat(PrecastJoists.Select(x => x.Designation))
            .Concat(FillerBlocks.Select(x => x.Designation)).Concat(RibForms.Select(x => x.Designation))
            .Concat(HollowCorePanels.Select(x => x.Designation)).Concat(SteelDecks.Select(x => x.Designation));

    /// <summary>Item pela designação (treliça, vigota, enchimento, cubeta, painel ou chapa); nulo se não existe.</summary>
    public object? Find(string designation)
    {
        bool Is(string d) => string.Equals(d, designation.Trim(), StringComparison.OrdinalIgnoreCase);
        return (object?)LatticeGirders.FirstOrDefault(x => Is(x.Designation)) ?? PrecastJoists.FirstOrDefault(x => Is(x.Designation))
            ?? (object?)FillerBlocks.FirstOrDefault(x => Is(x.Designation)) ?? RibForms.FirstOrDefault(x => Is(x.Designation))
            ?? (object?)HollowCorePanels.FirstOrDefault(x => Is(x.Designation)) ?? SteelDecks.FirstOrDefault(x => Is(x.Designation));
    }

    internal static T? Read<T>(Stream json)
    {
        try
        {
            return JsonSerializer.Deserialize<T>(json, Options);
        }
        catch (JsonException e)
        {
            throw new InvalidDataException($"JSON inválido: {e.Message}", e);
        }
    }

    private static readonly JsonSerializerOptions Options = new()
    {
        ReadCommentHandling = JsonCommentHandling.Skip,
        UnmappedMemberHandling = JsonUnmappedMemberHandling.Skip,
        RespectRequiredConstructorParameters = true,
    };

    private static void Positive(string designation, params double[] values)
    {
        if (string.IsNullOrWhiteSpace(designation))
            throw new InvalidDataException("Item do catálogo de lajes sem designação.");
        if (values.Any(v => !(v > 0) || !double.IsFinite(v)))
            throw new InvalidDataException($"{designation}: cotas e valores precisam ser positivos.");
    }
}

/// <summary>
/// Tabela de capacidade do fabricante (vigota protendida, alveolar, steel deck), que o usuário cadastra ou importa:
/// para cada vão, o valor admissível (sobrecarga em kN/m² ou momento resistente em kN·m/m). O Reação não traz essas
/// tabelas, que são dados do fabricante.
/// </summary>
public sealed record CapacityTable(
    [property: JsonPropertyName("item")] string Item,
    [property: JsonPropertyName("grandeza")] string Quantity,
    [property: JsonPropertyName("vaos")] IReadOnlyList<double> Spans,
    [property: JsonPropertyName("valores")] IReadOnlyList<double> Values,
    [property: JsonPropertyName("fonte")] string Source,
    [property: JsonPropertyName("condicao")] string? Condition = null)
{
    /// <summary>Grandezas aceitas: sobrecarga admissível (kN/m²) ou momento resistente (kN·m/m).</summary>
    public static readonly IReadOnlyList<string> Quantities = ["sobrecarga", "momento"];

    /// <summary>Lê uma tabela em JSON (<c>docs/catalogos.md</c>) e confere vãos crescentes e valores positivos.</summary>
    public static CapacityTable Load(Stream json)
    {
        var t = SlabCatalog.Read<CapacityTable>(json) ?? throw new InvalidDataException("Tabela de capacidade vazia.");
        if (!Quantities.Contains(t.Quantity))
            throw new InvalidDataException($"Grandeza \"{t.Quantity}\" desconhecida (sobrecarga ou momento).");
        if (t.Spans.Count < 1 || t.Spans.Count != t.Values.Count)
            throw new InvalidDataException("A tabela precisa de um valor para cada vão.");
        for (var i = 0; i < t.Spans.Count; i++)
            if (!(t.Spans[i] > 0) || !(t.Values[i] >= 0) || (i > 0 && !(t.Spans[i] > t.Spans[i - 1])))
                throw new InvalidDataException("Vãos positivos e crescentes, valores não negativos.");
        return t;
    }

    /// <summary>
    /// Valor para o vão (m), interpolado linearmente entre as linhas da tabela; nulo fora da faixa tabelada (o
    /// fabricante não garante extrapolação).
    /// </summary>
    public double? At(double span)
    {
        if (span < Spans[0] - 1e-9 || span > Spans[^1] + 1e-9) return null;
        for (var i = 1; i < Spans.Count; i++)
            if (span <= Spans[i])
                return Values[i - 1] + (span - Spans[i - 1]) / (Spans[i] - Spans[i - 1]) * (Values[i] - Values[i - 1]);
        return Values[^1];
    }
}
