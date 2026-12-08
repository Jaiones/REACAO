using System.Globalization;
using System.Text.Json;

namespace Reacao.Codes.Trail;

/// <summary>
/// Referência a livro ou texto técnico (ADR 0019, item 5): a obra vem do cadastro único
/// (<see cref="Bibliography"/>), e o passo diz onde nela está a conta.
/// </summary>
/// <param name="Id">Identificador da obra no cadastro (por exemplo, <c>pfeil-2009</c>).</param>
/// <param name="Where">Capítulo, item, página, exemplo ou equação.</param>
public sealed record BookReference(string Id, string? Where = null)
{
    /// <summary>Obra no cadastro, ou nula quando o identificador não existe.</summary>
    public BibliographyEntry? Entry => Bibliography.Find(Id);

    /// <summary>Por exemplo: <c>PFEIL, W.; PFEIL, M. Estruturas de aço…, 8. ed., 2009, Tabela A6.5</c>.</summary>
    public override string ToString() =>
        string.Join(", ", new[] { Entry?.ToString() ?? Id, Where }.Where(p => !string.IsNullOrEmpty(p)));
}

/// <summary>Símbolo usado num passo: nome, valor, unidade, significado e de onde vem.</summary>
/// <param name="Name">Nome na notação própria (por exemplo, <c>A_g</c>).</param>
/// <param name="Value">Valor usado.</param>
/// <param name="Unit">Unidade (por exemplo, <c>kN</c>, <c>m²</c>); vazia quando adimensional.</param>
/// <param name="Meaning">O que é, em palavras próprias.</param>
/// <param name="Source">De onde vem: passo que o calculou (pelo identificador), dado do modelo ou coeficiente da norma.</param>
public sealed record TrailSymbol(string Name, double Value, string Unit, string Meaning, string? Source = null);

/// <summary>Conclusão de uma verificação: atende ou não, e o aproveitamento (solicitante/resistente).</summary>
public sealed record TrailVerdict(bool Ok, double Utilization);

/// <summary>
/// Passo da trilha de cálculo (ADR 0019): fórmula em notação própria, valores substituídos, resultado e as origens.
/// Os passos formam uma árvore; uma verificação tem subpassos. A trilha é dado: não sabe se vira tela, HTML ou PDF.
/// Nenhum texto de norma ou livro é copiado; fórmula e comentário são redação própria.
/// </summary>
public sealed class CalcStep
{
    /// <summary>Identificador estável (por exemplo, <c>nbr8800.compressao.chi</c>).</summary>
    public required string Id { get; init; }

    /// <summary>Título curto.</summary>
    public required string Title { get; set; }

    /// <summary>Fórmula simbólica, em notação própria (vazia para passos que só agrupam).</summary>
    public string Formula { get; set; } = string.Empty;

    /// <summary>Símbolos da fórmula com os valores usados.</summary>
    public IReadOnlyList<TrailSymbol> Symbols { get; set; } = Array.Empty<TrailSymbol>();

    /// <summary>Resultado (NaN para passos que só agrupam).</summary>
    public double Value { get; set; } = double.NaN;

    /// <summary>Unidade do resultado.</summary>
    public string Unit { get; set; } = string.Empty;

    /// <summary>Item da norma.</summary>
    public NormReference? Norm { get; set; }

    /// <summary>Livros e textos técnicos.</summary>
    public IReadOnlyList<BookReference> Books { get; init; } = Array.Empty<BookReference>();

    /// <summary>Comentário didático opcional, com palavras próprias.</summary>
    public string? Comment { get; set; }

    /// <summary>Conclusão, quando o passo é uma verificação.</summary>
    public TrailVerdict? Verdict { get; set; }

    /// <summary>Subpassos.</summary>
    public List<CalcStep> Steps { get; } = new();

    /// <summary>Acrescenta um subpasso e o devolve.</summary>
    public CalcStep Add(CalcStep step)
    {
        Steps.Add(step);
        return step;
    }

    /// <summary>Primeiro passo da árvore com o identificador dado (o próprio ou um descendente).</summary>
    public CalcStep? Find(string id) =>
        Id == id ? this : Steps.Select(s => s.Find(id)).FirstOrDefault(s => s is not null);

    /// <summary>Todos os passos da árvore, em profundidade.</summary>
    public IEnumerable<CalcStep> All() => Steps.SelectMany(s => s.All()).Prepend(this);

    /// <summary>Texto simples da árvore, um passo por linha, para teste e depuração.</summary>
    public string ToText(int depth = 0)
    {
        var pad = new string(' ', 2 * depth);
        var value = double.IsNaN(Value) ? string.Empty : $" = {Value.ToString("G6", CultureInfo.InvariantCulture)} {Unit}".TrimEnd();
        var verdict = Verdict is { } v ? $" [{(v.Ok ? "atende" : "NÃO ATENDE")}, {v.Utilization:0.000}]" : string.Empty;
        var line = $"{pad}{Title}{(Formula.Length > 0 ? ": " + Formula : string.Empty)}{value}{verdict}";
        return string.Join("\n", Steps.Select(s => s.ToText(depth + 1)).Prepend(line));
    }
}

/// <summary>Obra do cadastro único de bibliografia (ADR 0019, item 5).</summary>
public sealed record BibliographyEntry(string Id, string Authors, string Title, string? Edition, string? Publisher, int Year, string? Url = null)
{
    /// <summary>Forma curta para citação.</summary>
    public override string ToString() =>
        string.Join(", ", new[] { $"{Authors}. {Title}", Edition, Publisher, Year.ToString(CultureInfo.InvariantCulture) }
            .Where(p => !string.IsNullOrEmpty(p)));
}

/// <summary>
/// Cadastro único de bibliografia, legível por máquina (<c>Data/bibliografia.json</c>): cada passo cita a obra pelo
/// identificador, para que a mesma fonte apareça sempre igual.
/// </summary>
public static class Bibliography
{
    private static readonly Lazy<IReadOnlyDictionary<string, BibliographyEntry>> Entries = new(() =>
    {
        using var stream = typeof(Bibliography).Assembly.GetManifestResourceStream("Reacao.Codes.Data.bibliografia.json")
            ?? throw new InvalidOperationException("Cadastro de bibliografia não embutido.");
        var list = JsonSerializer.Deserialize<List<BibliographyEntry>>(stream, new JsonSerializerOptions { PropertyNamingPolicy = JsonNamingPolicy.CamelCase })
            ?? new List<BibliographyEntry>();
        return list.ToDictionary(e => e.Id);
    });

    /// <summary>Todas as obras.</summary>
    public static IEnumerable<BibliographyEntry> All => Entries.Value.Values;

    /// <summary>Obra pelo identificador, ou nula.</summary>
    public static BibliographyEntry? Find(string id) => Entries.Value.GetValueOrDefault(id);
}
