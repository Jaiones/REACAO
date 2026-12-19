using System.ComponentModel;
using Reacao.Codes.Design;
using Reacao.Editor.Results;
using ModelContextProtocol;
using ModelContextProtocol.Server;

namespace Reacao.Mcp.Tools;

/// <summary>
/// Verificações por barra para o assistente (roteiro 4.1d): o solver calcula o modelo, e a fachada de normas
/// (<see cref="SteelMemberDesigner"/>, roteiro 4.1a) verifica cada barra com os mesmos esforços da aba de verificações
/// (<see cref="ResultDesignForces"/>). Só leitura: a IA lê o aproveitamento e a trilha, nunca os produz.
/// </summary>
[McpServerToolType]
public sealed class DesignTools
{
    [McpServerTool(Name = "reacao_verificacoes", ReadOnly = true, Idempotent = true)]
    [Description("Verificações de projeto das barras de aço (NBR 8800 e NBR 14762), feitas pela norma do Reação sobre as combinações últimas calculadas pelo solver: aproveitamento (atende até 1), situação e a verificação que governa, com o item da norma e a combinação. Com o número de uma barra: todas as verificações dela, com a trilha de cálculo. Repita os números como vierem; não calcule nem estime aproveitamento.")]
    public static ChecksReport Checks(
        [Description(ReadTools.PathHelp)] string? path = null,
        [Description("Número de uma barra para ver todas as verificações e a trilha; vazio para o resumo de todas")] int? barra = null)
    {
        var (document, source) = ReadTools.Open(path);
        var result = AnalysisRunner.Run(document, version: 0);
        if (result.Model is not { } model)
            return new ChecksReport(source, [], ReadTools.Messages(result), "O modelo não foi calculado: veja as mensagens.");
        if (barra is { } id && model.Members.All(m => m.Id != id))
            throw new McpException($"A barra {id} não existe no modelo.");

        var forces = new ResultDesignForces(result);
        if (!forces.Combinations.Any(c => c.Ultimate))
            return new ChecksReport(source, [], ReadTools.Messages(result),
                "Não há combinação última calculada: a verificação usa as combinações ELU do modelo.");

        var results = new SteelMemberDesigner().Check(model, forces, barra is { } one ? [one] : null);
        var members = model.Members.ToDictionary(m => m.Id);
        var rows = results.OrderByDescending(r => r.Status == CheckStatus.NotChecked ? -1 : r.Utilization)
            .Select(r => Row(r, members[r.MemberId].Section.Name, detailed: barra is not null)).ToList();
        return new ChecksReport(source, rows, ReadTools.Messages(result));
    }

    private static MemberCheckInfo Row(MemberCheckResult r, string section, bool detailed) => new(
        r.MemberId,
        section,
        r.Code is { } code ? CodeName(code) : null,
        r.Checks.Count == 0 ? null : r.Utilization,
        r.Status switch { CheckStatus.Ok => "atende", CheckStatus.Fails => "não atende", _ => "não verificada" },
        r.Governing is { } g ? Check(g, trail: false) : null,
        r.Notes.Select(n => n.Reference is null ? n.Message : $"{n.Message} ({n.Reference})").ToList(),
        detailed ? r.Checks.Select(c => Check(c, trail: true)).ToList() : null);

    private static CheckInfo Check(MemberCheck c, bool trail) =>
        new(c.Title, c.Reference.ToString(), c.Combination, c.X, c.Utilization, trail ? c.Trail.ToText(1) : null);

    private static string CodeName(SteelDesignCode code) => code switch
    {
        SteelDesignCode.Nbr8800 => "NBR 8800",
        _ => "NBR 14762",
    };
}

/// <summary>Verificações das barras: de que arquivo vieram, uma linha por barra e as mensagens do cálculo.</summary>
public sealed record ChecksReport(string Arquivo, IReadOnlyList<MemberCheckInfo> Barras, IReadOnlyList<MessageInfo> Mensagens,
    string? Aviso = null);

/// <summary>
/// Uma barra: norma, maior aproveitamento (nulo quando não verificada), situação, verificação que governa, notas da norma
/// e, quando se pede uma barra, todas as verificações.
/// </summary>
public sealed record MemberCheckInfo(int No, string Secao, string? Norma, double? Aproveitamento, string Situacao, CheckInfo? Governa,
    IReadOnlyList<string> Notas, IReadOnlyList<CheckInfo>? Verificacoes = null);

/// <summary>Uma verificação: título, item da norma, combinação, seção (m do nó inicial), aproveitamento e a trilha.</summary>
public sealed record CheckInfo(string Titulo, string Item, string Combinacao, double X, double Aproveitamento, string? Trilha = null);
