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
        var list = new List<FoundationCheck>();
        foreach (var f in model.Foundations.OrderBy(f => f.Id))
        {
            var (cos, sin) = (Math.Cos(f.Rotation), Math.Sin(f.Rotation));
            IReadOnlyList<FoundationLoad> LoadsAt(int node)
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
            }

            var result = FoundationDesigner.Check(f, LoadsAt, n => model.Nodes.FirstOrDefault(x => x.Id == n) is { } p ? (p.X, p.Y) : (0, 0));
            list.Add(new FoundationCheck(f, f.Columns.Count > 0 ? f.Columns[0].Node : 0, result));
        }

        return list;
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
