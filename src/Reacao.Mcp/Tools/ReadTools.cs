using System.ComponentModel;
using Reacao.Core.Model;
using Reacao.Core.IO;
using Reacao.Editor.Assistant;
using Reacao.Editor.Catalog;
using Reacao.Editor.Document;
using Reacao.Editor.Results;
using Reacao.Editor.Session;
using ModelContextProtocol;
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
    internal const string PathHelp = "Caminho absoluto de um arquivo .reacao salvo; vazio para o modelo aberto no aplicativo";

    /// <summary>Nome do canal com o App; os testes trocam para não depender de um App aberto.</summary>
    internal static string? PipeName { get; set; }

    [McpServerTool(Name = "reacao_ler_modelo", ReadOnly = true, Idempotent = true)]
    [Description("Resumo do modelo (arquivo salvo ou o aberto no aplicativo): contagens de nós, barras, apoios, placas, casos, combinações, níveis e camadas.")]
    public static ModelSummary ReadModel([Description(PathHelp)] string? path = null)
    {
        var (document, source) = Open(path);
        return new ModelSummary(source, document.Space.ToString(), document.Nodes.Count, document.Members.Count,
            document.Supports.Count, document.Shells.Count, document.Solids.Count, document.Plates.Count,
            document.LoadCases.Count, document.Combinations.Count, document.Levels.Count, document.Layers.Count);
    }

    [McpServerTool(Name = "reacao_listar_casos", ReadOnly = true, Idempotent = true)]
    [Description("Casos de carga do modelo, com natureza, ocorrência, classes γ e ψ da NBR 8681 e a quantidade de cargas.")]
    public static IReadOnlyList<CaseInfo> ListCases([Description(PathHelp)] string? path = null)
    {
        var (document, _) = Open(path);
        return document.LoadCases.Select(c => new CaseInfo(c.Key, c.Name, c.Nature.ToString(), c.Occurrence.ToString(),
            c.GammaClass, c.PsiClass, c.Description, c.Loads.Count)).ToList();
    }

    [McpServerTool(Name = "reacao_listar_combinacoes", ReadOnly = true, Idempotent = true)]
    [Description("Combinações de carga do modelo, com cada caso e seu fator.")]
    public static IReadOnlyList<CombinationInfo> ListCombinations([Description(PathHelp)] string? path = null)
    {
        var (document, _) = Open(path);
        var names = document.LoadCases.ToDictionary(c => c.Key, c => c.Name);
        return document.Combinations.Select(c => new CombinationInfo(c.Name, c.Kind.ToString(), c.Description,
            c.Terms.Select(t => new CombinationTermInfo(names.GetValueOrDefault(t.CaseKey, $"caso {t.CaseKey}"), t.Factor)).ToList())).ToList();
    }

    [McpServerTool(Name = "reacao_listar_barras", ReadOnly = true, Idempotent = true)]
    [Description("Barras do modelo que passam pelos filtros (todos opcionais): seção (designação exata), função (pilar, viga, diagonal, terca, tirante, generica) e caixa [[xmin,ymin,zmin],[xmax,ymax,zmax]] em m que contém as duas pontas. Devolve os números de todas (para as operações de reacao_propor que pedem barras) e as primeiras até o limite com pontas, seção e função.")]
    public static MemberListReport ListMembers(
        [Description(PathHelp)] string? path = null,
        [Description("Designação da seção, como no modelo")] string? secao = null,
        [Description("Função da barra: pilar, viga, diagonal, terca, tirante ou generica")] string? funcao = null,
        [Description("Caixa [[xmin,ymin,zmin],[xmax,ymax,zmax]] em m; a barra entra se as duas pontas estiverem nela")] double[][]? caixa = null,
        [Description("Quantas barras detalhar (50); os números vêm todos")] int limite = 50)
    {
        var (document, source) = Open(path);
        if (caixa is not null && (caixa.Length != 2 || caixa.Any(p => p is null || p.Length != 3)))
            throw new McpException("A caixa são dois pontos [[xmin,ymin,zmin],[xmax,ymax,zmax]].");
        var role = funcao is null ? (MemberRole?)null : funcao.Trim().ToLowerInvariant().Replace("ç", "c") switch
        {
            "pilar" or "poste" => MemberRole.Column,
            "viga" => MemberRole.Beam,
            "diagonal" => MemberRole.Brace,
            "terca" => MemberRole.Purlin,
            "tirante" => MemberRole.Tie,
            "generica" => MemberRole.Generic,
            _ => throw new McpException($"Função \"{funcao}\" desconhecida: use pilar, viga, diagonal, terca, tirante ou generica."),
        };
        bool Inside(Node n) => caixa is null || (n.X >= Math.Min(caixa[0][0], caixa[1][0]) - 1e-6 && n.X <= Math.Max(caixa[0][0], caixa[1][0]) + 1e-6
            && n.Y >= Math.Min(caixa[0][1], caixa[1][1]) - 1e-6 && n.Y <= Math.Max(caixa[0][1], caixa[1][1]) + 1e-6
            && n.Z >= Math.Min(caixa[0][2], caixa[1][2]) - 1e-6 && n.Z <= Math.Max(caixa[0][2], caixa[1][2]) + 1e-6);
        var found = document.Members.Values
            .Where(m => (secao is null || m.Section.Name == secao.Trim()) && (role is null || (m.Design?.Role ?? MemberRole.Generic) == role)
                && Inside(m.Start) && Inside(m.End))
            .ToList();
        if (secao is not null && found.Count == 0 && document.Members.Values.All(m => m.Section.Name != secao.Trim()))
            throw new McpException($"Nenhuma barra com a seção \"{secao}\": as do modelo são {string.Join(", ", document.Members.Values.Select(m => m.Section.Name).Distinct().Take(20))}.");
        static double[] P(Node n) => [Math.Round(n.X, 4), Math.Round(n.Y, 4), Math.Round(n.Z, 4)];
        return new MemberListReport(source, found.Count, found.Select(m => m.Id).ToList(),
            found.Take(Math.Max(limite, 0)).Select(m => new MemberRow(m.Id, P(m.Start), P(m.End), m.Section.Name, (m.Design?.Role ?? MemberRole.Generic).ToString())).ToList());
    }

    [McpServerTool(Name = "reacao_mensagens_verificacao", ReadOnly = true, Idempotent = true)]
    [Description("Mensagens da verificação do modelo (erros, avisos e observações), sem calcular. Cada mensagem aponta os elementos citados.")]
    public static IReadOnlyList<MessageInfo> VerificationMessages([Description(PathHelp)] string? path = null)
    {
        var (document, _) = Open(path);
        var (_, messages, _) = AnalysisRunner.Prepare(document);
        return messages.Select(AssistantReports.Message).ToList();
    }

    [McpServerTool(Name = "reacao_resultados", ReadOnly = true, Idempotent = true)]
    [Description("Resultados do cálculo do modelo, feito pelo solver. Sem estado: a lista de casos, combinações e envoltória com o maior deslocamento de cada um. Com o nome de um estado: os nós apoiados com as reações e a soma delas, e os nós de maior deslocamento até o limite; para \"Envoltória\", o máximo e o mínimo de cada deslocamento dos nós que mais se deslocam.")]
    public static ResultsReport Results(
        [Description(PathHelp)] string? path = null,
        [Description("Nome de um caso ou combinação, ou \"Envoltória\"; vazio para o resumo de todos")] string? state = null,
        [Description("Quantos nós listar além dos apoiados, dos que mais se deslocam (40)")] int limite = 40)
    {
        limite = Math.Max(0, limite);
        var (document, source) = Open(path);
        var result = AssistantReports.Analyze(document);
        var model = result.Model;
        var engine = result.Engine;

        if (string.IsNullOrWhiteSpace(state))
        {
            var states = result.States.Select(s => new StateSummary(DisplayName(s), s.Kind.ToString(), MaxDisplacement(s, model))).ToList();
            return new ResultsReport(source, engine.Name, engine.Version, states, Messages(result));
        }

        var names = result.States.Select(DisplayName).ToList();
        var selected = result.States.FirstOrDefault(s => string.Equals(DisplayName(s), state, StringComparison.OrdinalIgnoreCase))
            // "envoltoria", "elu1": só acento, maiúscula e espaço; "ELU 9" não vira "ELU 1"
            ?? result.States.FirstOrDefault(s => ProposalNames.Plain(DisplayName(s)) == ProposalNames.Plain(state))
            ?? throw new McpException(ProposalNames.Plain(state) == "envoltoria"
                ? $"Este modelo não tem envoltória: ela só existe com duas ou mais combinações que calcularam. Os estados que há: {string.Join(", ", names)}."
                : names.Count == 0
                    ? $"O modelo não calculou, então não há \"{state}\" nem outro estado: {string.Join(" ", Messages(result).Where(m => m.Severidade == "Error").Select(m => m.Texto).DefaultIfEmpty("veja as mensagens do cálculo"))}"
                    : $"Não há estado de resultado chamado \"{state}\" neste modelo. Os que há: {string.Join(", ", names)}.");
        if (model is null)
            throw new McpException($"O estado \"{DisplayName(selected)}\" não tem resultado: confira as mensagens da verificação.");

        if (selected.IsEnvelope)
        {
            var envelope = selected.Envelope!;
            var envAll = model.Nodes.Select(n =>
            {
                var (max, min) = envelope.Displacement(n.Id);
                return new EnvelopeNodeResult(n.Id, max.Ux, min.Ux, max.Uy, min.Uy, max.Uz, min.Uz);
            }).ToList();
            static double Size(EnvelopeNodeResult e) => new[] { e.UxMax, e.UxMin, e.UyMax, e.UyMin, e.UzMax, e.UzMin }.Max(Math.Abs);
            var envNodes = envAll.OrderByDescending(Size).Take(Math.Max(1, limite)).OrderBy(e => e.No).ToList();
            return new ResultsReport(source, engine.Name, engine.Version, [], Messages(result), DisplayName(selected), null, envNodes)
            {
                Omitidos = envAll.Count - envNodes.Count,
            };
        }

        if (selected.State is null)
            throw new McpException($"O estado \"{DisplayName(selected)}\" não tem resultado: confira as mensagens da verificação.");
        // Reação só existe nos nós apoiados (como na tela); nos demais ela vem nula.
        var supported = model.Supports.Select(s => s.Node.Id).ToHashSet();
        var all = model.Nodes.Select(n =>
        {
            var u = selected.State.Displacement(n.Id);
            if (!supported.Contains(n.Id))
                return new NodeResult(n.Id, u.Ux, u.Uy, u.Uz, null, null, null);
            var r = selected.State.Reaction(n.Id);
            return new NodeResult(n.Id, u.Ux, u.Uy, u.Uz, r.Fx, r.Fy, r.Fz);
        }).ToList();
        // Num prédio de mil barras a lista de todos os nós passa de 60 kB: os apoiados (com a soma das reações) e os que
        // mais se deslocam.
        var moving = all.Where(n => n.Fz is null).OrderByDescending(n => Math.Sqrt(n.Ux * n.Ux + n.Uy * n.Uy + n.Uz * n.Uz)).Take(limite);
        var nodes = all.Where(n => n.Fz is not null).Concat(moving).OrderBy(n => n.No).ToList();
        var reactions = all.Where(n => n.Fz is not null).ToList();
        return new ResultsReport(source, engine.Name, engine.Version, [], Messages(result), DisplayName(selected), nodes)
        {
            Omitidos = all.Count - nodes.Count,
            SomaReacoes = [reactions.Sum(n => n.Fx!.Value), reactions.Sum(n => n.Fy!.Value), reactions.Sum(n => n.Fz!.Value)],
        };
    }

    // ---- apoio ----

    /// <summary>
    /// Abre o modelo só para leitura: o arquivo salvo, ou, sem caminho, o modelo aberto no App pelo canal local
    /// (com as alterações ainda não salvas). Recusa caminho relativo, extensão errada e arquivo inexistente.
    /// </summary>
    internal static (ModelDocument Document, string Source) Open(string? path)
    {
        var (document, source, _) = OpenWithFile(path);
        return (document, source);
    }

    /// <summary>Como <see cref="Open"/>, mais o caminho do .reacao (nulo se o modelo aberto ainda não foi salvo).</summary>
    internal static (ModelDocument Document, string Source, string? File) OpenWithFile(string? path)
    {
        if (string.IsNullOrWhiteSpace(path))
        {
            // O host MCP não tem contexto de sincronização, então esperar aqui não trava.
            var live = AssistantChannel.SendAsync(new ChannelRequest("documento"), PipeName).GetAwaiter().GetResult()
                ?? throw new McpException("O aplicativo Reação não está aberto: informe o caminho de um arquivo .reacao.");
            if (!live.Ok || live.Json is null)
                throw new McpException(live.Erro ?? "O aplicativo não devolveu o modelo.");
            return (ModelBridge.FromModel(ModelFile.FromJson(live.Json)),
                $"modelo aberto no aplicativo ({live.Arquivo ?? "não salvo"}, versão {live.Versao})", live.Arquivo);
        }

        if (!Path.IsPathFullyQualified(path))
            throw new McpException("O caminho precisa ser absoluto.");
        if (!string.Equals(Path.GetExtension(path), ModelFile.Extension, StringComparison.OrdinalIgnoreCase))
            throw new McpException($"O arquivo precisa ter a extensão {ModelFile.Extension}.");
        if (!File.Exists(path))
            throw new McpException($"Arquivo não encontrado: {path}");

        var full = Path.GetFullPath(path);
        var info = new FileInfo(full);
        var key = (full, info.LastWriteTimeUtc, info.Length);
        lock (OpenLock)
        {
            // O mesmo arquivo, sem mudar, devolve o mesmo documento: assim o cálculo guardado em AssistantReports.Analyze vale.
            if (lastOpen is { } last && last.Key == key)
            {
                ProfileScope.Enter(last.Document);
                return (last.Document, full, full);
            }
        }

        var session = new DocumentSession();
        try
        {
            session.Open(path);
        }
        catch (Exception e) when (e is InvalidDataException or IOException or UnauthorizedAccessException)
        {
            throw new McpException($"Não foi possível ler o arquivo: {e.Message}");
        }

        lock (OpenLock)
            lastOpen = (key, session.Document);
        // Os perfis do usuário deste arquivo valem até o fim do pedido, sem passar para um pedido em paralelo.
        ProfileScope.Enter(session.Document);
        return (session.Document, full, full);
    }

    private static readonly object OpenLock = new();
    private static ((string Path, DateTime Written, long Length) Key, ModelDocument Document)? lastOpen;

    /// <summary>Nome do estado para mostrar: a envoltória não tem nome no núcleo, então recebe "Envoltória".</summary>
    internal static string DisplayName(ResultState state) => AssistantReports.StateName(state);

    internal static double MaxDisplacement(ResultState state, StructuralModel? model) => AssistantReports.MaxDisplacement(state, model);

    internal static List<MessageInfo> Messages(ResultSet result) => AssistantReports.Messages(result);

    /// <summary>Relatório do Editor; a recusa dele (barra que não existe) vira erro da ferramenta.</summary>
    internal static T Report<T>(Func<T> report)
    {
        try
        {
            return report();
        }
        catch (ProposalException e)
        {
            throw new McpException(e.Message);
        }
    }
}

// ---- formatos de saída (todos em português, como o restante do Reação) ----

/// <summary>Resumo do modelo.</summary>
public sealed record ModelSummary(string Arquivo, string Espaco, int Nos, int Barras, int Apoios, int Cascas, int Solidos,
    int Placas, int Casos, int Combinacoes, int Niveis, int Camadas);

/// <summary>Barras achadas pelos filtros: os números de todas e o detalhe das primeiras.</summary>
public sealed record MemberListReport(string Arquivo, int Total, IReadOnlyList<int> Numeros, IReadOnlyList<MemberRow> Barras);

/// <summary>Uma barra: número, pontas (m), seção e função.</summary>
public sealed record MemberRow(int No, double[] Inicio, double[] Fim, string Secao, string Funcao);

/// <summary>Um caso de carga.</summary>
public sealed record CaseInfo(int Chave, string Nome, string Natureza, string Ocorrencia, string? ClasseGamma, string? ClassePsi,
    string Descricao, int Cargas);

/// <summary>Uma combinação e seus termos.</summary>
public sealed record CombinationInfo(string Nome, string Tipo, string? Descricao, IReadOnlyList<CombinationTermInfo> Termos);

/// <summary>Um termo de combinação: caso e fator.</summary>
public sealed record CombinationTermInfo(string Caso, double Fator);


/// <summary>Resumo de um estado de resultado.</summary>
public sealed record StateSummary(string Nome, string Tipo, double DeslocamentoMaximo);

/// <summary>Deslocamentos (m, rad) de um nó e, se apoiado, a reação (kN, kN·m); sem apoio a reação é nula.</summary>
public sealed record NodeResult(int No, double Ux, double Uy, double Uz, double? Fx, double? Fy, double? Fz);

/// <summary>Máximo e mínimo dos deslocamentos de um nó na envoltória (m).</summary>
public sealed record EnvelopeNodeResult(int No, double UxMax, double UxMin, double UyMax, double UyMin, double UzMax, double UzMin);

/// <summary>Relatório de resultados: motor, mensagens e o resumo ou o detalhe de um estado.</summary>
public sealed record ResultsReport(string Arquivo, string Motor, string Versao, IReadOnlyList<StateSummary> Estados,
    IReadOnlyList<MessageInfo> Mensagens, string? Estado = null, IReadOnlyList<NodeResult>? Nos = null,
    IReadOnlyList<EnvelopeNodeResult>? Envoltoria = null)
{
    /// <summary>Nós que ficaram fora da lista pelo limite.</summary>
    public int? Omitidos { get; init; }

    /// <summary>Soma das reações de apoio (kN) em X, Y e Z: o equilíbrio com as cargas do estado.</summary>
    public IReadOnlyList<double>? SomaReacoes { get; init; }
}
