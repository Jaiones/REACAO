using System.Collections.Immutable;
using Reacao.Core.Model;
using Reacao.Editor.Document;

namespace Reacao.Editor.Editing;

/// <summary>Carga de um caso, pela posição na lista do caso (para apagar ou mostrar).</summary>
public sealed record LoadRef(int CaseKey, int Index, object Load);

/// <summary>
/// Cargas pela seleção (item 4 da segunda avaliação de 03/12, ADR 0028): listar, apagar e copiar entre casos as cargas
/// dos nós e barras selecionados, duplicar um caso, carga nodal com momentos e deslocamento prescrito nos apoios. As
/// cargas são as do núcleo; nada de tipo novo.
/// </summary>
public static class LoadEdits
{
    /// <summary>Verdadeiro se a carga age num nó ou numa barra da seleção.</summary>
    public static bool Touches(object load, SelectionSet selection) =>
        (ModelEdits.MemberOf(load) is { } m && selection.Members.Contains(m))
        || (ModelEdits.NodeOf(load) is { } n && selection.Nodes.Contains(n))
        || (load is PanelLoad p && selection.Panels.Contains(p.Panel))
        || (load is PlatePressure pp && selection.Plates.Contains(pp.Plate))
        || (load is PlateLineLoad pl && selection.Plates.Contains(pl.Plate))
        || (load is StairLoad st && selection.Stairs.Contains(st.Stair));

    /// <summary>Cargas nos elementos da seleção, num caso ou em todos (nulo).</summary>
    public static IReadOnlyList<LoadRef> On(ModelDocument d, SelectionSet selection, int? caseKey = null) =>
        d.LoadCases.Where(c => caseKey is null || c.Key == caseKey)
            .SelectMany(c => c.Loads.Select((l, i) => new LoadRef(c.Key, i, l)))
            .Where(r => Touches(r.Load, selection))
            .ToList();

    /// <summary>Apaga as cargas dos elementos selecionados, num caso ou em todos (nulo).</summary>
    public static EditCommand DeleteOn(SelectionSet selection, int? caseKey = null) =>
        new("edit.deleteLoadsOn", d =>
        {
            var changed = false;
            var cases = d.LoadCases.Select(c =>
            {
                if (caseKey is { } k && c.Key != k)
                    return c;
                var kept = c.Loads.RemoveAll(l => Touches(l, selection));
                if (kept.Count == c.Loads.Count)
                    return c;
                changed = true;
                return c with { Loads = kept };
            }).ToImmutableList();
            return changed ? d with { LoadCases = cases } : d;
        }, selection.Count);

    /// <summary>
    /// Muda cargas já lançadas, achadas pela referência (as selecionadas na vista): cada uma passa por
    /// <paramref name="change"/> (valor, direção) e, com <paramref name="toCase"/>, sai do seu caso e vai para o fim
    /// daquele. Tudo num passo do desfazer; nada muda se nenhuma carga mudou.
    /// </summary>
    public static EditCommand Change(IReadOnlyCollection<object> loads, Func<object, object>? change, int? toCase = null) =>
        new("edit.changeLoads", d =>
        {
            var picked = SelectionSet.LoadSet(loads);
            var moved = new List<object>();
            var changed = false;
            var cases = d.LoadCases.Select(c =>
            {
                if (!c.Loads.Any(picked.Contains))
                    return c;
                var list = ImmutableList.CreateBuilder<object>();
                foreach (var l in c.Loads)
                {
                    if (!picked.Contains(l))
                    {
                        list.Add(l);
                        continue;
                    }

                    var next = change?.Invoke(l) ?? l;
                    changed |= !Equals(next, l);
                    if (toCase is { } k && k != c.Key)
                    {
                        moved.Add(next);
                        changed = true;
                    }
                    else
                        list.Add(next);
                }

                return c with { Loads = list.ToImmutable() };
            }).ToImmutableList();
            if (moved.Count > 0 && cases.FindIndex(c => c.Key == toCase) is var i and >= 0)
                cases = cases.SetItem(i, cases[i] with { Loads = cases[i].Loads.AddRange(moved) });
            else if (moved.Count > 0)
                return d; // caso de destino não existe: nada muda
            return changed ? d with { LoadCases = cases } : d;
        }, loads.Count);

    /// <summary>
    /// Copia as cargas de um caso para outro: todas, ou só as dos elementos selecionados. As cargas já existentes no
    /// destino ficam (as copiadas se somam a elas).
    /// </summary>
    public static EditCommand CopyTo(int fromKey, int toKey, SelectionSet? selection = null) =>
        new("edit.copyLoads", d =>
        {
            if (fromKey == toKey || d.LoadCases.FirstOrDefault(c => c.Key == fromKey) is not { } from)
                return d;
            var i = d.LoadCases.FindIndex(c => c.Key == toKey);
            if (i < 0)
                return d;
            var loads = from.Loads.Where(l => selection is null || Touches(l, selection)).ToList();
            if (loads.Count == 0)
                return d;
            var to = d.LoadCases[i];
            return d with { LoadCases = d.LoadCases.SetItem(i, to with { Loads = to.Loads.AddRange(loads) }) };
        }, fromKey, toKey);

    /// <summary>Novo caso igual a outro (natureza, classes, peso próprio, descrição e cargas), logo depois dele.</summary>
    public static EditCommand Duplicate(int key, string name) =>
        new("edit.duplicateCase", d =>
        {
            var i = d.LoadCases.FindIndex(c => c.Key == key);
            if (i < 0)
                return d;
            var copy = d.LoadCases[i] with { Key = d.NextLoadCaseKey, Name = name, WindOrigin = null }; // a cópia é do usuário: o gerador de vento não a troca
            return d with { LoadCases = d.LoadCases.Insert(i + 1, copy), NextLoadCaseKey = d.NextLoadCaseKey + 1 };
        }, name);

    /// <summary>Carga nodal com forças (kN) e momentos (kN·m) nos eixos globais, em cada nó.</summary>
    public static EditCommand AddNodal(int caseKey, IReadOnlyCollection<int> nodeIds, double fx, double fy, double fz,
        double mx = 0, double my = 0, double mz = 0) =>
        new("edit.addNodalLoads", d =>
        {
            if (new[] { fx, fy, fz, mx, my, mz }.All(v => v == 0))
                return d;
            var loads = nodeIds.Where(d.Nodes.ContainsKey).Select(id => (object)new NodalLoad(d.Nodes[id], fx, fy, fz, mx, my, mz)).ToList();
            return Add(d, caseKey, loads);
        }, nodeIds.Count);

    /// <summary>
    /// Deslocamento prescrito (recalque) nos nós com apoio, nos eixos do apoio: translações em m, rotações em rad.
    /// Nós sem apoio ficam de fora (o núcleo só aceita o deslocamento imposto em apoio).
    /// </summary>
    public static EditCommand AddSupportDisplacements(int caseKey, IReadOnlyCollection<int> nodeIds, double ux, double uy, double uz,
        double rx = 0, double ry = 0, double rz = 0) =>
        new("edit.addSupportDisplacements", d =>
        {
            if (new[] { ux, uy, uz, rx, ry, rz }.All(v => v == 0))
                return d;
            var loads = nodeIds.Where(d.Supports.ContainsKey)
                .Select(id => (object)new SupportDisplacement(d.Nodes[id], ux, uy, uz, rx, ry, rz)).ToList();
            return Add(d, caseKey, loads);
        }, nodeIds.Count);

    private static ModelDocument Add(ModelDocument d, int caseKey, IReadOnlyList<object> loads)
    {
        var i = d.LoadCases.FindIndex(c => c.Key == caseKey);
        if (i < 0 || loads.Count == 0)
            return d;
        var c = d.LoadCases[i];
        return d with { LoadCases = d.LoadCases.SetItem(i, c with { Loads = c.Loads.AddRange(loads) }) };
    }
}
