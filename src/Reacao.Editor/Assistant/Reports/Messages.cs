using Reacao.Editor.Results;

namespace Reacao.Editor.Assistant;

/// <summary>
/// Relatórios de leitura do assistente (verificações, quantitativos, estabilidade, modal): o mesmo texto sai pelo
/// servidor MCP e pelo canal do App, que o cliente Python usa. Só leitura: quem calcula é o solver, a norma ou o catálogo.
/// </summary>
public static partial class AssistantReports
{
    /// <summary>
    /// Mensagens do cálculo, com os elementos citados. A mesma mensagem repetida em vários casos e combinações ("G: ...",
    /// "V1: ...") vira uma só, com os estados listados: num galpão com vento eram 172 mensagens e 55 kB por resposta.
    /// </summary>
    public static List<MessageInfo> Messages(ResultSet result)
    {
        var states = result.States.Select(s => s.Name).ToHashSet(StringComparer.Ordinal);
        (string? State, ResultMessage M, string Body) Split(ResultMessage m)
        {
            var i = m.Text.IndexOf(": ", StringComparison.Ordinal);
            return i > 0 && states.Contains(m.Text[..i]) ? (m.Text[..i], m, m.Text[(i + 2)..]) : (null, m, m.Text);
        }

        var merged = result.Messages.Select(Split)
            .GroupBy(x => (x.M.Severity, x.M.Code, x.Body, string.Join(",", x.M.Entities)))
            .Select(g =>
            {
                var first = Message(g.First().M);
                var named = g.Select(x => x.State).OfType<string>().Distinct().ToList();
                return named.Count < 2 ? first : first with
                {
                    Texto = $"{g.Key.Body} (em {named.Count} estados: {string.Join(", ", named.Take(6))}{(named.Count > 6 ? ", …" : "")})",
                };
            });

        // Avisos e notas do mesmo código (uma mola por ligação, barras desligadas por estado): os 3 primeiros e a contagem.
        // shortcut: erros vêm todos; se um modelo grande tiver centenas de erros do mesmo código, cortar também.
        return [.. merged.GroupBy(m => (m.Severidade, m.Codigo)).SelectMany(g =>
        {
            var list = g.ToList();
            return g.Key.Severidade == nameof(MessageSeverity.Error) || list.Count <= 5
                ? list
                : [.. list.Take(3), new MessageInfo(g.Key.Severidade, g.Key.Codigo, $"Mais {list.Count - 3} mensagens {g.Key.Codigo} como as anteriores.", [])];
        })];
    }

    /// <summary>Uma mensagem no formato do assistente.</summary>
    public static MessageInfo Message(ResultMessage m) =>
        new(m.Severity.ToString(), m.Code, m.Text, m.Entities.Select(e => e.ToString()).ToList());
}

/// <summary>Uma mensagem da verificação ou do cálculo, com os elementos citados.</summary>
public sealed record MessageInfo(string Severidade, string Codigo, string Texto, IReadOnlyList<string> Elementos);
