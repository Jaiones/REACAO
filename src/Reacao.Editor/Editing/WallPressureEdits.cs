using System.Collections.Immutable;
using Reacao.Core.Model;
using Reacao.Editor.Document;

namespace Reacao.Editor.Editing;

/// <summary>
/// Empuxo de terra ou de água numa parede (formato 62, ADR 0286): p = K·(q + γ·h) a partir do nível, h a profundidade. Abaixo do lençol
/// a terra entra submersa e a água inteira, p = K·[q + γ·h − γw·h_w] + γw·h_w (Das, Fundamentos de Engenharia Geotécnica, empuxo em
/// repouso com nível d'água), com o mesmo γ acima e abaixo do lençol.
/// </summary>
/// <param name="K">Coeficiente de empuxo: em repouso, K0 = 1 − sen φ (Jaky), na parede que as lajes seguram; 1 na água.</param>
/// <param name="UnitWeight">Peso específico, kN/m³.</param>
/// <param name="Surcharge">Sobrecarga no terreno, kN/m².</param>
/// <param name="Level">Cota do nível da terra ou da água, m; nula = o topo de cada parede.</param>
/// <param name="WaterLevel">Cota do lençol, m; nula = sem lençol.</param>
/// <param name="Outward">Empurra para fora do prédio (água dentro de um reservatório), em vez de para dentro.</param>
public sealed record WallPressure(double K, double UnitWeight, double Surcharge = 0, double? Level = null, double? WaterLevel = null, bool Outward = false)
{
    public const double Water = 10;

    public string? Error() =>
        !double.IsFinite(K) || K <= 0 || K > 1.5 ? "wallPressure.error.k"
        : !double.IsFinite(UnitWeight) || UnitWeight <= 0 || UnitWeight > 30 || WaterLevel is not null && UnitWeight <= Water ? "wallPressure.error.weight"
        : !double.IsFinite(Surcharge) || Surcharge < 0 ? "wallPressure.error.surcharge"
        : Level is { } l && !double.IsFinite(l) || WaterLevel is { } w && !double.IsFinite(w) ? "wallPressure.error.level" : null;

    /// <summary>
    /// As cargas nas paredes dadas. O sentido sai do centro, em planta, dos nós e das placas do modelo. A parede que passa pelo centro
    /// (uma cortina sozinha) recebe no sentido da normal, e o de fora se inverte na lista de cargas dela.
    /// </summary>
    public IReadOnlyList<PlatePressure> Loads(ModelDocument d, IEnumerable<int> walls)
    {
        var points = d.Nodes.Values.Select(n => (n.X, n.Y)).Concat(d.Plates.Values.SelectMany(p => p.Outline).Select(v => (v.X, v.Y))).ToList();
        var (cx, cy) = ((points.Min(p => p.X) + points.Max(p => p.X)) / 2, (points.Min(p => p.Y) + points.Max(p => p.Y)) / 2);
        var list = new List<PlatePressure>();
        foreach (var plate in walls.Distinct().Order().Select(id => d.Plates[id]))
        {
            var (normal, at) = (PlaneGeometry.Normal(plate.Outline), plate.Outline[0]);
            var sign = (normal.X * (cx - at.X) + normal.Y * (cy - at.Y) < -1e-6 ? -1 : 1) * (Outward ? -1 : 1);
            var top = Level ?? plate.Outline.Max(v => v.Z);
            list.Add(new PlatePressure(plate.Id, sign * K * Surcharge) { Gradient = sign * K * UnitWeight, Surface = top });
            if (WaterLevel is { } w && K < 1 && Math.Min(w, top) > plate.Outline.Min(v => v.Z))
                list.Add(new PlatePressure(plate.Id, 0) { Gradient = sign * (1 - K) * Water, Surface = Math.Min(w, top) });
        }

        return list;
    }
}

public static class WallPressureEdits
{
    /// <summary>
    /// Põe o empuxo nas paredes, no caso <paramref name="caseName"/> (criado como permanente, se faltar). Aplicar de novo troca o empuxo
    /// dessas paredes no caso; as outras cargas ficam.
    /// </summary>
    public static EditCommand Put(IReadOnlyCollection<int> plates, string caseName, WallPressure pressure) =>
        new("edit.wallPressure", d =>
        {
            var walls = plates.Where(id => d.Plates.TryGetValue(id, out var p) && p.Kind == PlateKind.Wall).ToHashSet();
            if (walls.Count == 0 || caseName.Trim().Length == 0 || pressure.Error() is not null)
                return d;
            var i = d.LoadCases.FindIndex(c => string.Equals(c.Name, caseName.Trim(), StringComparison.OrdinalIgnoreCase));
            if (i < 0)
            {
                i = d.LoadCases.Count;
                d = d with
                {
                    LoadCases = d.LoadCases.Add(new LoadCaseEntry(d.NextLoadCaseKey, caseName.Trim(), false, 1.0, ImmutableList<object>.Empty) { Nature = LoadNature.Permanent }),
                    NextLoadCaseKey = d.NextLoadCaseKey + 1,
                };
            }

            var c = d.LoadCases[i];
            return d with
            {
                LoadCases = d.LoadCases.SetItem(i, c with
                {
                    Loads = c.Loads.RemoveAll(l => l is PlatePressure { Gradient: not null } p && walls.Contains(p.Plate)).AddRange(pressure.Loads(d, walls)),
                }),
            };
        }, plates.Count);
}
