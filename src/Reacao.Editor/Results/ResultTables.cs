using Reacao.Editor.Scene;

namespace Reacao.Editor.Results;

/// <summary>Tabela de resultados de um estado.</summary>
public enum ResultTable
{
    /// <summary>Deslocamentos dos nós: ux, uy, uz (m), rx, ry, rz (rad).</summary>
    Displacements,

    /// <summary>Reações de apoio: fx, fy, fz (kN), mx, my, mz (kN·m), eixos globais.</summary>
    Reactions,

    /// <summary>Esforços nas seções dos diagramas: n, vy, vz (kN), t, my, mz (kN·m), eixos locais.</summary>
    Forces,
}

/// <summary>Linha de uma tabela de resultados.</summary>
/// <param name="Id">Nó (deslocamentos e reações) ou barra (esforços).</param>
/// <param name="X">Posição na barra (m); nula nas tabelas de nós.</param>
/// <param name="IsMin">Na envoltória, linha dos mínimos (a anterior é a dos máximos); nulo num estado só.</param>
/// <param name="Values">Seis valores na ordem da tabela, nas unidades do núcleo.</param>
public sealed record ResultRow(int Id, double? X, bool? IsMin, double[] Values);

/// <summary>
/// Linhas das tabelas de resultados, para a tela e para o CSV. Na envoltória, reações e esforços saem em duas linhas
/// (máximo e mínimo) e não há deslocamentos; nos modos só há deslocamentos (a forma, sem esforços).
/// </summary>
public static class ResultTables
{
    public static IReadOnlyList<ResultRow> Rows(SceneModel scene, ResultState state, ResultTable table)
    {
        var rows = new List<ResultRow>();
        var isMode = state.Kind is ResultKind.Mode or ResultKind.Buckling;
        switch (table)
        {
            case ResultTable.Displacements when state.State is { } s:
                foreach (var n in scene.Nodes)
                    if (Try(() => s.Displacement(n.Id)) is { } d)
                        rows.Add(new ResultRow(n.Id, null, null, [d.Ux, d.Uy, d.Uz, d.Rx, d.Ry, d.Rz]));
                break;
            case ResultTable.Reactions when !isMode:
                foreach (var sup in scene.Supports)
                {
                    if (state.Envelope is { } env)
                    {
                        if (Try(() => env.Reaction(sup.NodeId) is var (a, b) ? new[] { a, b } : null) is [var hi, var lo])
                        {
                            rows.Add(new ResultRow(sup.NodeId, null, false, Of(hi)));
                            rows.Add(new ResultRow(sup.NodeId, null, true, Of(lo)));
                        }
                    }
                    else if (state.State is { } st && Try(() => st.Reaction(sup.NodeId)) is { } r)
                        rows.Add(new ResultRow(sup.NodeId, null, null, Of(r)));
                }

                break;
            case ResultTable.Forces when !isMode:
                foreach (var m in scene.Members)
                    foreach (var x in ResultSampler.Stations(state, m))
                    {
                        if (ResultSampler.ForcesAt(state, m.Id, x) is not { } f)
                            continue;
                        rows.Add(new ResultRow(m.Id, x, state.IsEnvelope ? false : null, Of(f.Max)));
                        if (state.IsEnvelope)
                            rows.Add(new ResultRow(m.Id, x, true, Of(f.Min)));
                    }

                break;
        }

        return rows;
    }

    private static double[] Of(Solver.SupportReaction r) => [r.Fx, r.Fy, r.Fz, r.Mx, r.My, r.Mz];

    private static double[] Of(Solver.InternalForces f) => [f.N, f.Vy, f.Vz, f.T, f.My, f.Mz];

    private static T? Try<T>(Func<T> read) where T : class
    {
        try
        {
            return read();
        }
        catch (KeyNotFoundException)
        {
            return null;
        }
    }
}
