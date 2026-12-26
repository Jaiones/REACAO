using Reacao.Codes.Design;

namespace Reacao.Codes.Memorial;

/// <summary>
/// Pendências iguais juntas: um grupo por motivo (o código da nota), com as peças, se pode ser contra a segurança e o que
/// fazer (<see cref="PendingReasons"/>). Contra a segurança primeiro, depois as que têm mais peças. Uma regra só para a
/// tela, o Resumo do projeto e o memorial.
/// </summary>
public static class PendingGroups
{
    /// <summary>Um motivo e as peças que o têm.</summary>
    public sealed record Group(string Code, string Message, PendingReasons.Reason Reason, IReadOnlyList<ApostilaElement> Elements);

    /// <summary>Grupos das peças que atendem com pendência.</summary>
    public static IReadOnlyList<Group> Of(IEnumerable<ApostilaElement> elements) =>
        elements.Where(e => e.Pending)
            .SelectMany(e => e.Notes.Where(PendingChecks.IsPending).DistinctBy(n => n.Id).Select(n => (e, n)))
            .GroupBy(t => t.n.Id)
            .Select(g => new Group(g.Key, Message(g.Select(t => t.n.Message).ToList()), PendingReasons.Of(g.Key), g.Select(t => t.e).ToList()))
            .OrderByDescending(g => g.Reason.Unsafe).ThenByDescending(g => g.Elements.Count).ThenBy(g => g.Code, StringComparer.Ordinal)
            .ToList();

    // A nota costuma citar a peça e os números dela: com textos diferentes, a mais comum entra como exemplo, para o grupo
    // não parecer falar de uma peça só.
    private static string Message(IReadOnlyList<string> messages)
    {
        var common = messages.GroupBy(m => m).OrderByDescending(m => m.Count()).First().Key;
        return messages.All(m => m == common) ? common : "Por exemplo: " + common;
    }
}
