using Reacao.Codes.Concrete;
using Reacao.Codes.Concrete.Foundations;
using Reacao.Codes.Design;
using Reacao.Core.Model;
using Reacao.Solver;

namespace Reacao.Editor.Results;

/// <summary>Fundação gravada verificada: o registro, o nó do primeiro pilar e o resultado com verificações e notas.</summary>
public sealed record FoundationCheck(Foundation Foundation, int Node, MemberCheckResult Result);

/// <summary>
/// Fundações gravadas (formato 24) verificadas por <see cref="FoundationDesigner.Check"/> com as reações de cada
/// combinação calculada, para o memorial e a lista de status da tela do concreto.
/// </summary>
public static class FoundationChecks
{
    public static IReadOnlyList<FoundationCheck> Run(StructuralModel model, ResultSet set)
    {
        ArgumentNullException.ThrowIfNull(model);
        ArgumentNullException.ThrowIfNull(set);
        if (model.Foundations.Count == 0)
            return [];
        var forces = new ResultDesignForces(set);
        return model.Foundations.OrderBy(f => f.Id)
            .Select(f => new FoundationCheck(f, f.Columns.Count > 0 ? f.Columns[0].Node : 0, FoundationDesigner.Check(f, Loads(f, set, forces), XY(model), Criteria(model.DesignCriteria))))
            .ToList();
    }

    /// <summary>
    /// Ajuste automático, como opção da tela: as sapatas isoladas que não atendem, com as dimensões antes e depois de
    /// <see cref="FoundationDesigner.Resize"/>. Nada é gravado; a tela grava <see cref="FootingResize.After"/> se o usuário aceitar.
    /// </summary>
    public static IReadOnlyList<FootingResize> Resize(StructuralModel model, ResultSet set)
    {
        ArgumentNullException.ThrowIfNull(model);
        ArgumentNullException.ThrowIfNull(set);
        var forces = new ResultDesignForces(set);
        return model.Foundations.Where(f => f.Kind == FoundationKind.Footing && f.Columns.Count == 1 && f.SoilPressure is not null)
            .OrderBy(f => f.Id)
            .Select(f => (f, loads: Loads(f, set, forces)))
            .Where(x => FoundationDesigner.Check(x.f, x.loads, XY(model)).Status == CheckStatus.Fails)
            .Select(x => FoundationDesigner.Resize(x.f, x.loads, XY(model)))
            .ToList();
    }

    /// <summary>Critério do concreto do modelo (CAA do cobrimento); o padrão se não houver ou estiver inválido.</summary>
    internal static ConcreteCriteria Criteria(IEnumerable<DesignCriterion> criteria)
    {
        var criterion = criteria.FirstOrDefault(c => c.Material is MaterialKind.CastInPlaceConcrete or MaterialKind.PrecastConcrete);
        try
        {
            return criterion?.Options is { } o ? ConcreteCriteria.FromOptions(o) : ConcreteCriteria.Default;
        }
        catch (FormatException)
        {
            return ConcreteCriteria.Default;
        }
    }

    private static Func<int, (double X, double Y)> XY(StructuralModel model) =>
        n => model.Nodes.FirstOrDefault(x => x.Id == n) is { } p ? (p.X, p.Y) : (0, 0);

    private static Func<int, IReadOnlyList<FoundationLoad>> Loads(Foundation f, ResultSet set, ResultDesignForces forces)
    {
        var (cos, sin) = (Math.Cos(f.Rotation), Math.Sin(f.Rotation));
        return node =>
        {
            var loads = new List<FoundationLoad>();
            foreach (var c in forces.Combinations)
            {
                if (set.States.FirstOrDefault(s => s.Name == c.Name)?.State is not { } state)
                    continue;
                SupportReaction r;
                try
                {
                    r = state.Reaction(node);
                }
                catch (KeyNotFoundException)
                {
                    continue;
                }

                // O pilar age na fundação com o oposto da reação (ver FoundationsViewModel), girado para a e b.
                double ma = -r.My, mb = r.Mx, ha = -r.Fx, hb = -r.Fy;
                loads.Add(new FoundationLoad(c.Name, c.Ultimate, r.Fz, ma * cos + mb * sin, -ma * sin + mb * cos,
                    ha * cos + hb * sin, -ha * sin + hb * cos));
            }

            return loads;
        };
    }

    /// <summary>Tipo da fundação por extenso.</summary>
    public static string Kind(Foundation f) => f.Kind switch
    {
        FoundationKind.Footing => "sapata isolada",
        FoundationKind.EdgeFooting => "sapata de divisa",
        FoundationKind.CombinedFooting => "sapata associada",
        _ => "bloco sobre estacas",
    };
}
