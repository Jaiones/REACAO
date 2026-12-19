using Reacao.Editor.Results;

namespace Reacao.Editor.Assistant;

/// <summary>
/// Relatórios de leitura do assistente (verificações, quantitativos, estabilidade, modal): o mesmo texto sai pelo
/// servidor MCP e pelo canal do App, que o cliente Python usa. Só leitura: quem calcula é o solver, a norma ou o catálogo.
/// </summary>
public static partial class AssistantReports
{
    /// <summary>Mensagens do cálculo, com os elementos citados.</summary>
    public static List<MessageInfo> Messages(ResultSet result) => result.Messages.Select(Message).ToList();

    /// <summary>Uma mensagem no formato do assistente.</summary>
    public static MessageInfo Message(ResultMessage m) =>
        new(m.Severity.ToString(), m.Code, m.Text, m.Entities.Select(e => e.ToString()).ToList());
}

/// <summary>Uma mensagem da verificação ou do cálculo, com os elementos citados.</summary>
public sealed record MessageInfo(string Severidade, string Codigo, string Texto, IReadOnlyList<string> Elementos);
