using System.ComponentModel;
using Reacao.Core.Model;
using Reacao.Core.IO;
using Reacao.Editor.Document;
using Reacao.Editor.Results;
using Reacao.Editor.Session;
using ModelContextProtocol.Server;

namespace Reacao.Mcp.Tools;

/// <summary>
/// Ferramentas de leitura do servidor MCP (ADR 0090, PR 1). Abrem um .reacao salvo e devolvem o que ele contém
/// ou o que o solver calcula sobre ele. Nada aqui grava arquivo nem altera o modelo: a abertura usa
/// <see cref="DocumentSession.Open"/>, que só lê, e o cálculo é feito sobre um documento em memória.
/// Todo resultado diz de que arquivo e de qual motor veio.
/// </summary>
[McpServerToolType]
public sealed class ReadTools
{
    [McpServerTool(Name = "reacao_ler_modelo", ReadOnly = true, Idempotent = true)]
    [Description("Resumo do modelo .reacao salvo: contagens de nós, barras, apoios, placas, casos, combinações, níveis e camadas.")]
    public static ModelSummary ReadModel([Description("Caminho absoluto do arquivo .reacao")] string path)
    {
        var (document, source) = Open(path);
        return new ModelSummary(source, document.Space.ToString(), document.Nodes.Count, document.Members.Count,
            document.Supports.Count, document.Shells.Count, document.Solids.Count, document.Plates.Count,
            document.LoadCases.Count, document.Combinations.Count, document.Levels.Count, document.Layers.Count);
    }

    [McpServerTool(Name = "reacao_listar_casos", ReadOnly = true, Idempotent = true)]
    [Description("Casos de carga do modelo .reacao salvo, com natureza, ocorrência, classes γ e ψ da NBR 8681 e a quantidade de cargas.")]
    public static IReadOnlyList<CaseInfo> ListCases([Description("Caminho absoluto do arquivo .reacao")] string path)
    {
        var (document, _) = Open(path);
        return document.LoadCases.Select(c => new CaseInfo(c.Key, c.Name, c.Nature.ToString(), c.Occurrence.ToString(),
            c.GammaClass, c.PsiClass, c.Description, c.Loads.Count)).ToList();
    }

    [McpServerTool(Name = "reacao_listar_combinacoes", ReadOnly = true, Idempotent = true)]
    [Description("Combinações de carga do modelo .reacao salvo, com cada caso e seu fator.")]
    public static IReadOnlyList<CombinationInfo> ListCombinations([Description("Caminho absoluto do arquivo .reacao")] string path)
    {
        var (document, _) = Open(path);
        var names = document.LoadCases.ToDictionary(c => c.Key, c => c.Name);
        return document.Combinations.Select(c => new CombinationInfo(c.Name, c.Kind.ToString(), c.Description,
            c.Terms.Select(t => new CombinationTermInfo(names.GetValueOrDefault(t.CaseKey, $"caso {t.CaseKey}"), t.Factor)).ToList())).ToList();
    }

    [McpServerTool(Name = "reacao_mensagens_verificacao", ReadOnly = true, Idempotent = true)]
    [Description("Mensagens da verificação do modelo salvo (erros, avisos e observações), sem calcular. Cada mensagem aponta os elementos citados.")]
    public static IReadOnlyList<MessageInfo> VerificationMessages([Description("Caminho absoluto do arquivo .reacao")] string path)
    {
        var (document, _) = Open(path);
        var (_, messages, _) = AnalysisRunner.Prepare(document);
        return messages.Select(ToInfo).ToList();
    }

    [McpServerTool(Name = "reacao_resultados", ReadOnly = true, Idempotent = true)]
    [Description("Resultados do cálculo do modelo .reacao salvo, feito pelo solver. Sem estado: a lista de casos, combinações e envoltória com o maior deslocamento de cada um. Com o nome de um estado: deslocamentos e reações de cada nó; para \"Envoltória\", o máximo e o mínimo de cada deslocamento.")]
    public static ResultsReport Results(
        [Description("Caminho absoluto do arquivo .reacao")] string path,
        [Description("Nome de um caso ou combinação, ou \"Envoltória\"; vazio para o resumo de todos")] string? state = null)
    {
        var (document, source) = Open(path);
        var result = AnalysisRunner.Run(document, version: 0);
        var model = result.Model;
        var engine = result.Engine;

        if (string.IsNullOrWhiteSpace(state))
        {
            var states = result.States.Select(s => new StateSummary(DisplayName(s), s.Kind.ToString(), MaxDisplacement(s, model))).ToList();
            return new ResultsReport(source, engine.Name, engine.Version, states, Messages(result));
        }

        var selected = result.States.FirstOrDefault(s => string.Equals(DisplayName(s), state, StringComparison.OrdinalIgnoreCase))
            ?? throw new ArgumentException($"Não há estado de resultado chamado \"{state}\" neste modelo.");
        if (model is null)
            throw new InvalidOperationException($"O estado \"{DisplayName(selected)}\" não tem resultado: confira as mensagens da verificação.");

        if (selected.IsEnvelope)
        {
            var envelope = selected.Envelope!;
            var envNodes = model.Nodes.OrderBy(n => n.Id).Select(n =>
            {
                var (max, min) = envelope.Displacement(n.Id);
                return new EnvelopeNodeResult(n.Id, max.Ux, min.Ux, max.Uy, min.Uy, max.Uz, min.Uz);
            }).ToList();
            return new ResultsReport(source, engine.Name, engine.Version, [], Messages(result), DisplayName(selected), null, envNodes);
        }

        if (selected.State is null)
            throw new InvalidOperationException($"O estado \"{DisplayName(selected)}\" não tem resultado: confira as mensagens da verificação.");
        // Reação só existe nos nós apoiados (como na tela); nos demais ela vem nula.
        var supported = model.Supports.Select(s => s.Node.Id).ToHashSet();
        var nodes = model.Nodes.OrderBy(n => n.Id).Select(n =>
        {
            var u = selected.State.Displacement(n.Id);
            if (!supported.Contains(n.Id))
                return new NodeResult(n.Id, u.Ux, u.Uy, u.Uz, null, null, null);
            var r = selected.State.Reaction(n.Id);
            return new NodeResult(n.Id, u.Ux, u.Uy, u.Uz, r.Fx, r.Fy, r.Fz);
        }).ToList();
        return new ResultsReport(source, engine.Name, engine.Version, [], Messages(result), DisplayName(selected), nodes);
    }

    // ---- apoio ----

    /// <summary>Abre o arquivo só para leitura. Recusa caminho relativo, extensão errada e arquivo inexistente.</summary>
    internal static (ModelDocument Document, string Source) Open(string path)
    {
        if (string.IsNullOrWhiteSpace(path) || !Path.IsPathFullyQualified(path))
            throw new ArgumentException("O caminho precisa ser absoluto.");
        if (!string.Equals(Path.GetExtension(path), ModelFile.Extension, StringComparison.OrdinalIgnoreCase))
            throw new ArgumentException($"O arquivo precisa ter a extensão {ModelFile.Extension}.");
        if (!File.Exists(path))
            throw new FileNotFoundException("Arquivo não encontrado.", path);

        var session = new DocumentSession();
        session.Open(path);
        return (session.Document, Path.GetFullPath(path));
    }

    /// <summary>Nome do estado para mostrar: a envoltória não tem nome no núcleo, então recebe "Envoltória".</summary>
    private static string DisplayName(ResultState state) => state.IsEnvelope ? "Envoltória" : state.Name;

    private static double MaxDisplacement(ResultState state, StructuralModel? model)
    {
        if (model is null)
            return 0;
        if (state.IsEnvelope)
            return model.Nodes.Select(n => state.Envelope!.Displacement(n.Id).Max)
                .Select(u => Math.Sqrt(u.Ux * u.Ux + u.Uy * u.Uy + u.Uz * u.Uz))
                .DefaultIfEmpty(0).Max();
        if (state.State is null)
            return 0;
        return model.Nodes.Select(n => state.State.Displacement(n.Id))
            .Select(u => Math.Sqrt(u.Ux * u.Ux + u.Uy * u.Uy + u.Uz * u.Uz))
            .DefaultIfEmpty(0).Max();
    }

    private static List<MessageInfo> Messages(ResultSet result) => result.Messages.Select(ToInfo).ToList();

    private static MessageInfo ToInfo(ResultMessage m) =>
        new(m.Severity.ToString(), m.Code, m.Text, m.Entities.Select(e => e.ToString()).ToList());
}

// ---- formatos de saída (todos em português, como o restante do Reação) ----

/// <summary>Resumo do modelo salvo.</summary>
public sealed record ModelSummary(string Arquivo, string Espaco, int Nos, int Barras, int Apoios, int Cascas, int Solidos,
    int Placas, int Casos, int Combinacoes, int Niveis, int Camadas);

/// <summary>Um caso de carga.</summary>
public sealed record CaseInfo(int Chave, string Nome, string Natureza, string Ocorrencia, string? ClasseGamma, string? ClassePsi,
    string Descricao, int Cargas);

/// <summary>Uma combinação e seus termos.</summary>
public sealed record CombinationInfo(string Nome, string Tipo, string? Descricao, IReadOnlyList<CombinationTermInfo> Termos);

/// <summary>Um termo de combinação: caso e fator.</summary>
public sealed record CombinationTermInfo(string Caso, double Fator);

/// <summary>Uma mensagem da verificação ou do cálculo, com os elementos citados.</summary>
public sealed record MessageInfo(string Severidade, string Codigo, string Texto, IReadOnlyList<string> Elementos);

/// <summary>Resumo de um estado de resultado.</summary>
public sealed record StateSummary(string Nome, string Tipo, double DeslocamentoMaximo);

/// <summary>Deslocamentos (m, rad) de um nó e, se apoiado, a reação (kN, kN·m); sem apoio a reação é nula.</summary>
public sealed record NodeResult(int No, double Ux, double Uy, double Uz, double? Fx, double? Fy, double? Fz);

/// <summary>Máximo e mínimo dos deslocamentos de um nó na envoltória (m).</summary>
public sealed record EnvelopeNodeResult(int No, double UxMax, double UxMin, double UyMax, double UyMin, double UzMax, double UzMin);

/// <summary>Relatório de resultados: motor, mensagens e o resumo ou o detalhe de um estado.</summary>
public sealed record ResultsReport(string Arquivo, string Motor, string Versao, IReadOnlyList<StateSummary> Estados,
    IReadOnlyList<MessageInfo> Mensagens, string? Estado = null, IReadOnlyList<NodeResult>? Nos = null,
    IReadOnlyList<EnvelopeNodeResult>? Envoltoria = null);
