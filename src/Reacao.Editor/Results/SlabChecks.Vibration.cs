using Reacao.Codes.Concrete;
using Reacao.Core.IO;
using Reacao.Core.Model;
using Reacao.Core.Preprocessing;
using Reacao.Solver;

namespace Reacao.Editor.Results;

/// <summary>Frequência natural vertical de uma laje com as vigas que a apoiam (ABNT NBR 6118:2023, 23.3), em Hz.</summary>
/// <param name="AtLeast">A laje não aparece em nenhum modo até <paramref name="Frequency"/>: a dela é maior.</param>
/// <param name="Critical">f_crit do critério (Tabela 23.1).</param>
/// <param name="Error">Por que não foi verificada; nulo se foi.</param>
public sealed record SlabFrequencyRow(int Plate, string Name, double Frequency, bool AtLeast, double Critical, string? Error)
{
    /// <summary>A frequência tem de passar de 1,2·f_crit (23.3).</summary>
    public double Limit => 1.2 * Critical;

    public bool Ok => Error is null && Frequency > Limit;
}

public static partial class SlabChecks
{
    /// <summary>
    /// Vibração do piso (23.3): cálculo modal de todos os pisos, com a massa da combinação frequente de maior carga vertical,
    /// Ecs, a rigidez de vigas e lajes reduzida pela fissuração que a verificação da flecha achou e os pilares parados no
    /// nível de cada piso (só a rotação deles participa). A frequência da laje é a do primeiro modo em que ela se move pelo
    /// menos metade do ponto que mais se move. Vazio sem a frequência crítica no critério.
    /// </summary>
    public static IReadOnlyList<SlabFrequencyRow> Vibration(StructuralModel document, IReadOnlyList<SlabServiceRow> service, IReadOnlyList<RibbedSlabRow> ribbed,
        ResultSet set, CancellationToken cancel = default)
    {
        var slabs = document.Plates.Where(p => p.Kind == PlateKind.Slab && ConcreteMemberDesigner.IsConcrete(p.Material)).OrderBy(p => p.Id)
            .Select(p => (Plate: p, Critical: Criteria(document, p).FloorFrequency)).Where(x => x.Critical is not null).ToList();
        if (slabs.Count == 0)
            return [];
        IReadOnlyList<SlabFrequencyRow> All(string error) => [.. slabs.Select(x => new SlabFrequencyRow(x.Plate.Id, NameOf(document, x.Plate), 0, false, x.Critical!.Value, error))];
        if (!document.Combinations.Any(c => c.Kind == CombinationKind.ServiceFrequent))
            return All("Vibração não verificada: falta a combinação frequente; gere as combinações de serviço.");
        // Sem a flecha não se sabe a fissuração: a laje fica sem verificação em vez de passar com a rigidez integral.
        var rows = service.Concat(ribbed.Select(r => r.Service).OfType<SlabServiceRow>()).ToList();
        var cracked = rows.Where(r => r is { Error: null, StiffnessFactor: > 0 }).GroupBy(r => r.Plate).ToDictionary(g => g.Key, g => g.Max(r => r.StiffnessFactor));
        var failed = rows.Where(r => r.Error is not null).Select(r => (r.Plate, r.Error)).Concat(ribbed.Where(r => r.Error is not null).Select(r => (r.Plate, r.Error)))
            .GroupBy(r => r.Plate).ToDictionary(g => g.Key, g => "Vibração não verificada: " + g.First().Error);
        try
        {
            var built = AnalysisModel.Build(FloorModel(document, set, cracked));
            var model = built.Model;
            HoldColumns(document, model);
            var masses = FrequentMasses(model);
            if (masses.Count == 0)
                return All("Vibração não verificada: a combinação frequente não tem carga vertical.");
            var options = new ModalOptions { MaterialMass = false, NodalMasses = masses };
            var nodes = built.PlateShells.ToDictionary(p => p.Key, p => p.Value.SelectMany(id => model.GetShell(id).Nodes).Select(n => n.Id).Distinct().ToList());
            var limit = 1.2 * slabs.Max(x => x.Critical!.Value);
            var found = new Dictionary<int, double>();
            double top = 0;
            for (var modes = 12; ; modes *= 2)
            {
                var result = ModalAnalysis.Run(model, modes, cancel, null, options);
                found.Clear();
                foreach (var (frequency, shape) in Groups(result.Modes))
                {
                    var peak = shape.Values.Max(u => Math.Max(u.Vertical, u.Horizontal));
                    foreach (var (plate, _) in slabs)
                        if (!found.ContainsKey(plate.Id) && nodes.TryGetValue(plate.Id, out var own)
                            && own.Max(n => shape.TryGetValue(n, out var u) ? u.Vertical : 0) >= 0.25 * peak)
                            found[plate.Id] = frequency;
                }

                top = result.Modes.Count == 0 ? 0 : result.Modes.Max(m => m.Frequency);
                if (found.Count == slabs.Count || top > limit || result.Modes.Count < modes || modes >= 200)
                    break;
            }

            return [.. slabs.Select(x => failed.TryGetValue(x.Plate.Id, out var why) ? new SlabFrequencyRow(x.Plate.Id, NameOf(document, x.Plate), 0, false, x.Critical!.Value, why)
                : found.TryGetValue(x.Plate.Id, out var f) ? new SlabFrequencyRow(x.Plate.Id, NameOf(document, x.Plate), f, false, x.Critical!.Value, null)
                : new(x.Plate.Id, NameOf(document, x.Plate), top, true, x.Critical!.Value, top > 1.2 * x.Critical!.Value ? null : "Vibração não verificada: a laje não apareceu nos modos calculados."))];
        }
        catch (Exception e) when (e is ArgumentException or InvalidOperationException or KeyNotFoundException or NotSupportedException)
        {
            return All("Vibração não verificada: " + e.Message);
        }
    }

    // Pisos iguais têm modos de frequência igual, e a base que o cálculo devolve mistura os pisos de qualquer jeito: a soma dos
    // quadrados das formas no grupo (0,2 % de diferença) não depende da mistura. Um modo sozinho é um grupo de um.
    private static IEnumerable<(double Frequency, Dictionary<int, (double Vertical, double Horizontal)> Shape)> Groups(IReadOnlyList<VibrationMode> modes)
    {
        var group = new List<VibrationMode>();
        foreach (var mode in modes.OrderBy(m => m.Frequency))
        {
            if (group.Count > 0 && mode.Frequency > 1.002 * group[0].Frequency)
            {
                yield return Sum();
                group.Clear();
            }

            group.Add(mode);
        }

        if (group.Count > 0)
            yield return Sum();
        (double, Dictionary<int, (double, double)>) Sum() => (group[0].Frequency, group.SelectMany(m => m.Shape).GroupBy(n => n.Key)
            .ToDictionary(g => g.Key, g => (g.Sum(n => n.Value.Uz * n.Value.Uz), g.Sum(n => n.Value.Ux * n.Value.Ux + n.Value.Uy * n.Value.Uy))));
    }

    // Cópia do projeto com a rigidez de serviço: Ecs·Ic dividido pelo fator de fissuração da flecha, no lugar dos fatores de 15.7.3.
    private static StructuralModel FloorModel(StructuralModel document, ResultSet set, IReadOnlyDictionary<int, double> cracked)
    {
        var copy = ModelFile.FromJson(ModelFile.ToJson(document), out _);
        foreach (var p in copy.Plates.ToList())
            copy.SetPlate(p with { StiffnessFactor = 1 / Math.Max(1, cracked.GetValueOrDefault(p.Id, 1)) });
        AnalysisRunner.AddFiller(copy);
        var beams = BeamCorrections(document, set, immediate: true);
        foreach (var m in copy.Members.Where(m => ConcreteMemberDesigner.IsConcrete(m.Material)).ToList())
            copy.ReplaceMember(m.WithModifiers(IsColumn(document, m) ? null
                : (m.Modifiers ?? new StiffnessModifiers()) with { BendingY = 1 / Math.Max(1, beams(m.Id) ?? 1), BendingZ = 1 }));
        return copy;
    }

    // Pilar que desce até um apoio (por outros pilares ou direto) segura o piso nas três translações; o que nasce em viga, só na horizontal.
    private static void HoldColumns(StructuralModel document, StructuralModel model)
    {
        var columns = document.Members.Where(m => Math.Abs(m.End.Z - m.Start.Z) > 0.9 * m.Length)
            .Select(m => m.Start.Z < m.End.Z ? (Low: m.Start.Id, High: m.End.Id) : (Low: m.End.Id, High: m.Start.Id)).ToList();
        var supported = model.Supports.Select(s => s.Node.Id).ToHashSet();
        var grounded = supported.ToHashSet();
        while (columns.Any(c => grounded.Contains(c.Low) && grounded.Add(c.High)))
        {
        }

        var tied = model.Diaphragms.SelectMany(d => d.Nodes).Select(n => n.Id).ToHashSet();
        foreach (var id in columns.SelectMany(c => new[] { c.Low, c.High }).Distinct().Where(id => !supported.Contains(id)))
            if ((!tied.Contains(id), grounded.Contains(id)) is var (side, down) && (side || down))
                model.AddSupport(new Support(model.GetNode(id), [side, side, down, false, false, false]));
    }

    private static IReadOnlyList<NodalMass> FrequentMasses(StructuralModel model)
    {
        var cases = new Dictionary<LoadCase, IReadOnlyList<NodalMass>>();
        IReadOnlyList<NodalMass> Of(LoadCase c) => cases.TryGetValue(c, out var m) ? m : cases[c] = MassSource.FromLoads(model, [(c, 1.0)], 9.80665);
        return model.Combinations.Where(c => c.Kind == CombinationKind.ServiceFrequent)
            .Select(c => (IReadOnlyList<NodalMass>)[.. c.Terms.Where(t => t.Factor > 0).SelectMany(t => Of(t.Case).Select(m => m with { Mass = m.Mass * t.Factor }))
                .GroupBy(m => m.Node.Id).Select(g => g.First() with { Mass = g.Sum(m => m.Mass) })])
            .MaxBy(m => m.Sum(x => x.Mass)) ?? [];
    }
}
