using System.ComponentModel;
using Reacao.Core.Model;
using Reacao.Editor.Assistant;
using Reacao.Editor.Catalog;
using Reacao.Editor.Document;
using Reacao.Editor.Editing;
using ModelContextProtocol.Server;

namespace Reacao.Mcp.Tools;

/// <summary>
/// Biblioteca de cargas da NBR 6120:2019 e conferência das cargas lançadas (ADR 0297), as mesmas de Cargas &gt; Biblioteca e
/// Conferir cargas. Só leem: lançar é a operação carga_biblioteca do reacao_propor.
/// </summary>
[McpServerToolType]
public sealed class LoadTools
{
    [McpServerTool(Name = "reacao_biblioteca_cargas", ReadOnly = true, Idempotent = true)]
    [Description("Itens da biblioteca de cargas da NBR 6120:2019 (uso, paredes, pisos, telhados, forros, enchimentos, materiais, armazenagem, tubos), com identificador, valor, unidade, natureza e tabela. busca: palavras do nome ou do grupo (todas precisam aparecer, sem acento); familia: uso, paredes, pisos, telhados, forros, enchimentos, materiais, armazenagem, tubos. O identificador vai no item do carga_biblioteca.")]
    public static LoadLibraryReport Library(
        [Description("Palavras do nome ou do grupo, como \"escritorio\", \"bloco ceramico\" ou \"telha fibrocimento\"")] string? busca = null,
        [Description("Família: uso, paredes, pisos, telhados, forros, enchimentos, materiais, armazenagem ou tubos")] string? familia = null,
        [Description("Quantos itens devolver (padrão 30)")] int limite = 30)
    {
        LoadFamily? family = null;
        if (!string.IsNullOrWhiteSpace(familia))
        {
            family = Families.TryGetValue(ProposalNames.Plain(familia), out var f) ? f
                : throw new ArgumentException($"Família \"{familia}\" desconhecida. Use: {string.Join(", ", Families.Keys)}.");
        }

        var words = ProposalNames.Plain(busca ?? "").Split(' ', StringSplitOptions.RemoveEmptyEntries);
        var found = LoadLibrary.Nbr.Where(i => family is null || i.Family == family)
            .Where(i => words.All(w => ProposalNames.Plain($"{i.Group} {i.Name}").Contains(w, StringComparison.Ordinal))).ToList();
        return new LoadLibraryReport(found.Count, [.. found.Take(Math.Max(1, limite)).Select(i => new LoadLibraryItem(i.Id,
            Families.First(f => f.Value == i.Family).Key, i.Group, i.Name, i.Value, i.Unit, i.Variable ? "variável" : "permanente",
            i.LineByDefault ? "em linha (barras)" : "por área (lajes e panos)", i.NeedsFactor(i.LineByDefault) ? (i.Unit == "kN/m³" ? "espessura (m)" : "altura (m)") : null,
            i.Note, i.Reference))]);
    }

    [McpServerTool(Name = "reacao_conferir_cargas", ReadOnly = true, Idempotent = true)]
    [Description("Conferência das cargas lançadas, como Cargas > Conferir cargas: cada linha junta as lajes, panos ou vigas com o mesmo conjunto de cargas, com o item da biblioteca de cada uma (ou \"digitada\"), o valor, a área ou comprimento e a resultante. Diz as lajes e panos sem carga, as cargas digitadas sem item e as que mudaram do valor da tabela. natureza: permanente (padrão) ou variavel; vento e sismo se conferem um caso por vez, pelo nome em caso (pressão normal de cada pano). Peso próprio e imperfeições ficam de fora.")]
    public static LoadAuditReport Audit(
        [Description(ReadTools.PathHelp)] string? path = null,
        [Description("permanente (padrão) ou variavel")] string? natureza = null,
        [Description("Nome de um caso de vento ou de sismo, conferido sozinho (no lugar da natureza)")] string? caso = null)
    {
        var (document, source) = ReadTools.Open(path);
        if (!string.IsNullOrWhiteSpace(caso))
        {
            var single = LoadAudit.SingleCases(document);
            var one = single.FirstOrDefault(c => string.Equals(c.Name, caso.Trim(), StringComparison.OrdinalIgnoreCase))
                ?? throw new ArgumentException($"\"{caso}\" não é caso de vento ou de sismo com cargas. Casos: {string.Join(", ", single.Select(c => c.Name).DefaultIfEmpty("nenhum"))}.");
            return Report(source, [one], LoadAudit.Of(document, [one.Key], missing: false));
        }

        var nature = ProposalNames.Plain(natureza ?? "permanente") switch
        {
            "permanente" or "" => LoadNature.Permanent,
            "variavel" or "sobrecarga" or "uso" => LoadNature.Variable,
            _ => throw new ArgumentException($"Natureza \"{natureza}\" desconhecida: use permanente ou variavel."),
        };
        var cases = LoadAudit.CasesOf(document, nature);
        return Report(source, cases, LoadAudit.Of(document, [.. cases.Select(c => c.Key)], missing: true));
    }

    private static LoadAuditReport Report(string source, IReadOnlyList<LoadCaseEntry> cases, IReadOnlyList<LoadAuditRow> rows) =>
        new(source, [.. cases.Select(c => c.Name)], [.. rows.Select(r => new LoadAuditLine(
            Kinds[r.Kind], r.Count, Math.Round(r.Amount, 2), r.Kind is LoadAuditKind.Area or LoadAuditKind.Pressure ? "m²" : r.Kind is LoadAuditKind.Line ? "m" : "",
            Math.Round(r.Total, 1),
            [.. r.Parts.Select(p => new LoadAuditPartInfo(p.Source?.Name ?? "digitada", p.Source?.Item, Math.Round(p.Min, 3), Math.Round(p.Max, 3), p.Case))],
            r.Untagged, r.Changed, [.. r.Elements.Members], [.. r.Elements.Plates], [.. r.Elements.Panels]))]);

    private static readonly Dictionary<string, LoadFamily> Families = new()
    {
        ["uso"] = LoadFamily.Use,
        ["paredes"] = LoadFamily.Walls,
        ["pisos"] = LoadFamily.Floors,
        ["telhados"] = LoadFamily.Roofs,
        ["forros"] = LoadFamily.Ceilings,
        ["enchimentos"] = LoadFamily.Fills,
        ["materiais"] = LoadFamily.Materials,
        ["armazenagem"] = LoadFamily.Stored,
        ["tubos"] = LoadFamily.Pipes,
        ["usuario"] = LoadFamily.Custom,
    };

    internal static readonly Dictionary<LoadAuditKind, string> Kinds = new()
    {
        [LoadAuditKind.Area] = "por área",
        [LoadAuditKind.Line] = "em linha",
        [LoadAuditKind.Stair] = "escada",
        [LoadAuditKind.Missing] = "sem carga",
        [LoadAuditKind.Other] = "outras (nodais, concentradas, momentos)",
        [LoadAuditKind.Pressure] = "pressão normal no pano (vento)",
    };
}

/// <summary>Itens achados (<paramref name="Total"/>) e os primeiros até o limite.</summary>
public sealed record LoadLibraryReport(int Total, IReadOnlyList<LoadLibraryItem> Itens);

/// <param name="Fator">Medida que o carga_biblioteca pede além da tabela, ou nulo.</param>
public sealed record LoadLibraryItem(string Id, string Familia, string Grupo, string Nome, double Valor, string Unidade, string Natureza,
    string Lancamento, string? Fator, string? Nota, string Tabela);

public sealed record LoadAuditReport(string Arquivo, IReadOnlyList<string> Casos, IReadOnlyList<LoadAuditLine> Linhas);

/// <param name="Digitada">Alguma carga da linha foi digitada, sem item da biblioteca.</param>
/// <param name="DiferenteDaTabela">Alguma carga tem valor diferente do que o item dá.</param>
public sealed record LoadAuditLine(string Tipo, int Elementos, double Quantidade, string Unidade, double ResultanteKn,
    IReadOnlyList<LoadAuditPartInfo> Cargas, bool Digitada, bool DiferenteDaTabela, IReadOnlyList<int> Barras, IReadOnlyList<int> Lajes, IReadOnlyList<int> Panos);

/// <param name="Min">Menor valor, positivo para baixo (kN/m² por área, kN/m em linha; no vento, positivo no eixo z local do pano).</param>
public sealed record LoadAuditPartInfo(string Item, string? Id, double Min, double Max, string Caso);
