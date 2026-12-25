using System.Collections.Immutable;
using System.Globalization;
using Reacao.Core.Model;
using Reacao.Editor.Document;

namespace Reacao.Editor.Editing;

/// <summary>
/// Camadas de desenho (formato 6, ADR 0049; interface na ADR 0026): criar, renomear, colorir, mostrar ou esconder,
/// apagar e pôr objetos numa camada. Cada operação é uma edição com desfazer; a ligação dos objetos fica em
/// <see cref="ModelDocument.LayerAssignments"/>, pelo nome da camada.
/// </summary>
public static class LayerEdits
{
    /// <summary>Cores sugeridas para camadas novas, em #RRGGBB (as mesmas dez dos casos de carga).</summary>
    public static IReadOnlyList<string> Palette { get; } =
        Enumerable.Range(0, 10).Select(i => "#" + (CasePalette.Of(i) & 0xFFFFFF).ToString("X6", CultureInfo.InvariantCulture)).ToArray();

    /// <summary>Cor válida para o núcleo: <c>#RRGGBB</c>.</summary>
    public static bool IsColor(string? color) =>
        color is { Length: 7 } && color[0] == '#' && color.Skip(1).All(Uri.IsHexDigit);

    /// <summary>Cor #RRGGBB como ARGB opaco.</summary>
    public static uint Argb(string color) =>
        IsColor(color) ? 0xFF000000u | uint.Parse(color.AsSpan(1), NumberStyles.HexNumber, CultureInfo.InvariantCulture) : 0xFF808080u;

    /// <summary>Camada pelo nome, sem diferenciar maiúsculas.</summary>
    public static Layer? Find(ModelDocument d, string? name) =>
        name is null ? null : d.Layers.FirstOrDefault(l => string.Equals(l.Name, name, StringComparison.OrdinalIgnoreCase));

    /// <summary>Por que o nome não serve (vazio ou repetido), ou nulo se serve. <paramref name="except"/> é o nome atual, ao renomear.</summary>
    public static string? NameProblem(ModelDocument d, string? name, string? except = null)
    {
        var n = name?.Trim() ?? "";
        if (n.Length == 0)
            return "layers.error.empty";
        if (Find(d, n) is { } other && !string.Equals(other.Name, except, StringComparison.OrdinalIgnoreCase))
            return "layers.error.duplicate";
        return null;
    }

    /// <summary>Primeiro nome livre "Camada N".</summary>
    public static string NextName(ModelDocument d, string prefix = "Camada")
    {
        for (var i = 1; ; i++)
        {
            var name = $"{prefix} {i}";
            if (Find(d, name) is null)
                return name;
        }
    }

    /// <summary>Cor da próxima camada: a primeira da paleta que nenhuma camada usa (repete a ordem quando todas estão em uso).</summary>
    public static string NextColor(ModelDocument d) =>
        Palette.FirstOrDefault(c => !d.Layers.Any(l => string.Equals(l.Color, c, StringComparison.OrdinalIgnoreCase)))
        ?? Palette[d.Layers.Count % Palette.Count];

    /// <summary>Camada do objeto, ou nulo.</summary>
    public static string? LayerOf(ModelDocument d, LayerTarget target, int id) =>
        d.LayerAssignments.TryGetValue((target, id), out var name) ? name : null;

    /// <summary>
    /// Camada efetiva do apoio: a do próprio apoio ou, sem ela, a do nó apoiado.
    /// </summary>
    public static string? SupportLayer(ModelDocument d, int nodeId) =>
        LayerOf(d, LayerTarget.Support, nodeId) ?? LayerOf(d, LayerTarget.Node, nodeId);

    /// <summary>Verdadeiro se o objeto está numa camada escondida.</summary>
    public static bool IsHidden(ModelDocument d, LayerTarget target, int id)
    {
        var name = target == LayerTarget.Support ? SupportLayer(d, id) : LayerOf(d, target, id);
        return Find(d, name) is { Visible: false };
    }

    /// <summary>Quantos objetos de cada tipo estão na camada.</summary>
    public static (int Nodes, int Members, int Shells, int Supports) Count(ModelDocument d, string name)
    {
        int n = 0, m = 0, s = 0, a = 0;
        foreach (var ((target, _), layer) in d.LayerAssignments)
        {
            if (!string.Equals(layer, name, StringComparison.OrdinalIgnoreCase))
                continue;
            switch (target)
            {
                case LayerTarget.Node: n++; break;
                case LayerTarget.Member: m++; break;
                case LayerTarget.Shell: s++; break;
                case LayerTarget.Support: a++; break;
            }
        }

        return (n, m, s, a);
    }

    /// <summary>Nós e barras da camada, para selecionar.</summary>
    public static SelectionSet Objects(ModelDocument d, string name)
    {
        bool In((LayerTarget, int) k) => string.Equals(d.LayerAssignments[k], name, StringComparison.OrdinalIgnoreCase);
        var keys = d.LayerAssignments.Keys.Where(In).ToList();
        return SelectionSet.Of(
            keys.Where(k => k.Target == LayerTarget.Node && d.Nodes.ContainsKey(k.Id)).Select(k => k.Id),
            keys.Where(k => k.Target == LayerTarget.Member && d.Members.ContainsKey(k.Id)).Select(k => k.Id));
    }

    /// <summary>Camada comum a toda a seleção; nulo se não há camada; <c>"*"</c> se a seleção mistura camadas.</summary>
    public static string? CommonLayer(ModelDocument d, SelectionSet selection)
    {
        var names = selection.Nodes.Select(id => LayerOf(d, LayerTarget.Node, id))
            .Concat(selection.Members.Select(id => LayerOf(d, LayerTarget.Member, id)))
            .Distinct(StringComparer.OrdinalIgnoreCase).ToList();
        return names.Count switch { 0 => null, 1 => names[0], _ => "*" };
    }

    /// <summary>Cria a camada (nome e cor validados).</summary>
    public static EditCommand Add(string name, string? color = null) =>
        new("edit.addLayer", d =>
        {
            if (NameProblem(d, name) is { } p)
                throw new InvalidOperationException(p);
            var c = color ?? NextColor(d);
            if (!IsColor(c))
                throw new InvalidOperationException("layers.error.color");
            return d with { Layers = d.Layers.Add(new Layer(name.Trim(), c.ToUpperInvariant())) };
        }, name);

    /// <summary>Troca o nome; os objetos continuam nela.</summary>
    public static EditCommand Rename(string name, string newName) =>
        new("edit.renameLayer", d =>
        {
            if (Find(d, name) is not { } layer || layer.Name == newName.Trim())
                return d;
            if (NameProblem(d, newName, layer.Name) is { } p)
                throw new InvalidOperationException(p);
            var renamed = newName.Trim();
            var assignments = d.LayerAssignments.ToImmutableDictionary(
                kv => kv.Key,
                kv => string.Equals(kv.Value, layer.Name, StringComparison.OrdinalIgnoreCase) ? renamed : kv.Value);
            return d with { Layers = d.Layers.Replace(layer, layer with { Name = renamed }), LayerAssignments = assignments };
        }, name, newName);

    /// <summary>Troca a cor.</summary>
    public static EditCommand SetColor(string name, string color) =>
        new("edit.layerColor", d =>
        {
            if (Find(d, name) is not { } layer || string.Equals(layer.Color, color, StringComparison.OrdinalIgnoreCase))
                return d;
            if (!IsColor(color))
                throw new InvalidOperationException("layers.error.color");
            return d with { Layers = d.Layers.Replace(layer, layer with { Color = color.ToUpperInvariant() }) };
        }, name);

    /// <summary>Mostra ou esconde a camada (fica gravado no arquivo, como no núcleo).</summary>
    public static EditCommand SetVisible(string name, bool visible) =>
        new(visible ? "edit.showLayer" : "edit.hideLayer", d =>
            Find(d, name) is { } layer && layer.Visible != visible
                ? d with { Layers = d.Layers.Replace(layer, layer with { Visible = visible }) }
                : d, name);

    /// <summary>Mostra todas as camadas.</summary>
    public static EditCommand ShowAll() =>
        new("edit.showAllLayers", d => d.Layers.All(l => l.Visible)
            ? d
            : d with { Layers = d.Layers.Select(l => l with { Visible = true }).ToImmutableList() });

    /// <summary>Apaga a camada; os objetos ficam no modelo, sem camada.</summary>
    public static EditCommand Delete(string name) =>
        new("edit.deleteLayer", d =>
        {
            if (Find(d, name) is not { } layer)
                return d;
            return d with
            {
                Layers = d.Layers.Remove(layer),
                LayerAssignments = d.LayerAssignments.RemoveRange(
                    d.LayerAssignments.Where(kv => string.Equals(kv.Value, layer.Name, StringComparison.OrdinalIgnoreCase)).Select(kv => kv.Key)),
            };
        }, name);

    /// <summary>
    /// Põe os nós e as barras da seleção na camada (nula tira de qualquer camada). Os apoios dos nós vão junto.
    /// </summary>
    public static EditCommand Assign(SelectionSet selection, string? name) =>
        new(name is null ? "edit.clearLayer" : "edit.assignLayer", d =>
        {
            string? layer = null;
            if (name is not null)
                layer = (Find(d, name) ?? throw new InvalidOperationException("layers.error.missing")).Name;
            var b = d.LayerAssignments.ToBuilder();
            void Set(LayerTarget t, int id)
            {
                if (layer is null)
                    b.Remove((t, id));
                else
                    b[(t, id)] = layer;
            }

            foreach (var id in selection.Nodes.Where(d.Nodes.ContainsKey))
            {
                Set(LayerTarget.Node, id);
                if (d.Supports.ContainsKey(id))
                    Set(LayerTarget.Support, id);
            }

            foreach (var id in selection.Members.Where(d.Members.ContainsKey))
                Set(LayerTarget.Member, id);
            var result = b.ToImmutable();
            return result.Count == d.LayerAssignments.Count && result.All(kv => d.LayerAssignments.TryGetValue(kv.Key, out var v) && v == kv.Value)
                ? d
                : d with { LayerAssignments = result };
        }, selection.Count, name ?? "");

    /// <summary>
    /// Tira as ligações de objetos que não existem mais (ou apoios que saíram). Chamado ao apagar, para que um objeto
    /// novo com o número de um apagado não herde a camada.
    /// </summary>
    public static ImmutableDictionary<(LayerTarget Target, int Id), string> Prune(ModelDocument d)
    {
        bool Alive((LayerTarget Target, int Id) k) => k.Target switch
        {
            LayerTarget.Node => d.Nodes.ContainsKey(k.Id),
            LayerTarget.Member => d.Members.ContainsKey(k.Id),
            LayerTarget.Shell => d.Shells.ContainsKey(k.Id),
            LayerTarget.Support => d.Supports.ContainsKey(k.Id),
            LayerTarget.Plate => d.Plates.ContainsKey(k.Id),
            LayerTarget.LoadPanel => d.LoadPanels.ContainsKey(k.Id),
            _ => false,
        };
        var dead = d.LayerAssignments.Keys.Where(k => !Alive(k)).ToList();
        return dead.Count == 0 ? d.LayerAssignments : d.LayerAssignments.RemoveRange(dead);
    }
}
