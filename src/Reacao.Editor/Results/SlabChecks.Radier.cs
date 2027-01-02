using Reacao.Codes.Concrete;
using Reacao.Codes.Concrete.Foundations;
using Reacao.Core.Model;
using Reacao.Core.Preprocessing;

namespace Reacao.Editor.Results;

/// <summary>Tensão no solo de um radier nas combinações de serviço.</summary>
/// <param name="Pressure">Maior tensão, k·w no nó que mais recalca, kN/m².</param>
/// <param name="X">Onde ela aparece, m.</param>
/// <param name="Limit">Tensão admissível com o acréscimo do vento, quando houver, kN/m².</param>
/// <param name="Settlement">Maior recalque, m.</param>
/// <param name="Contact">Menor fração da base em contato com o solo.</param>
/// <param name="Error">Por que não foi verificado; nulo se foi.</param>
public sealed record RaftSoilRow(int Plate, string Name, double Pressure, double X, double Y, string Combination, double Limit, double Settlement,
    double Contact, string ContactCombination, string? Error)
{
    public double Utilization => Pressure / Limit;

    public bool PressureOk => Utilization <= 1 + 1e-9;

    /// <summary>Área comprimida de pelo menos 2/3 da base (ABNT NBR 6122:2019, 7.6.2).</summary>
    public bool ContactOk => Contact >= SpreadFooting.MinimumContact - 1e-9;

    public bool Ok => Error is null && PressureOk && ContactOk;
}

public static partial class SlabChecks
{
    /// <summary>De onde vem o coeficiente de reação do radier, para o memorial: o da tabela pela tensão admissível ou o digitado.</summary>
    public static string SoilModulusOrigin(Plate plate) =>
        plate.SoilPressure is not { } allowable || SoilSubgrade.Modulus(allowable) is not { } table ? "digitado"
        : Math.Abs(plate.FoundationModulus!.Value - table) <= 0.005 * table ? "tabela pela σadm"
        : string.Create(System.Globalization.CultureInfo.GetCultureInfo("pt-BR"), $"digitado (a tabela pela σadm dá {table:0})");

    /// <summary>
    /// N médio e tensão admissível (kN/m²) pela sondagem guardada nos blocos sobre estacas, com o radier na superfície do terreno: a menor das
    /// sondagens. Nulo sem sondagem que sirva.
    /// </summary>
    public static (double N, double Allowable)? SoilFromBorings(IEnumerable<Foundation> foundations, Plate plate)
    {
        ArgumentNullException.ThrowIfNull(foundations);
        ArgumentNullException.ThrowIfNull(plate);
        var width = Math.Min(plate.Outline.Max(p => p.X) - plate.Outline.Min(p => p.X), plate.Outline.Max(p => p.Y) - plate.Outline.Min(p => p.Y));
        var borings = foundations.Select(f => f.Pile?.Spt).OfType<IReadOnlyList<SptReading>>().Select(s => SoilSubgrade.FromSpt(s, width)).ToList();
        return borings.Count == 0 || borings.Any(b => b is null) ? null : borings.MinBy(b => b!.Value.Allowable);
    }

    // Pressão média do solo nas cascas a até reach da face do pilar, menos o peso e as cargas delas na combinação (todas como se descessem), kN/m².
    private static double NetSoilPressure(ResultSet set, string combination, IReadOnlyList<Plate> plates, Func<Vector3, (double X, double Y)> plan,
        double c1, double c2, double reach, Node column)
    {
        var model = set.Plumb!;
        if (set.States.FirstOrDefault(s => s.Name == combination && s.Kind == ResultKind.Combination)?.State is not { } state
            || model.Combinations.FirstOrDefault(c => c.Name == combination) is not { } factors)
            return 0;
        var modulus = plates.Min(p => p.FoundationModulus!.Value);
        var near = new HashSet<int>();
        double soil = 0, area = 0, load = 0;
        var merged = LoadCase.FromCombination(factors);
        foreach (var s in model.Shells.Where(s => plates.Any(p => s.Id > (long)p.Id * AnalysisModel.PlateShellBlock && s.Id <= (long)p.Id * AnalysisModel.PlateShellBlock + AnalysisModel.PlateShellBlock)))
        {
            var (x, y) = plan(s.LocalAxes().Center);
            if (Math.Sqrt(Math.Pow(Math.Max(Math.Abs(x) - c1 / 2, 0), 2) + Math.Pow(Math.Max(Math.Abs(y) - c2 / 2, 0), 2)) > reach && s.Nodes.All(n => n.Id != column.Id))
                continue;
            near.Add(s.Id);
            area += s.Area;
            soil += modulus * Math.Max(-s.Nodes.Average(n => state.Displacement(n.Id).Uz), 0) * s.Area;
            load += merged.IncludeSelfWeight ? Math.Abs(merged.SelfWeightFactor) * s.Thickness * s.Material.UnitWeight * s.Area : 0;
        }

        if (area == 0)
            return 0;
        load += merged.ShellPressures.Where(l => near.Contains(l.Shell.Id)).Sum(l => Math.Abs(l.NodeValues?.MaxBy(Math.Abs) ?? l.Value) * l.Shell.Area)
            + merged.ShellPointLoads.Where(l => near.Contains(l.Shell.Id)).Sum(l => Math.Abs(l.Force.Z));
        return Math.Max(soil - load, 0) / area;
    }

    /// <summary>
    /// Radiers (<see cref="Plate.FoundationModulus"/>): maior tensão no solo contra a admissível e área comprimida da base em cada
    /// combinação de serviço, com os deslocamentos do cálculo (base de Winkler, p = k·w).
    /// </summary>
    public static IReadOnlyList<RaftSoilRow> RaftSoil(StructuralModel document, ResultSet set)
    {
        ArgumentNullException.ThrowIfNull(document);
        ArgumentNullException.ThrowIfNull(set);
        var rafts = document.Plates.Where(p => p.FoundationModulus is not null).OrderBy(p => p.Id).ToList();
        if (rafts.Count == 0 || set.Plumb is not { } model)
            return [];
        var ultimate = new ResultDesignForces(set).Combinations.Where(c => c.Ultimate).Select(c => c.Name).ToHashSet();
        var service = set.States.Where(s => s.Kind == ResultKind.Combination && s.State is not null && !ultimate.Contains(s.Name)).ToList();
        var increase = FoundationChecks.Criteria(document.DesignCriteria).WindSoilIncrease;
        return rafts.Select(plate =>
        {
            var name = plate.Name ?? "";
            if (service.Count == 0)
                return new RaftSoilRow(plate.Id, name, 0, 0, 0, "", plate.SoilPressure ?? 0, 0, 0, "", "Sem combinação de serviço: a tensão no solo não foi verificada.");
            var first = (long)plate.Id * AnalysisModel.PlateShellBlock;
            var shells = model.Shells.Where(s => s.Id > first && s.Id <= first + AnalysisModel.PlateShellBlock).ToList();
            var nodes = shells.SelectMany(s => s.Nodes).DistinctBy(n => n.Id).ToList();
            if (nodes.Count == 0)
                return new RaftSoilRow(plate.Id, name, 0, 0, 0, "", plate.SoilPressure ?? 0, 0, 0, "", "Sem resultado da laje: calcule de novo.");
            var rows = service.Select(s =>
            {
                var w = nodes.ToDictionary(n => n.Id, n => -s.State!.Displacement(n.Id).Uz);
                var deepest = nodes.MaxBy(n => w[n.Id])!;
                var contact = shells.Sum(e => e.Area * e.Nodes.Count(n => w[n.Id] > 0) / e.Nodes.Count) / shells.Sum(e => e.Area);
                return (s.Name, At: deepest, W: Math.Max(w[deepest.Id], 0), Contact: contact, Factor: FoundationChecks.SoilFactor(document, s.Name, increase));
            }).ToList();
            // Governa a maior razão tensão/admissível: a combinação de vento pode ter a maior tensão e folga maior.
            var worst = rows.MaxBy(r => r.W / r.Factor);
            var lifted = rows.MinBy(r => r.Contact);
            return new RaftSoilRow(plate.Id, name, plate.FoundationModulus!.Value * worst.W, worst.At.X, worst.At.Y, worst.Name, (plate.SoilPressure ?? 0) * worst.Factor,
                rows.Max(r => r.W), lifted.Contact, lifted.Name,
                plate.SoilPressure is null ? "Sem tensão admissível do solo na laje: a tensão no solo não foi verificada." : null);
        }).ToList();
    }
}
