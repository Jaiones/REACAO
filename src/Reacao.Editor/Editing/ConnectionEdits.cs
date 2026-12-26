using Reacao.Editor.Scene;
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
        new("edit.addConnection", d => d.Connections.Any(x => x.Id == c.Id) ? d : d with { Connections = d.Connections.Add(Stamped(d, c)) }, c.Id, c.Node);

    /// <summary>Acrescenta várias ligações num passo do desfazer (geração automática, 8.7b); número repetido fica de fora.</summary>
    public static EditCommand AddAll(IReadOnlyList<SteelConnection> list) =>
        new("edit.generateConnections", d =>
        {
            var model = ModelBridge.ToModel(d);
            return d with { Connections = d.Connections.AddRange(list.Where(c => d.Connections.All(x => x.Id != c.Id)).Select(c => ConnectionStamp.Stamp(model, c))) };
        }, list.Count);

    /// <summary>
    /// Troca a ligação de mesmo número (tipo, face e medidas). A troca nunca grava marca nova da geometria: fica a da
    /// ligação gravada, para mudar uma medida não esconder a pendência; a ligação antiga, sem marca, continua sem ela
    /// (só gerar de novo marca).
    /// </summary>
    public static EditCommand Replace(SteelConnection c) =>
        new("edit.connection", d => d.Connections.FindIndex(x => x.Id == c.Id) is var i and >= 0 && !Equals(d.Connections[i], c)
            ? d with { Connections = d.Connections.SetItem(i, c with { Generated = c.Generated ?? d.Connections[i].Generated }) } : d, c.Id);

    /// <summary>A ligação com a marca da geometria do documento (formato 53).</summary>
    private static SteelConnection Stamped(ModelDocument d, SteelConnection c) => ConnectionStamp.Stamp(ModelBridge.ToModel(d), c);

    public static EditCommand Remove(IReadOnlyCollection<int> ids) =>
        new("edit.removeConnections", d => d with { Connections = d.Connections.RemoveAll(c => ids.Contains(c.Id)) }, ids.Count);

    /// <summary>
    /// Barras da ligação na ordem em que ela as cita (apoio, apoiada e as demais), sem a fundação (0). É o "papel" de
    /// cada barra para levar uma ligação de um nó a outro igual.
    /// </summary>
    public static List<int> Roles(SteelConnection c)
    {
        var ids = new List<int>();
        c.WithMembers(id => { if (id != 0 && !ids.Contains(id)) ids.Add(id); return id; });
        return ids;
    }

    /// <summary>
    /// Chave das ligações iguais: mesmo tipo, face, medidas e operações, com as barras de mesmo papel de mesma seção e
    /// material. Nó, número e barras ficam de fora, para que ligações iguais em nós diferentes tenham a mesma chave.
    /// </summary>
    public static string Key(ModelDocument d, SteelConnection c)
    {
        var roles = Roles(c);
        var bare = Unnamed(c.WithMembers(id => id == 0 ? 0 : roles.IndexOf(id) + 1).AtNode(0).WithId(0));
        var bars = roles.Select(id => d.Members.TryGetValue(id, out var m) ? $"{m.Section.Name}|{m.Material.Name}" : "?");
        // Ângulos entre as barras no nó (grau inteiro): a mesma cartela com diagonais em outro ângulo não é igual.
        var dirs = roles.Select(id => Away(d, id, c.Node)).ToList();
        var angles = dirs.SelectMany((u, i) => dirs.Skip(i + 1).Select(v => u is null || v is null ? "?"
            : Math.Round(Math.Acos(Math.Clamp(Vec3.Dot(u.Value, v.Value), -1, 1)) * 180 / Math.PI).ToString(System.Globalization.CultureInfo.InvariantCulture)));
        return Reacao.Core.IO.ModelFile.ConnectionJson(bare) + string.Join(";", bars) + "@" + string.Join(";", angles);
    }

    // Os nomes das operações citam o número da barra ("Corte da diagonal 483"): ficam fora da comparação.
    private static SteelConnection Unnamed(SteelConnection c) => c is GenericConnection g
        ? Rebuilt(g, [.. g.Operations.Select(o => o with { Name = null })]) : c;

    private static GenericConnection Rebuilt(GenericConnection g, IReadOnlyList<ConnectionOperation> ops) =>
        new(g.Id, g.Node, g.SupportingMember, g.SupportedMember, g.Face, ops, g.OtherMembers) { MemberModels = g.MemberModels, Template = g.Template };

    /// <summary>Direção (unitária) da barra saindo do nó; nula se a barra não passa nele.</summary>
    private static Vec3? Away(ModelDocument d, int member, int node)
    {
        if (!d.Members.TryGetValue(member, out var m) || !d.Nodes.TryGetValue(node, out var at))
            return null;
        var (a, b) = (d.Nodes[m.Start.Id], d.Nodes[m.End.Id]);
        var far = a.Id == node ? b : b.Id == node ? a
            : (Math.Pow(a.X - at.X, 2) + Math.Pow(a.Y - at.Y, 2) + Math.Pow(a.Z - at.Z, 2) > Math.Pow(b.X - at.X, 2) + Math.Pow(b.Y - at.Y, 2) + Math.Pow(b.Z - at.Z, 2) ? a : b);
        var v = new Vec3(far.X - at.X, far.Y - at.Y, far.Z - at.Z);
        return v.Length < 1e-9 ? null : v * (1 / v.Length);
    }

    /// <summary>Números das outras ligações iguais a <paramref name="c"/> (<see cref="Key"/>).</summary>
    public static IReadOnlyList<int> Alike(ModelDocument d, SteelConnection c)
    {
        var key = Key(d, c);
        var count = Roles(c).Count;
        return [.. d.Connections.Where(o => o.Id != c.Id && Roles(o).Count == count && Key(d, o) == key).Select(o => o.Id)];
    }

    /// <summary>
    /// Troca <paramref name="before"/> por <paramref name="after"/> e faz a mesma mudança nas ligações
    /// <paramref name="alike"/> (iguais à de antes), cada uma no seu nó e com as suas barras, num passo só do desfazer.
    /// </summary>
    public static EditCommand ReplaceAlike(SteelConnection before, SteelConnection after, IReadOnlyList<int> alike) =>
        new("edit.connectionAlike", d =>
        {
            var roles = Roles(before);
            var list = d.Connections;
            foreach (var o in d.Connections.Where(o => alike.Contains(o.Id)))
            {
                var theirs = Roles(o);
                if (theirs.Count != roles.Count)
                    continue;
                var copy = after.WithMembers(id => roles.IndexOf(id) is var i and >= 0 ? theirs[i] : id).AtNode(o.Node).WithId(o.Id);
                // Cada uma fica com os nomes das suas operações, menos o que foi renomeado agora.
                if (copy is GenericConnection gc && o is GenericConnection og && before is GenericConnection bg
                    && og.Operations.Count == bg.Operations.Count && gc.Operations.Count == bg.Operations.Count)
                    copy = Rebuilt(gc, [.. gc.Operations.Select((op, k) => op.Name == bg.Operations[k].Name ? op with { Name = og.Operations[k].Name } : op)]);
                list = list.SetItem(list.FindIndex(x => x.Id == o.Id), copy);
            }

            var at = list.FindIndex(x => x.Id == after.Id);
            if (at >= 0)
                list = list.SetItem(at, after);
            return list.SequenceEqual(d.Connections) ? d : d with { Connections = list };
        }, alike.Count + 1);
}
