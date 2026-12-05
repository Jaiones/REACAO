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

    private static EndConnection Merge(EndConnection current, IReadOnlyList<double?> changes) =>
        Of(current.Stiffnesses.Select((k, i) => changes[i] ?? k).ToArray());
}
