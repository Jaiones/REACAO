using Reacao.Codes;
using Reacao.Codes.Concrete.Foundations;
using Reacao.Codes.Design;
using Reacao.Core.Model;
using Reacao.Solver;

namespace Reacao.Editor.Results;

/// <summary>Sapata corrida verificada: o registro, com a espessura e o comprimento da parede, e o resultado.</summary>
public sealed record StripFootingCheck(StripFooting Footing, MemberCheckResult Result);

/// <summary>Sapatas corridas gravadas (formato 69) verificadas por <see cref="FoundationDesigner.Strip"/>, para a janela, o memorial e o assistente.</summary>
public static class StripFootingChecks
{
    public static IReadOnlyList<StripFootingCheck> Run(StructuralModel model, ResultSet? set)
    {
        ArgumentNullException.ThrowIfNull(model);
        return model.StripFootings.OrderBy(f => f.Id).Select(f => new StripFootingCheck(f.On(model), One(model, set, f))).ToList();
    }

    public static MemberCheckResult One(StructuralModel model, ResultSet? set, StripFooting f)
    {
        ArgumentNullException.ThrowIfNull(model);
        ArgumentNullException.ThrowIfNull(f);
        return Loads(model, set, f) is { Count: > 0 } loads
            ? FoundationDesigner.Strip(f.On(model), loads, FoundationChecks.Criteria(model.DesignCriteria), FoundationChecks.HasSeismic(model))
            : new(f.Id, null, [], [new(CriteriaIssueKind.Error, "SEM_REACAO", $"Sem reações na base da parede {f.Wall}: dê apoio aos dois nós das pontas da base dela e calcule.")]);
    }

    /// <summary>A menor sapata que atende com as cargas de <see cref="Loads"/>, com as barras; nula sem cargas ou sem solução.</summary>
    public static StripFooting? Size(StructuralModel model, ResultSet? set, StripFooting f)
    {
        ArgumentNullException.ThrowIfNull(model);
        ArgumentNullException.ThrowIfNull(f);
        return Loads(model, set, f) is { Count: > 0 } loads
            ? FoundationDesigner.SizeStrip(f.On(model), loads, FoundationChecks.Criteria(model.DesignCriteria), FoundationChecks.HasSeismic(model)) : null;
    }

    /// <summary>
    /// Esforços no topo da sapata, no comprimento inteiro. Carga digitada: G + Q em serviço e 1,4·(G + Q) no último (ABNT NBR 8681:2025).
    /// Parede do modelo: as reações dos nós da base dela em cada combinação, com os momentos em torno do centro da base; nó que é canto de
    /// outra parede de concreto divide a reação entre elas, e o que já tem fundação própria fica com ela. Vazia sem reação.
    /// </summary>
    public static IReadOnlyList<FoundationLoad> Loads(StructuralModel model, ResultSet? set, StripFooting f)
    {
        ArgumentNullException.ThrowIfNull(model);
        ArgumentNullException.ThrowIfNull(f);
        if (f.Wall is null)
        {
            var n = (f.Dead + f.Live) * f.Length;
            return n > 0 ? [new("G + Q", false, n), new("1,4·(G + Q)", true, 1.4 * n)] : [];
        }

        if (model.Plates.FirstOrDefault(p => p.Id == f.Wall) is not { } wall || set?.Plumb is not { } solved)
            return [];
        var (a, b) = StripFooting.BaseOf(wall);
        var along = (b - a) * (1 / (b - a).Length);
        var across = new Vector3(-along.Y, along.X, 0);
        var center = (a + b) * 0.5;
        var walls = model.Plates.Where(SlabChecks.IsConcreteWall).Select(StripFooting.BaseOf).ToList();
        var founded = model.Foundations.SelectMany(x => x.Columns).Select(c => c.Node).ToHashSet();
        var nodes = solved.Supports.Select(s => s.Node).Where(n => !founded.Contains(n.Id) && On(n, (a, b)))
            .Select(n => (n.Id, At: new Vector3(n.X, n.Y, n.Z) - center, Share: 1.0 / Math.Max(1, walls.Count(w => On(n, w))))).ToList();
        if (nodes.Count == 0)
            return [];
        var increase = FoundationChecks.Criteria(model.DesignCriteria).WindSoilIncrease;
        var list = new List<FoundationLoad>();
        foreach (var c in new ResultDesignForces(set).Combinations)
        {
            if (set.States.FirstOrDefault(s => s.Name == c.Name)?.State is not { } state)
                continue;
            var (n, ma, mb, ha, hb) = (0.0, 0.0, 0.0, 0.0, 0.0);
            foreach (var (id, at, share) in nodes)
            {
                SupportReaction r;
                try { r = state.Reaction(id); }
                catch (KeyNotFoundException) { continue; }

                // A parede age na sapata com o oposto da reação, como em FoundationChecks; a reação fora do centro dá momento.
                n += share * r.Fz;
                ma += share * (-r.My * across.X + r.Mx * across.Y + r.Fz * Vector3.Dot(at, across));
                mb += share * (-r.My * along.X + r.Mx * along.Y + r.Fz * Vector3.Dot(at, along));
                ha -= share * (r.Fx * across.X + r.Fy * across.Y);
                hb -= share * (r.Fx * along.X + r.Fy * along.Y);
            }

            list.Add(new FoundationLoad(c.Name, c.Ultimate, n, ma, mb, ha, hb) { SoilFactor = c.Ultimate ? 1 : FoundationChecks.SoilFactor(model, c.Name, increase) });
        }

        return list;
    }

    /// <summary>Nós apoiados do modelo que ficam na base de uma parede com sapata corrida, com o número dela: têm fundação.</summary>
    public static IReadOnlyDictionary<int, int> FoundedNodes(StructuralModel model)
    {
        ArgumentNullException.ThrowIfNull(model);
        var found = new Dictionary<int, int>();
        foreach (var f in model.StripFootings)
        {
            if (model.Plates.FirstOrDefault(p => p.Id == f.Wall) is not { } wall)
                continue;
            var line = StripFooting.BaseOf(wall);
            foreach (var s in model.Supports.Where(s => On(s.Node, line)))
                found.TryAdd(s.Node.Id, f.Id);
        }

        return found;
    }

    private static bool On(Node n, (Vector3 From, Vector3 To) line)
    {
        var (p, ab) = (new Vector3(n.X, n.Y, n.Z), line.To - line.From);
        var t = Vector3.Dot(p - line.From, ab) / Vector3.Dot(ab, ab);
        return t is >= -1e-6 and <= 1 + 1e-6 && (line.From + ab * t - p).Length < 1e-3;
    }
}
