using Reacao.Connections.Design;
using Reacao.Codes.Design;
using Reacao.Editor.Document;
using Reacao.Editor.Results;

namespace Reacao.Editor.Assistant;

/// <summary>
/// Verificações por barra para o assistente (roteiro 4.1d): o solver calcula o modelo, e a fachada de normas
/// (<see cref="SteelMemberDesigner"/>, roteiro 4.1a) verifica cada barra com os mesmos esforços da aba de verificações
/// (<see cref="ResultDesignForces"/>). Só leitura: a IA lê o aproveitamento e a trilha, nunca os produz.
/// </summary>
public static partial class AssistantReports
{
    public static ChecksReport Checks(ModelDocument document, string source, int? barra = null)
    {
        var result = AnalysisRunner.Run(document, version: 0);
        if (result.Model is null)
            return new ChecksReport(source, [], Messages(result), "O modelo não foi calculado: veja as mensagens.");
        // Barras do documento: a barra dividida no cálculo é verificada inteira (os esforços são lidos pelo número dela).
        var model = ModelBridge.ToModel(document);
        if (barra is { } id && model.Members.All(m => m.Id != id))
            throw new ProposalException($"A barra {id} não existe no modelo.");

        var forces = new ResultDesignForces(result);
        if (!forces.Combinations.Any(c => c.Ultimate))
            return new ChecksReport(source, [], Messages(result),
                "Não há combinação última calculada: a verificação usa as combinações ELU do modelo.");

        var results = new SteelMemberDesigner(new ConnectionNetSections(model)).Check(model, forces, barra is { } one ? [one] : null);
        var members = model.Members.ToDictionary(m => m.Id);
        var rows = results.OrderByDescending(r => r.Status == CheckStatus.NotChecked ? -1 : r.Utilization)
            .Select(r => Row(r, members[r.MemberId].Section.Name, detailed: barra is not null)).ToList();
        return new ChecksReport(source, rows, Messages(result));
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
