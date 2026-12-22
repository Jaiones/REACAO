using Reacao.Core.Model;
using Reacao.Editor.Document;

namespace Reacao.Editor.Editing;

/// <summary>Ligações de aço do documento (formato 18), editadas pela janela de Ligações (ADR 0100): cada uma com desfazer.</summary>
public static class ConnectionEdits
{
    /// <summary>Próximo número livre de ligação.</summary>
    public static int NextId(ModelDocument d) => d.Connections.Count == 0 ? 1 : d.Connections.Max(c => c.Id) + 1;

    /// <summary>Motivo para não ligar as barras no nó, ou nulo quando dá.</summary>
    public static string? Problem(ModelDocument d, int node, int supporting, int supported)
    {
        if (supporting == supported)
            return "A barra apoiada e a que apoia são a mesma.";
        foreach (var id in new[] { supporting, supported })
        {
            if (!d.Members.TryGetValue(id, out var m))
                return $"A barra {id} não existe.";
            if (m.Start.Id != node && m.End.Id != node)
                return $"A barra {id} não chega ao nó {node}.";
        }

        return d.Connections.Any(c => c.Node == node && c.SupportedMember == supported)
            ? $"A barra {supported} já tem ligação no nó {node}."
            : null;
    }

    public static EditCommand Add(SteelConnection c) =>
        new("edit.addConnection", d => d.Connections.Any(x => x.Id == c.Id) ? d : d with { Connections = d.Connections.Add(c) }, c.Id, c.Node);

    /// <summary>Acrescenta várias ligações num passo do desfazer (geração automática, 8.7b); número repetido fica de fora.</summary>
    public static EditCommand AddAll(IReadOnlyList<SteelConnection> list) =>
        new("edit.generateConnections", d => d with
        {
            Connections = d.Connections.AddRange(list.Where(c => d.Connections.All(x => x.Id != c.Id))),
        }, list.Count);

    /// <summary>Troca a ligação de mesmo número (tipo, face e medidas).</summary>
    public static EditCommand Replace(SteelConnection c) =>
        new("edit.connection", d => d.Connections.FindIndex(x => x.Id == c.Id) is var i and >= 0 && !Equals(d.Connections[i], c)
            ? d with { Connections = d.Connections.SetItem(i, c) } : d, c.Id);

    public static EditCommand Remove(IReadOnlyCollection<int> ids) =>
        new("edit.removeConnections", d => d with { Connections = d.Connections.RemoveAll(c => ids.Contains(c.Id)) }, ids.Count);
}
