using Reacao.Codes.Concrete;
using Reacao.Codes.Concrete.Beams;
using Reacao.Core.Model;
using Reacao.Core.Preprocessing;

namespace Reacao.Editor.Results;

/// <summary>
/// Estados-limites de serviço de uma laje maciça (19.3.1 e 19.3.2), por faixa de 1 m. Flecha em m: a elástica do cálculo
/// (maior deslocamento vertical dos nós da laje na quase permanente), corrigida pela rigidez de Branson e pela fluência.
/// Abertura de fissuras em m, na direção de maior momento positivo da frequente. Momentos em kN·m/m.
/// </summary>
public sealed record SlabServiceRow(int Plate, string Name, double Lx, double ElasticDeflection, double StiffnessFactor, double CreepFactor,
    double Deflection, double DeflectionLimit, double MaQuasiPermanent, double MaFrequent, double Diameter, double Wk, double WkLimit, string? Error)
{
    public bool Ok => Error is null && Deflection <= DeflectionLimit + 1e-12 && Wk <= WkLimit + 1e-12;
}

public static partial class SlabChecks
{
    /// <summary>
    /// Flecha (17.3.2.1, limite ℓx/250 da Tabela 13.3, aceitabilidade sensorial) e fissuração (17.3.3.2, limite da Tabela
    /// 13.4 pela agressividade) das lajes maciças, com as malhas adotadas (gravadas ou automáticas pela As das combinações
    /// últimas). Exige combinações quase permanente e frequente calculadas.
    /// shortcut: uma faixa de 1 m na direção de maior momento governa a correção da flecha inteira; a flecha inclui a das
    /// vigas de apoio (é o deslocamento total dos nós).
    /// </summary>
    public static IReadOnlyList<SlabServiceRow> Serviceability(StructuralModel document, ResultSet set)
    {
        var ultimate = Flexure(document, set).ToDictionary(r => r.Plate);
        return Reinforced(document).Select(p => ServiceOf(document, set, p, ultimate.GetValueOrDefault(p.Id))).ToList();
    }

    private static SlabServiceRow ServiceOf(StructuralModel document, ResultSet set, Plate plate, SlabFlexureRow? flexure)
    {
        var name = plate.Name ?? "";
        SlabServiceRow Fail(string error) => new(plate.Id, name, 0, 0, 0, 0, 0, 0, 0, 0, 0, 0, 0, error);
        if (flexure is not { Ok: true } || Fck(plate.Material) is not { } fck)
            return Fail(flexure?.Error ?? "Sem resultados.");
        var combos = document.Combinations.ToList();
        var quasi = combos.FirstOrDefault(c => c.Kind == CombinationKind.ServiceQuasiPermanent)?.Name;
        var frequent = combos.FirstOrDefault(c => c.Kind == CombinationKind.ServiceFrequent)?.Name;
        var qpState = set.States.FirstOrDefault(s => s.Name == quasi)?.State;
        var frState = set.States.FirstOrDefault(s => s.Name == frequent)?.State;
        if (qpState is null || frState is null)
            return Fail("Faltam as combinações quase permanente e frequente calculadas: gere as combinações de serviço e calcule de novo.");

        var first = (long)plate.Id * AnalysisModel.PlateShellBlock;
        var shells = set.Model!.Shells.Where(s => s.Id > first && s.Id <= first + AnalysisModel.PlateShellBlock).ToList();
        // Nas direções das barras. Laje sem nenhum lado paralelo a elas: a torção entra como em Wood e Armer, porque o maior
        // momento cai entre as duas direções.
        var (axisX, axisY, _) = plate.DesignAxes();
        var skew = !plate.Outline.Where((p, i) => (plate.Outline[(i + 1) % plate.Outline.Count] - p) is var side
            && Math.Min(Math.Abs(Vector3.Dot(side, axisX)), Math.Abs(Vector3.Dot(side, axisY))) <= 0.01 * side.Length).Any();
        double MaxPositive(Reacao.Solver.IResultState state, bool x) =>
            shells.Select(s => Along(state.Shell(s.Id), s, axisX)).Select(f => (x ? f.Mx : f.My) + (skew ? Math.Abs(f.Mxy) : 0)).DefaultIfEmpty(0).Max();
        var (qx, qy, fx, fy) = (MaxPositive(qpState, true), MaxPositive(qpState, false), MaxPositive(frState, true), MaxPositive(frState, false));
        var deflection = shells.SelectMany(s => s.Nodes).Select(n => Math.Abs(qpState.Displacement(n.Id).Uz)).DefaultIfEmpty(0).Max();

        var (bx, by, _, _) = ConcreteMemberDesigner.SlabLayers(document, plate.Id, (flexure.AsBottomX, flexure.AsBottomY, flexure.AsTopX, flexure.AsTopY));
        if (bx is null || by is null)
            return Fail("Laje sem malha inferior adotada.");
        var criteria = Criteria(document);
        var cover = criteria.NominalCover(ConcreteKind.Reinforced, CoverElement.Slab);
        var h = plate.Thickness;
        var concrete = new ConcreteDesignParameters(fck);
        var ecs = plate.Material.ElasticModulus;
        // Direção x por baixo (d maior), y por cima; governa a de maior momento quase permanente.
        var (layer, d, ma, mf) = qx >= qy ? (bx, h - cover - bx.Diameter / 2, qx, fx) : (by, h - cover - bx.Diameter - by.Diameter / 2, qy, fy);
        var stiffness = BeamDeflection.Stiffness(1, h, d, layer.AreaPerMeter, ma, concrete, ecs);
        var factor = ecs * stiffness.Ic / stiffness.EI;
        var creep = BeamDeflection.CreepFactor(criteria.LoadingAge / 30.0);
        var outline = plate.Outline;
        var lx = Math.Min(outline.Max(p => p.X) - outline.Min(p => p.X), outline.Max(p => p.Y) - outline.Min(p => p.Y));

        // Fissuras na direção de maior momento frequente; Acr até 7,5φ do eixo, sem passar da metade da altura (Figura 17.4).
        var (fl, fd, fm) = fx >= fy ? (bx, h - cover - bx.Diameter / 2, fx) : (by, h - cover - bx.Diameter - by.Diameter / 2, fy);
        var acr = Math.Min(h - fd + 7.5 * fl.Diameter, h / 2);
        var wk = fm <= 0 ? 0 : BeamCracking.Width(fl.Diameter, BeamCracking.SteelStress(1, fd, fl.AreaPerMeter, fm), fl.AreaPerMeter / acr, concrete).Wk;
        return new SlabServiceRow(plate.Id, name, lx, deflection, factor, creep, deflection * factor * (1 + creep), lx / 250,
            Math.Max(qx, qy), Math.Max(fx, fy), fl.Diameter, wk, BeamCracking.Limit(criteria.Exposure), null);
    }
}
