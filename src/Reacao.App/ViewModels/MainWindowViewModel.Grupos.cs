using Reacao.Editor.Editing;

namespace Reacao.App.ViewModels;

// Grupos de barras do usuário (pedido do João, 20/12): a cópia das propriedades fica no DocumentHistory (MemberGroupEdits.Sync).
public sealed partial class MainWindowViewModel
{
    public void GroupMembers()
    {
        var ids = Interaction.Selection.Members.ToList();
        if (ids.Count < 2)
        {
            Message = _l["memberGroup.needTwo"];
            return;
        }

        var d = Session.Document;
        var n = 1;
        while (d.MemberGroups.Any(g => g.Name == _l.Format("memberGroup.name", n)))
            n++;
        var name = _l.Format("memberGroup.name", n);
        Session.History.Execute(MemberGroupEdits.Create(name, ids));
        Message = _l.Format("memberGroup.created", name, ids.Count);
    }

    public void UngroupMembers()
    {
        var d = Session.Document;
        var names = Interaction.Selection.Members.Select(id => MemberGroupEdits.GroupOf(d, id)?.Name).OfType<string>().Distinct().ToList();
        if (names.Count == 0)
            return;
        Session.History.BeginTransaction("edit.memberGroup.remove");
        foreach (var name in names)
            Session.History.Execute(MemberGroupEdits.Remove(name));
        Session.History.Commit();
        Message = _l.Format("memberGroup.removed", string.Join(", ", names));
    }

    public bool HasGroupedMemberSelection => Interaction.Selection.Members.Any(id => MemberGroupEdits.GroupOf(Session.Document, id) is not null);
}
