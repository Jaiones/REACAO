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
            .Select(g => new Group(g.Key,
                // a mensagem mais comum do motivo (a mesma nota pode citar a peça ou a laje)
                g.GroupBy(t => t.n.Message).OrderByDescending(m => m.Count()).First().Key,
                PendingReasons.Of(g.Key), g.Select(t => t.e).ToList()))
            .OrderByDescending(g => g.Reason.Unsafe).ThenByDescending(g => g.Elements.Count).ThenBy(g => g.Code, StringComparer.Ordinal)
            .ToList();
}
