using System.Collections.Immutable;
using Reacao.Core.Model;
using Reacao.Editor.Document;
using Reacao.Editor.Scene;

namespace Reacao.Editor.Editing;

/// <summary>
/// Panos de carga (formato 7, ADR 0050; tela na ADR 0031): região plana sem rigidez que leva a carga por área às barras
/// do seu plano, em uma ou duas direções. O pano fica no documento; a carga fica em cada caso (<see cref="PanelLoad"/>).
/// A distribuição às barras é do núcleo e acontece no Calcular (modelo de análise).
/// </summary>
public static class PanelEdits
{
    private static Vector3 V(Vec3 p) => new(p.X, p.Y, p.Z);

    /// <summary>Pano como o núcleo o quer, para conferir antes de criar.</summary>
    public static LoadPanel Make(int id, IReadOnlyList<Vec3> outline, PanelDistribution distribution, Vec3? span) =>
        new(id, outline.Select(V).ToList(), distribution) { SpanDirection = distribution == PanelDistribution.OneWay && span is { } s ? V(s) : null };

    /// <summary>Problemas do pano (regras do núcleo), vazio quando serve.</summary>
    public static IReadOnlyList<string> Problems(IReadOnlyList<Vec3> outline, PanelDistribution distribution, Vec3? span) =>
        outline.Count < 3 ? ["O pano precisa de pelo menos três cantos."] : Make(0, outline, distribution, span).Validate();

    /// <summary>Cria o pano e, se houver valor, a carga dele no caso indicado (uma edição).</summary>
    public static EditCommand Add(IReadOnlyList<Vec3> outline, PanelDistribution distribution, Vec3? span, int? caseKey, double value) =>
        new("edit.addPanel", d =>
        {
            var id = d.LoadPanels.IsEmpty ? 1 : d.LoadPanels.Keys.Max() + 1;
            var panel = Make(id, outline, distribution, span);
            if (panel.Validate() is { Count: > 0 } p)
                throw new InvalidOperationException(p[0]);
            var next = d with { LoadPanels = d.LoadPanels.Add(id, panel) };
            return caseKey is { } k && value != 0 ? AddLoadTo(next, k, id, value) : next;
        }, outline.Count);

    /// <summary>
    /// Carga do pano no caso (kN/m² numa direção global: Z por padrão, negativa para baixo; X ou Y para vento numa
    /// parede, com o sinal dando o sentido), somada às que já houver.
    /// </summary>
    public static EditCommand AddLoad(int panelId, int caseKey, double value, LoadDirection direction = LoadDirection.GlobalZ) =>
        AddLoad([panelId], caseKey, value, direction);

    /// <summary>A mesma carga em vários panos, num passo de desfazer (as duas águas da cobertura de uma vez).</summary>
    public static EditCommand AddLoad(IReadOnlyCollection<int> panelIds, int caseKey, double value, LoadDirection direction = LoadDirection.GlobalZ) =>
        new("edit.addPanelLoad", d => value == 0 ? d
            : panelIds.Where(d.LoadPanels.ContainsKey).Aggregate(d, (x, id) => AddLoadTo(x, caseKey, id, value, direction)), panelIds.Count);

    /// <summary>Inverte o sentido da carga de pano na posição <paramref name="index"/> do caso.</summary>
    public static EditCommand FlipLoad(int caseKey, int index) =>
        new("edit.flipPanelLoad", d =>
        {
            var i = d.LoadCases.FindIndex(c => c.Key == caseKey);
            if (i < 0 || index < 0 || index >= d.LoadCases[i].Loads.Count || d.LoadCases[i].Loads[index] is not PanelLoad pl)
                return d;
            var c = d.LoadCases[i];
            return d with { LoadCases = d.LoadCases.SetItem(i, c with { Loads = c.Loads.SetItem(index, pl with { Value = -pl.Value }) }) };
        }, 1);

    /// <summary>Troca a distribuição dos panos (numa direção pede a direção do vão); conferida pelo núcleo.</summary>
    public static EditCommand SetDistribution(IReadOnlyCollection<int> ids, PanelDistribution distribution, Vec3? span) =>
        new("edit.panelDistribution", d =>
        {
            var panels = d.LoadPanels;
            foreach (var id in ids.Where(d.LoadPanels.ContainsKey))
            {
                var p = d.LoadPanels[id] with
                {
                    Distribution = distribution,
                    SpanDirection = distribution == PanelDistribution.OneWay && span is { } s ? V(s) : null,
                };
                if (p.Validate() is { Count: > 0 } errors)
                    throw new InvalidOperationException(errors[0]);
                panels = panels.SetItem(id, p);
            }

            return panels == d.LoadPanels ? d : d with { LoadPanels = panels };
        }, ids.Count);

    /// <summary>Carga dos panos no caso: troca as que houver por uma só, de valor <paramref name="value"/> (zero tira).</summary>
    public static EditCommand SetLoad(IReadOnlyCollection<int> ids, int caseKey, double value) =>
        new("edit.setPanelLoad", d =>
        {
            var i = d.LoadCases.FindIndex(c => c.Key == caseKey);
            if (i < 0)
                return d;
            var set = ids.Where(d.LoadPanels.ContainsKey).ToHashSet();
            var c = d.LoadCases[i];
            var loads = c.Loads.RemoveAll(l => l is PanelLoad pl && set.Contains(pl.Panel));
            if (value != 0)
                loads = loads.AddRange(set.Order().Select(id => (object)new PanelLoad(id, value)));
            return loads.SequenceEqual(c.Loads) ? d : d with { LoadCases = d.LoadCases.SetItem(i, c with { Loads = loads }) };
        }, ids.Count);

    /// <summary>Apaga o pano e as cargas dele em todos os casos.</summary>
    public static EditCommand Delete(int panelId) =>
        new("edit.deletePanel", d =>
        {
            if (!d.LoadPanels.ContainsKey(panelId))
                return d;
            return d with
            {
                LoadPanels = d.LoadPanels.Remove(panelId),
                LoadCases = d.LoadCases.Select(c => c with { Loads = c.Loads.RemoveAll(l => l is PanelLoad pl && pl.Panel == panelId) }).ToImmutableList(),
            };
        }, panelId);

    /// <summary>Soma das cargas do pano no caso (kN/m²).</summary>
    public static double LoadIn(ModelDocument d, int panelId, int caseKey) =>
        d.LoadCases.FirstOrDefault(c => c.Key == caseKey)?.Loads.OfType<PanelLoad>().Where(l => l.Panel == panelId).Sum(l => l.Value) ?? 0;

    /// <summary>Área do pano (m²), pelo vetor de Newell.</summary>
    public static double Area(LoadPanel p)
    {
        var n = Vector3.Zero;
        for (var i = 0; i < p.Outline.Count; i++)
        {
            var a = p.Outline[i];
            var b = p.Outline[(i + 1) % p.Outline.Count];
            n += Vector3.Cross(a, b);
        }

        return n.Length / 2;
    }

    private static ModelDocument AddLoadTo(ModelDocument d, int caseKey, int panelId, double value, LoadDirection direction = LoadDirection.GlobalZ)
    {
        var i = d.LoadCases.FindIndex(c => c.Key == caseKey);
        if (i < 0)
            return d;
        var c = d.LoadCases[i];
        return d with { LoadCases = d.LoadCases.SetItem(i, c with { Loads = c.Loads.Add(new PanelLoad(panelId, value, direction)) }) };
    }
}
