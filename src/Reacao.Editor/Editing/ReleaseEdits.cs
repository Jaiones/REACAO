using Reacao.Codes.Concrete;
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

    /// <summary>
    /// Apoia as vigas nos consolos dos pilares de concreto: em cada ponta que chega a um pilar, rótula de flexão no eixo do aparelho
    /// de apoio, à distância do critério da viga (<see cref="CorbelSeat.Distance"/>, 10 cm na falta) da face dele, com trecho
    /// rígido até o eixo. Assim a reação dá no pilar o momento da excentricidade. Um passo do desfazer.
    /// </summary>
    public static EditCommand OnCorbels(IReadOnlyCollection<int> ids) =>
        new("edit.releases", d =>
        {
            var (model, members) = (ModelBridge.ToModel(d), d.Members);
            foreach (var id in ids.Where(d.Members.ContainsKey))
            {
                var (m, core) = (d.Members[id], model.GetMember(id));
                var distance = ConcreteCriteria.For(model, core).Corbel?.Distance ?? CorbelSeat.UsualDistance;
                Vector3? Seat(bool start) => ConcreteMemberDesigner.CorbelEnd(model, core, start) is { } at ? at.Into * (at.Face + distance) : null;
                var (a, b) = (Seat(true), Seat(false));
                if (a is null && b is null)
                    continue;
                EndConnection Hinge(EndConnection c) => c with { My = 0, Mz = 0 };
                members = members.SetItem(id, m.With(connectionAtStart: a is null ? m.ConnectionAtStart : Hinge(m.ConnectionAtStart),
                    connectionAtEnd: b is null ? m.ConnectionAtEnd : Hinge(m.ConnectionAtEnd), offsets: (a ?? m.OffsetAtStart, b ?? m.OffsetAtEnd)));
            }

            return members == d.Members ? d : d with { Members = members };
        }, ids.Count);

    private static EndConnection Merge(EndConnection current, IReadOnlyList<double?> changes) =>
        Of(current.Stiffnesses.Select((k, i) => changes[i] ?? k).ToArray());
}
