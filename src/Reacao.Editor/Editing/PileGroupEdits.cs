using Reacao.Core.Model;
using Reacao.Editor.Document;

namespace Reacao.Editor.Editing;

/// <summary>Estacas em grupo (formato 44, ADR 0268), com desfazer.</summary>
public static class PileGroupEdits
{
    /// <summary>Próximo número livre de grupo.</summary>
    public static int NextId(ModelDocument d) => d.PileGroups.Count == 0 ? 1 : d.PileGroups.Max(g => g.Id) + 1;

    /// <summary>
    /// Grava o grupo (troca o de mesmo número ou acrescenta) e põe nos nós a mola vertical de uma estaca isolada
    /// (<paramref name="vertical"/>, kN/m) e a horizontal, em X e Y. O resto do apoio de cada nó fica como estava; os nós
    /// saem dos outros grupos. Valores inválidos são recusados.
    /// </summary>
    public static EditCommand Set(PileGroup group, double vertical, double horizontal)
    {
        if (group.Validate() is { Count: > 0 } errors)
            throw new ArgumentException(string.Join(Environment.NewLine, errors));
        if (!(vertical > 0 && double.IsFinite(vertical) && horizontal >= 0 && double.IsFinite(horizontal)))
            throw new ArgumentException("A mola vertical da estaca precisa ser maior que zero, e a horizontal não pode ser negativa.");
        return new("edit.pileGroup", d =>
        {
            if (group.Nodes.FirstOrDefault(id => !d.Nodes.ContainsKey(id), -1) is var lost and >= 0)
                throw new ArgumentException($"O nó {lost} não existe.");
            var supports = d.Supports;
            foreach (var id in group.Nodes)
            {
                var old = supports.GetValueOrDefault(id);
                var fixes = old?.Fixes.ToArray() ?? new bool[6];
                var springs = old?.Springs.ToArray() ?? new double[6];
                (fixes[2], springs[2]) = (false, vertical);
                if (horizontal > 0) (fixes[0], fixes[1], springs[0], springs[1]) = (false, false, horizontal, horizontal);
                supports = supports.SetItem(id, new Support(d.Nodes[id], fixes, springs));
            }

            var others = d.PileGroups.Where(g => g.Id != group.Id).Select(g => g.Nodes.Any(group.Nodes.Contains) ? g with { Nodes = g.Nodes.Except(group.Nodes).ToList() } : g)
                .Where(g => g.Nodes.Count >= 2);
            return d with { Supports = supports, PileGroups = [.. others.Append(group).OrderBy(g => g.Id)] };
        }, group.Id);
    }

    /// <summary>Desfaz os grupos; as molas ficam, e passam a valer como independentes.</summary>
    public static EditCommand Remove(IReadOnlyCollection<int> ids) =>
        new("edit.removePileGroups", d => d with { PileGroups = d.PileGroups.RemoveAll(g => ids.Contains(g.Id)) }, ids.Count);
}
