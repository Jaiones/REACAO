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
