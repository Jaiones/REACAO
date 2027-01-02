using System.Collections.Immutable;
using Reacao.Core.Model;
using Reacao.Editor.Catalog;
using Reacao.Editor.Document;
using Reacao.Editor.Scene;

namespace Reacao.Editor.Editing;

/// <summary>Lança os itens da biblioteca de cargas na seleção e identifica as cargas já lançadas (ADR 0297).</summary>
public static class LoadLibraryEdits
{
    /// <summary>
    /// Elementos da seleção que recebem a carga: em linha, as barras não verticais; por área, as lajes e os panos (o pano em pé
    /// só recebe carga permanente, como a telha do fechamento).
    /// </summary>
    public static SelectionSet Targets(ModelDocument d, SelectionSet selection, bool line, bool variable) => line
        ? SelectionSet.Of(members: selection.Members.Where(id => d.Members.TryGetValue(id, out var m) && Run(m) > 1e-6))
        : SelectionSet.Of(plates: selection.Plates.Where(id => d.Plates.TryGetValue(id, out var p) && p.Kind == PlateKind.Slab),
            panels: selection.Panels.Where(id => d.LoadPanels.TryGetValue(id, out var p) && (!variable || !Upright(p.Outline))));

    /// <summary>
    /// Lança o item (para baixo) nos elementos da seleção, no caso dado ou, com <paramref name="caseKey"/> nulo, num caso novo
    /// com o nome dado. Com <paramref name="replace"/>, sai antes a carga vertical do mesmo tipo que o caso já tem neles.
    /// </summary>
    public static EditCommand Apply(LoadItem item, bool line, double factor, int? caseKey, string newCase, SelectionSet selection, bool replace) =>
        new("edit.applyLibraryLoad", d =>
        {
            var on = Targets(d, selection, line, item.Variable);
            if (on.IsEmpty || !item.Fits(line) || !(factor > 0 && double.IsFinite(factor)))
                return d;
            var key = caseKey ?? d.NextLoadCaseKey;
            if (caseKey is null)
                d = PropertyEdits.AddLoadCase(newCase, item.Variable ? LoadNature.Variable : LoadNature.Permanent).Apply(d);
            var i = d.LoadCases.FindIndex(c => c.Key == key);
            if (i < 0)
                return d;
            var source = item.Source(item.NeedsFactor(line) ? factor : 1);
            var q = -source.Expected;
            IEnumerable<object> made =
            [
                .. on.Members.Select(id => new MemberUniformLoad(d.Members[id], LoadDirection.GlobalZ, q) { Source = source }),
                .. on.Plates.Select(id => new PlatePressure(id, q, ShellLoadDirection.GlobalZ) { Source = source }),
                .. on.Panels.Select(id => new PanelLoad(id, q) { Source = source }),
            ];
            var c = d.LoadCases[i];
            var kept = replace ? c.Loads.RemoveAll(l => l switch
            {
                MemberUniformLoad { Direction: LoadDirection.GlobalZ } m => on.Members.Contains(m.Member.Id),
                PlatePressure { Direction: ShellLoadDirection.GlobalZ, Gradient: null } p => on.Plates.Contains(p.Plate),
                PanelLoad { Direction: LoadDirection.GlobalZ } p => on.Panels.Contains(p.Panel),
                _ => false,
            }) : c.Loads;
            return d with { LoadCases = d.LoadCases.SetItem(i, c with { Loads = kept.AddRange(made) }) };
        }, selection.Count);

    /// <summary>
    /// Diz de que item da biblioteca são cargas já lançadas, sem mudar o valor delas. Na viga e no peso por volume o fator (altura
    /// ou espessura) sai do valor lançado; nas lajes o valor diferente da tabela aparece na conferência.
    /// </summary>
    public static EditCommand Identify(IReadOnlyCollection<object> loads, LoadItem item) =>
        LoadEdits.Change(loads, l =>
        {
            LoadSource? Of(double value, bool line) => !item.Fits(line) ? null
                : item.Source(item.NeedsFactor(line) ? Math.Round(Math.Abs(value) / item.Value, 3) : 1);
            return l switch
            {
                MemberUniformLoad x when Of(x.Value, true) is { } s => x with { Source = s },
                MemberDistributedLoad x when Of(x.StartValue, true) is { } s => x with { Source = s },
                PlateLineLoad x when Of(x.Value, true) is { } s => x with { Source = s },
                PlatePressure x when Of(x.Value, false) is { } s => x with { Source = s },
                PanelLoad x when Of(x.Value, false) is { } s => x with { Source = s },
                _ => l,
            };
        }) with { NameKey = "edit.identifyLoads" };

    /// <summary>Comprimento da barra em planta (m).</summary>
    internal static double Run(Member m) => Math.Sqrt(Math.Pow(m.End.X - m.Start.X, 2) + Math.Pow(m.End.Y - m.Start.Y, 2));

    internal static bool Upright(IReadOnlyList<Vector3> outline) => Math.Abs(PlaneGeometry.Normal(outline).Z) < 0.05;
}
