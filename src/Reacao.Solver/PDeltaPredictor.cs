using System.Runtime.CompilerServices;
using Reacao.Core.Model;
using Reacao.Solver.Linear;
using static Reacao.Solver.LinearStaticAnalysis;

namespace Reacao.Solver;

/// <summary>
/// Ponto de partida do P-Delta de uma combinação, já no equilíbrio de 2ª ordem: os casos lineares são somados e a rigidez
/// geométrica vai para o lado das forças, K·Δu = −K_g(N)·u, com a fatoração dos casos (carga fictícia; Cook, Malkus e
/// Plesha, 3ª ed., cap. 14). Cada passo custa uma solução com a fatoração, sem montar matriz nem resultado. Quem dá o
/// resultado continua sendo <see cref="PDeltaAnalysis"/>: ela resolve com K + K_g e confere a convergência; um palpite ruim
/// só custa iterações a mais lá. Preparado uma vez por modelo e lido por várias threads.
/// </summary>
internal sealed class PDeltaPredictor
{
    /// <summary>Passos no máximo; sem chegar à tolerância, fica o último (longe da carga crítica bastam uns cinco).</summary>
    private const int MaxSteps = 15;

    /// <summary>Conferência de estabilidade comum às combinações.</summary>
    public StabilityBound Stability { get; }

    private readonly Cholesky _factor;
    private readonly int[] _free;
    private readonly int[] _independent;
    private readonly List<(int Q, double Coefficient)>[]? _transform;
    private readonly int[] _nodeIds;
    private readonly (Member Member, MemberCache Cache, int[] Map, double[]? Geometric, double[] Axial)[] _members;
    private readonly (ShellElement Shell, IShellMatrices Matrices, int[] Map, double[] Membrane)[] _shells;
    private readonly ConditionalWeakTable<AnalysisResult, State> _cases = new();

    /// <summary>Deslocamentos, normal das barras e membrana das cascas (Nx, Ny e Nxy por nó e, no fim, no centro).</summary>
    private sealed record State(double[] U, double[] Axial, double[][] Membrane);

    /// <summary>O que a primeira iteração do P-Delta recebe.</summary>
    public sealed record Prediction(
        Cholesky Factor,
        double[] Start,
        Dictionary<int, double> Axial,
        Dictionary<int, (double Nx, double Ny, double Nxy)> Membrane,
        Dictionary<int, ShellForces[]> MembraneNodes);

    private PDeltaPredictor(StructuralModel model, Cholesky factor, Snapshot first)
    {
        Stability = new StabilityBound(model);
        (_factor, _free, _independent, _transform) = (factor, first.Free, first.Independent, first.Transform);
        _nodeIds = first.Nodes.Select(n => n.Id).ToArray();
        _members = model.Members.Select(m => (m, MemberCache.Of(m), first.Members[m.Id].Map,
            m.Behavior != MemberBehavior.Truss && m.ConnectionAtStart == EndConnection.Rigid && m.ConnectionAtEnd == EndConnection.Rigid
                ? MemberCache.Of(m).GeometricGlobal.Cast<double>().ToArray() : null,
            AxialRow(MemberCache.Of(m)))).ToArray();
        _shells = new (ShellElement, IShellMatrices, int[], double[])[model.Shells.Count];
        var index = _nodeIds.Select((id, i) => (id, i)).ToDictionary(x => x.id, x => x.i);
        var shells = model.Shells.ToArray();
        Parallel.For(0, shells.Length, s =>
        {
            var shell = shells[s];
            var matrices = ShellCache.Of(shell).Matrices(imposedStrain: false);
            _shells[s] = (shell, matrices, ShellMap(shell, index), MembraneRows(matrices));
        });
    }

    /// <summary>
    /// Nulo onde a previsão não vale: barra de um só sentido, base elástica, sólido e apoio inclinado (o P-Delta segue o
    /// caminho completo).
    /// </summary>
    public static PDeltaPredictor? For(StructuralModel model, LoadCase anyCase, CaseData data, Cholesky factor)
    {
        if (model.Solids.Count > 0 || model.Supports.Any(s => s.Axes is not null)
            || model.Members.Any(m => m.AxialLimit != AxialLimit.None || m.Foundation is { IsActive: true })
            || model.Shells.Any(s => s.FoundationModulus > 0))
        {
            return null;
        }

        RunOnce(model, anyCase, new SolveOptions { Case = data, AssembleOnly = true }, out var first);
        return first.Stiffness.Size == factor.Size ? new PDeltaPredictor(model, factor, first) : null;
    }

    /// <summary>Equilíbrio de 2ª ordem da combinação; nulo quando os passos não caem (perto da carga crítica).</summary>
    public Prediction? Predict(CaseData data, IReadOnlyList<(AnalysisResult Result, double Factor)> terms, double tolerance)
    {
        var first = Sum(terms);
        var u = (double[])first.U.Clone();
        var axial = (double[])first.Axial.Clone();
        var membrane = Array.ConvertAll(first.Membrane, m => (double[])m.Clone());
        var force = new double[u.Length];
        var (reduced, solution, work) = (new double[_factor.Size], new double[_factor.Size], new double[_factor.Size]);
        var element = new double[24];
        var delta = new double[u.Length];
        var previous = double.PositiveInfinity;
        for (var step = 0; step < MaxSteps; step++)
        {
            Array.Clear(force);
            AddMembers(force, u, axial, data);
            AddShells(force, u, membrane);
            Reduce(force, reduced);
            _factor.Solve(reduced, solution, work);
            Expand(solution, delta);
            for (var i = 0; i < u.Length; i++)
            {
                u[i] = first.U[i] + delta[i];
            }

            double change = 0, scale = 0;
            for (var m = 0; m < _members.Length; m++)
            {
                var (_, _, map, _, row) = _members[m];
                var n = first.Axial[m] + Cholesky.Dot(row, Gather(delta, map, element));
                change = Math.Max(change, Math.Abs(n - axial[m]));
                scale = Math.Max(scale, Math.Abs(n));
                axial[m] = n;
            }

            for (var s = 0; s < _shells.Length; s++)
            {
                var (_, _, map, rows) = _shells[s];
                var (start, values) = (first.Membrane[s], membrane[s]);
                var own = Gather(delta, map, element);
                for (var r = 0; r < values.Length; r++)
                {
                    var n = start[r] + Cholesky.Dot(rows.AsSpan(r * map.Length, map.Length), own);
                    change = Math.Max(change, Math.Abs(n - values[r]));
                    scale = Math.Max(scale, Math.Abs(n));
                    values[r] = n;
                }
            }

            if (!(change < previous))
            {
                return null;
            }

            // As mudanças caem em progressão geométrica de razão q: depois desta faltam change·q/(1 − q). Folga de dez vezes,
            // para a primeira iteração do P-Delta já fechar dentro da tolerância dela.
            var ratio = step == 0 ? 0.5 : change / previous;
            previous = change;
            if (change * Math.Min(1, ratio / (1 - ratio)) <= 0.1 * tolerance * scale)
            {
                break;
            }
        }

        var q = new double[_independent.Length];
        for (var i = 0; i < q.Length; i++)
        {
            q[i] = u[_independent[i]];
        }

        var axialById = new Dictionary<int, double>(_members.Length);
        for (var m = 0; m < _members.Length; m++)
        {
            axialById[_members[m].Member.Id] = axial[m];
        }

        var center = new Dictionary<int, (double, double, double)>(_shells.Length);
        var nodes = new Dictionary<int, ShellForces[]>(_shells.Length);
        for (var s = 0; s < _shells.Length; s++)
        {
            var (id, v) = (_shells[s].Shell.Id, membrane[s]);
            center[id] = (v[^3], v[^2], v[^1]);
            var at = new ShellForces[v.Length / 3 - 1];
            for (var n = 0; n < at.Length; n++)
            {
                at[n] = new ShellForces(id, v[3 * n], v[3 * n + 1], v[3 * n + 2], 0, 0, 0, 0, 0);
            }

            nodes[id] = at;
        }

        return new Prediction(_factor, q, axialById, center, nodes);
    }

    /// <summary>Soma dos casos em 1ª ordem.</summary>
    private State Sum(IReadOnlyList<(AnalysisResult Result, double Factor)> terms)
    {
        var sum = new State(new double[6 * _nodeIds.Length], new double[_members.Length], Array.ConvertAll(_shells, s => new double[3 * (s.Shell.Nodes.Count + 1)]));
        foreach (var (result, factor) in terms)
        {
            var part = _cases.GetValue(result, Read);
            Add(sum.U, part.U, factor);
            Add(sum.Axial, part.Axial, factor);
            for (var s = 0; s < sum.Membrane.Length; s++)
            {
                Add(sum.Membrane[s], part.Membrane[s], factor);
            }
        }

        return sum;

        static void Add(double[] to, double[] from, double factor)
        {
            for (var i = 0; i < to.Length; i++)
            {
                to[i] += factor * from[i];
            }
        }
    }

    private State Read(AnalysisResult r) => new(
        _nodeIds.SelectMany(id => r.Displacement(id) is var d ? new[] { d.Ux, d.Uy, d.Uz, d.Rx, d.Ry, d.Rz } : []).ToArray(),
        _members.Select(m => r.AxialForceAt(m.Member.Id, m.Member.Length / 2)).ToArray(),
        _shells.Select(s => r.ShellNodalResults[s.Shell.Id].AtNodes.Append(r.Shell(s.Shell.Id)).SelectMany(f => new[] { f.Nx, f.Ny, f.Nxy }).ToArray()).ToArray());

    /// <summary>Linhas que dão a membrana nos nós e no centro a partir dos deslocamentos globais do elemento.</summary>
    private static double[] MembraneRows(IShellMatrices matrices)
    {
        var (size, count) = (matrices.Size, matrices.Size / 6);
        var rows = new double[3 * (count + 1) * size];
        for (var j = 0; j < size; j++)
        {
            var unit = new double[size];
            unit[j] = 1;
            var local = matrices.ToLocal(unit);
            for (var n = 0; n <= count; n++)
            {
                var f = n < count ? matrices.ForcesAtNode(local, n) : matrices.Forces(local);
                rows[3 * n * size + j] = f.Nx;
                rows[(3 * n + 1) * size + j] = f.Ny;
                rows[(3 * n + 2) * size + j] = f.Nxy;
            }
        }

        return rows;
    }

    /// <summary>Linha que dá a variação do esforço normal a partir dos deslocamentos globais das pontas.</summary>
    private static double[] AxialRow(MemberCache cache) =>
        Enumerable.Range(0, MemberMatrices.Size).Select(j => cache.Connected[6, 6] * (cache.NodeToLocal[6, j] - cache.NodeToLocal[0, j])).ToArray();

    /// <summary>Deslocamentos do elemento, na ordem do mapa dele.</summary>
    private static ReadOnlySpan<double> Gather(double[] u, int[] map, double[] element)
    {
        for (var i = 0; i < map.Length; i++)
        {
            element[i] = u[map[i]];
        }

        return element.AsSpan(0, map.Length);
    }

    private void AddMembers(double[] force, double[] u, double[] axial, CaseData data)
    {
        var element = new double[MemberMatrices.Size];
        for (var m = 0; m < _members.Length; m++)
        {
            var (member, cache, map, unit, _) = _members[m];
            var n = axial[m];
            if (n == 0)
            {
                continue;
            }

            var own = Gather(u, map, element);
            if (unit is not null)
            {
                for (var i = 0; i < MemberMatrices.Size; i++)
                {
                    force[map[i]] -= n * Cholesky.Dot(unit.AsSpan(i * MemberMatrices.Size, MemberMatrices.Size), own);
                }

                continue;
            }

            // Ligação condensada: a diferença para a barra de 1ª ordem, na rigidez e no engastamento, depois de condensar.
            var k = (double[,])cache.Local.Clone();
            var geometric = cache.GeometricLocal;
            for (var i = 0; i < MemberMatrices.Size; i++)
            {
                for (var j = 0; j < MemberMatrices.Size; j++)
                {
                    k[i, j] += n * geometric[i, j];
                }
            }

            var fixedEnd = data.MemberLoads.ContainsKey(member.Id) ? data.FixedEnd(member, cache) : new double[MemberMatrices.Size];
            var linear = MemberMatrices.Multiply(cache.LoadMap, fixedEnd);
            var (kc, fc, _, _) = MemberMatrices.ApplyConnections(member, cache.Stiffness.GJ, k, fixedEnd);
            var local = MemberMatrices.Multiply(cache.NodeToLocal, element);
            var difference = new double[MemberMatrices.Size];
            for (var i = 0; i < MemberMatrices.Size; i++)
            {
                difference[i] = fc[i] - linear[i];
                for (var j = 0; j < MemberMatrices.Size; j++)
                {
                    difference[i] += (kc[i, j] - cache.Connected[i, j]) * local[j];
                }
            }

            var global = MemberMatrices.TransposeMultiply(cache.NodeToLocal, difference);
            for (var i = 0; i < MemberMatrices.Size; i++)
            {
                force[map[i]] -= global[i];
            }
        }
    }

    private void AddShells(double[] force, double[] u, double[][] membrane)
    {
        var buffer = new double[4, 4];
        for (var s = 0; s < _shells.Length; s++)
        {
            var (_, matrices, map, _) = _shells[s];
            var v = membrane[s];
            var g = buffer;
            if (matrices is ShellMatrices quad)
            {
                quad.GeometricIntegrals(v.AsSpan(0, 12), g);
            }
            else
            {
                g = matrices.GeometricIntegrals(v[^3], v[^2], v[^1]);
            }

            var count = map.Length / 6;
            for (var i = 0; i < count; i++)
            {
                for (var j = 0; j < count; j++)
                {
                    var value = g[i, j];
                    for (var c = 0; c < 3; c++)
                    {
                        force[map[6 * i + c]] -= value * u[map[6 * j + c]];
                    }
                }
            }
        }
    }

    /// <summary>Forças nos graus livres, levadas às incógnitas independentes.</summary>
    private void Reduce(double[] force, double[] reduced)
    {
        Array.Clear(reduced);
        for (var i = 0; i < _free.Length; i++)
        {
            if (_transform is null)
            {
                reduced[i] = force[_free[i]];
                continue;
            }

            foreach (var (column, coefficient) in _transform[i])
            {
                reduced[column] += coefficient * force[_free[i]];
            }
        }
    }

    /// <summary>Incógnitas independentes de volta a todos os graus de liberdade (zero nos presos).</summary>
    private void Expand(double[] reduced, double[] u)
    {
        for (var i = 0; i < _free.Length; i++)
        {
            if (_transform is null)
            {
                u[_free[i]] = reduced[i];
                continue;
            }

            var sum = 0.0;
            foreach (var (column, coefficient) in _transform[i])
            {
                sum += coefficient * reduced[column];
            }

            u[_free[i]] = sum;
        }
    }
}
