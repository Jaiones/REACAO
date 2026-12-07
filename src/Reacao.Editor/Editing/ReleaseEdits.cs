using Reacao.Core.Model;
using Reacao.Editor.Document;

namespace Reacao.Editor.Editing;

/// <summary>
/// Liberações das extremidades das barras (janela Liberações, avaliação de 05/12): rigidez de cada grau de liberdade
/// local (Fx, Fy, Fz, Mx, My, Mz) em cada extremidade. Infinito = rígido, zero = livre, positivo = mola.
/// </summary>
public static class ReleaseEdits
{
    /// <summary>Rigidezes na ordem Fx, Fy, Fz, Mx, My, Mz.</summary>
    public static EndConnection Of(IReadOnlyList<double> k) => new(k[0], k[1], k[2], k[3], k[4], k[5]);

    /// <summary>
    /// Muda os graus informados (não nulos) em cada extremidade, mantendo os demais de cada barra. Um passo do desfazer.
    /// </summary>
    public static EditCommand Set(IReadOnlyCollection<int> ids, IReadOnlyList<double?> atStart, IReadOnlyList<double?> atEnd) =>
        new("edit.releases", d =>
        {
            var members = d.Members;
            foreach (var id in ids.Where(d.Members.ContainsKey))
            {
                var m = d.Members[id];
                var start = Merge(m.ConnectionAtStart, atStart);
                var end = Merge(m.ConnectionAtEnd, atEnd);
                if (start != m.ConnectionAtStart || end != m.ConnectionAtEnd)
                    members = members.SetItem(id, m.With(connectionAtStart: start, connectionAtEnd: end));
            }

            return members == d.Members ? d : d with { Members = members };
        }, ids.Count);

    /// <summary>
    /// Ligação no nó (tela de 07/12): a ponta de cada barra de pórtico que chega nos nós passa a ter a ligação dada
    /// (as de treliça já são rotuladas). Um passo do desfazer.
    /// </summary>
    public static EditCommand AtNodes(IReadOnlyCollection<int> nodes, EndConnection connection) =>
        new("edit.releases", d =>
        {
            var set = nodes.ToHashSet();
            var members = d.Members;
            foreach (var m in d.Members.Values.Where(m => m.Behavior == MemberBehavior.Frame))
            {
                var start = set.Contains(m.Start.Id) ? connection : m.ConnectionAtStart;
                var end = set.Contains(m.End.Id) ? connection : m.ConnectionAtEnd;
                if (start != m.ConnectionAtStart || end != m.ConnectionAtEnd)
                    members = members.SetItem(m.Id, m.With(connectionAtStart: start, connectionAtEnd: end));
            }

            return members == d.Members ? d : d with { Members = members };
        }, nodes.Count);

    private static EndConnection Merge(EndConnection current, IReadOnlyList<double?> changes) =>
        Of(current.Stiffnesses.Select((k, i) => changes[i] ?? k).ToArray());
}
