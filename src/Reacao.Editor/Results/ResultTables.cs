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
    /// <summary>Grandeza de cada coluna de valores da tabela; nula é rotação (rad, sem conversão).</summary>
    public static Quantity?[] Quantities(ResultTable table) => table == ResultTable.Displacements
        ? [Quantity.Displacement, Quantity.Displacement, Quantity.Displacement, null, null, null]
        : [Quantity.Force, Quantity.Force, Quantity.Force, Quantity.Moment, Quantity.Moment, Quantity.Moment];

    /// <summary>Valores da linha nas unidades de exibição.</summary>
    public static double[] Convert(ResultTable table, IReadOnlyList<double> values, DisplayUnits units)
    {
        var q = Quantities(table);
        return values.Select((v, i) => i < q.Length && q[i] is { } k ? units.Convert(v, k) : v).ToArray();
    }

    /// <summary>Unidade da coluna de valores <paramref name="column"/> ("mm", "rad", "tf·m"…).</summary>
    public static string Unit(ResultTable table, int column, DisplayUnits units) =>
        Quantities(table)[column] is { } q ? units.Unit(q) : "rad";

    /// <summary>Unidades da tabela para o título ("mm, rad" ou "kN, kN·m").</summary>
    public static string UnitsOf(ResultTable table, DisplayUnits units) => table == ResultTable.Displacements
        ? $"{units.Unit(Quantity.Displacement)}, rad"
        : $"{units.Unit(Quantity.Force)}, {units.Unit(Quantity.Moment)}";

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
