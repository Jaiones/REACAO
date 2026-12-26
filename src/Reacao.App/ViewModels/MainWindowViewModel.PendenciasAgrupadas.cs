using Reacao.Codes.Memorial;
using Reacao.Core.Diagnostics;
using Reacao.Editor.Results;

namespace Reacao.App.ViewModels;

// Pendências iguais juntas (por motivo) na faixa de mensagens: quantas peças, se pode ser contra a segurança, o que fazer, e
// um clique que seleciona todas. Contra a segurança primeiro (PendingGroups já ordena).
public sealed partial class MainWindowViewModel
{
    internal static IReadOnlyList<ResultMessage> PendingGroupRows(IReadOnlyList<PendingGroups.Group> groups, Localization.Localizer l) =>
        groups.Select(g => new ResultMessage(g.Reason.Unsafe ? MessageSeverity.Warning : MessageSeverity.Note, "PENDENCIA_" + g.Code,
            l.Format(g.Reason.Unsafe ? "pending.group.unsafe" : "pending.group.data", g.Elements.Count, g.Message.TrimEnd('.'), g.Reason.Action),
            g.Elements.Select(e => e.Member is { } m ? new EntityRef(EntityKind.Member, m) : e.Node is { } n ? new EntityRef(EntityKind.Node, n) : (EntityRef?)null)
                .OfType<EntityRef>().Distinct().ToList())).ToList();

    private void ShowPendingGroups(IReadOnlyList<PendingGroups.Group> groups)
    {
        if (groups.Count > 0)
            Dock.Messages?.Show([.. LastResults.Messages, .. PendingGroupRows(groups, _l)]);
    }
}
