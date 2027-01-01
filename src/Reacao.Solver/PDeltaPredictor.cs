using System.Runtime.CompilerServices;
using Reacao.Core.Model;
using Reacao.Solver.Linear;
using static Reacao.Solver.LinearStaticAnalysis;

namespace Reacao.Solver;

/// <summary>
/// Ponto de partida do P-Delta de uma combinação, já no equilíbrio de 2ª ordem: os casos lineares são somados e a rigidez
/// geométrica vai para o lado das forças, K·Δu = −K_g(N)·u, com a fatoração dos casos (carga fictícia; Cook, Malkus e
/// Plesha, 3ª ed., cap. 14). Cada passo custa uma solução com a fatoração, sem montar matriz nem resultado. No equilíbrio
/// fechado, <see cref="Recover"/> tira o resultado dos deslocamentos, sem montar K + K_g; quando os passos não fecham,
/// <see cref="PDeltaAnalysis"/> resolve com K + K_g a partir do último. Preparado uma vez por modelo e lido por várias threads.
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
    private readonly Bars[] _members;
    private readonly PDeltaRecovery _recovery;
    // Um vetor só para todas as combinações: as chaves dos resultados não se repetem na memória.
    private readonly int[] _memberIds;
    // Membrana de todas as cascas num vetor só: a da casca s começa em _at[s].
    private readonly int[] _at;
    private readonly double[][] _rows;
    private readonly ConditionalWeakTable<AnalysisResult, State> _cases = new();
    private readonly System.Collections.Concurrent.ConcurrentBag<Workspace> _workspaces = [];

    private sealed record Bars(Member Member, MemberCache Cache, int[] Map, double[]? Geometric, double[] AxialRow);

    /// <summary>Deslocamentos, normal das barras e membrana das cascas (Nx, Ny e Nxy por nó e, no fim, no centro).</summary>
    private sealed record State(double[] U, double[] Axial, double[] Membrane);

    /// <summary>Vetores de trabalho, reaproveitados entre as combinações: novos a cada uma, pesavam no coletor.</summary>
    private sealed class Workspace(int size, int dofs, int bars, int membrane)
    {
        public readonly State First = new(new double[dofs], new double[bars], new double[membrane]);
        public readonly double[] Reduced = new double[size], Solution = new double[size], Work = new double[size], Element = new double[24];
    }

    /// <summary>
    /// Estado de equilíbrio: deslocamentos, a parte deles que vem da 2ª ordem, as cargas fictícias −K_g·u que a produziram,
    /// e o esforço normal e a membrana. Com <paramref name="Converged"/> falso é só o ponto de partida das iterações.
    /// </summary>
    public sealed record Prediction(
        Cholesky Factor, double[] U, double[] Delta, double[] Force, double[] AxialForce, double[] MembraneForce, int Steps, bool Converged)
    {
        public required Func<(double[] Start, Dictionary<int, double> Axial, Dictionary<int, (double Nx, double Ny, double Nxy)> Membrane,
            Dictionary<int, ShellForces[]> MembraneNodes)> Start { get; init; }
    }

    private PDeltaPredictor(StructuralModel model, Cholesky factor, Snapshot first, FactorCache? shared)
    {
        Stability = new StabilityBound(model);
        (_factor, _free, _independent, _transform) = (factor, first.Free, first.Independent, first.Transform);
        _nodeIds = first.Nodes.Select(n => n.Id).ToArray();
        _members = model.Members.OrderBy(m => m.Id).Select(m => new Bars(m, MemberCache.Of(m), first.Members[m.Id].Map,
            m.Behavior != MemberBehavior.Truss && m.ConnectionAtStart == EndConnection.Rigid && m.ConnectionAtEnd == EndConnection.Rigid
                ? MemberCache.Of(m).GeometricGlobal.Cast<double>().ToArray() : null,
            AxialRow(MemberCache.Of(m)))).ToArray();
        _recovery = new PDeltaRecovery(model, _nodeIds, shared);
        _memberIds = Array.ConvertAll(_members, m => m.Member.Id);
        _rows = new double[_recovery.Shells.Length][];
        Parallel.For(0, _rows.Length, s => _rows[s] = MembraneRows(_recovery.Shells[s].Matrices));
        _at = new int[_rows.Length + 1];
        for (var s = 0; s < _rows.Length; s++)
        {
            _at[s + 1] = _at[s] + 3 * (_recovery.Shells[s].Map.Length / 6 + 1);
        }
    }

    /// <summary>
    /// Nulo onde a previsão não vale: barra de um só sentido, base elástica, sólido e apoio inclinado (o P-Delta segue o
    /// caminho completo).
    /// </summary>
    public static PDeltaPredictor? For(StructuralModel model, LoadCase anyCase, CaseData data, Cholesky factor, FactorCache? shared = null)
    {
        if (model.Solids.Count > 0 || model.Supports.Any(s => s.Axes is not null)
            || model.Members.Any(m => m.AxialLimit != AxialLimit.None || m.Foundation is { IsActive: true })
            || model.Shells.Any(s => s.FoundationModulus > 0))
        {
            return null;
        }

        RunOnce(model, anyCase, new SolveOptions { Case = data, AssembleOnly = true }, out var first);
        return first.Stiffness.Size == factor.Size ? new PDeltaPredictor(model, factor, first, shared) : null;
    }

    /// <summary>Equilíbrio de 2ª ordem da combinação; nulo quando os passos não caem (perto da carga crítica).</summary>
    public Prediction? Predict(CaseData data, IReadOnlyList<(AnalysisResult Result, double Factor)> terms, double tolerance)
    {
        if (!_workspaces.TryTake(out var w))
        {
            w = new Workspace(_factor.Size, 6 * _nodeIds.Length, _members.Length, _at[^1]);
        }

        try
        {
            return Predict(w, data, terms, tolerance);
        }
        finally
        {
            _workspaces.Add(w);
        }
    }

    private Prediction? Predict(Workspace w, CaseData data, IReadOnlyList<(AnalysisResult Result, double Factor)> terms, double tolerance)
    {
        var first = w.First;
        Sum(terms, first);
        var u = (double[])first.U.Clone();
        var axial = (double[])first.Axial.Clone();
        var membrane = (double[])first.Membrane.Clone();
        var (force, delta) = (new double[u.Length], new double[u.Length]);
        var element = w.Element;
        var previous = double.PositiveInfinity;
        var (steps, converged) = (0, false);
        while (!converged && steps < MaxSteps)
        {
            steps++;
            Array.Clear(force);
            AddMembers(force, u, axial, data);
            AddShells(force, u, membrane);
            Reduce(force, w.Reduced);
            _factor.Solve(w.Reduced, w.Solution, w.Work);
            Expand(w.Solution, delta);
            // Os deslocamentos também precisam fechar: o esforço normal quase não muda com eles e para antes.
            Span<double> moved = [0, 0], largest = [0, 0];
            for (var i = 0; i < u.Length; i++)
            {
                var (next, kind) = (first.U[i] + delta[i], i % 6 / 3);
                moved[kind] = Math.Max(moved[kind], Math.Abs(next - u[i]));
                largest[kind] = Math.Max(largest[kind], Math.Abs(next));
                u[i] = next;
            }

            double change = 0, scale = 0;
            for (var m = 0; m < _members.Length; m++)
            {
                var n = first.Axial[m] + Cholesky.Dot(_members[m].AxialRow, Gather(delta, _members[m].Map, element));
                change = Math.Max(change, Math.Abs(n - axial[m]));
                scale = Math.Max(scale, Math.Abs(n));
                axial[m] = n;
            }

            for (var s = 0; s < _rows.Length; s++)
            {
                var own = Gather(delta, _recovery.Shells[s].Map, element);
                var rows = _rows[s];
                for (int r = _at[s], k = 0; r < _at[s + 1]; r++, k += own.Length)
                {
                    var n = first.Membrane[r] + Cholesky.Dot(rows.AsSpan(k, own.Length), own);
                    change = Math.Max(change, Math.Abs(n - membrane[r]));
                    scale = Math.Max(scale, Math.Abs(n));
                    membrane[r] = n;
                }
            }

            // As mudanças caem em progressão geométrica de razão q: depois desta faltam change·q/(1 − q). Folga de dez vezes
            // sobre a tolerância do P-Delta.
            var relative = Math.Max(Relative(change, scale), Math.Max(Relative(moved[0], largest[0]), Relative(moved[1], largest[1])));
            if (!(relative < previous) && relative > 1e-14)
            {
                return null;
            }

            var ratio = steps == 1 ? 0.5 : relative / previous;
            previous = relative;
            converged = relative * Math.Min(1, ratio / (1 - ratio)) <= 0.1 * tolerance;
        }

        return new Prediction(_factor, u, delta, force, axial, membrane, steps, converged) { Start = () => Start(u, axial, membrane) };
    }

    private static double Relative(double change, double scale) => scale > 0 ? change / scale : 0;

    /// <summary>O estado no formato das iterações de <see cref="PDeltaAnalysis"/>.</summary>
    private (double[], Dictionary<int, double>, Dictionary<int, (double, double, double)>, Dictionary<int, ShellForces[]>) Start(double[] u, double[] axial, double[] membrane)
    {
        var axialById = new Dictionary<int, double>(_members.Length);
        for (var m = 0; m < _members.Length; m++)
        {
            axialById[_members[m].Member.Id] = axial[m];
        }

        var center = new Dictionary<int, (double, double, double)>(_rows.Length);
        var nodes = new Dictionary<int, ShellForces[]>(_rows.Length);
        for (var s = 0; s < _rows.Length; s++)
        {
            var id = _recovery.Shells[s].Shell.Id;
            var v = membrane.AsSpan(_at[s].._at[s + 1]);
            center[id] = (v[^3], v[^2], v[^1]);
            var at = new ShellForces[v.Length / 3 - 1];
            for (var n = 0; n < at.Length; n++)
            {
                at[n] = new ShellForces(id, v[3 * n], v[3 * n + 1], v[3 * n + 2], 0, 0, 0, 0, 0);
            }

            nodes[id] = at;
        }

        return (Array.ConvertAll(_independent, i => u[i]), axialById, center, nodes);
    }

    /// <summary>
    /// Resultado da combinação no equilíbrio previsto, sem montar nem resolver K + K_g; nulo quando o equilíbrio não fechou, a
    /// estabilidade não está coberta ou o modelo pede o caminho completo (<see cref="PDeltaRecovery.Applies"/>).
    /// </summary>
    public AnalysisResult? Recover(Prediction p, LoadCase loadCase, CaseData data, FactorCache shared, IReadOnlyList<(AnalysisResult Result, double Factor)> terms)
    {
        if (!p.Converged || !_recovery.Applies(terms) || !Stability.Covers(loadCase, data, shared, p.Factor, Lowest(p.AxialForce, p.MembraneForce)))
        {
            return null;
        }

        var ends = new double[12 * _members.Length];
        var second = new double[13 * _members.Length];
        var element = new double[MemberMatrices.Size];
        for (var m = 0; m < _members.Length; m++)
        {
            var (member, cache, map, _, _) = _members[m];
            for (var i = 0; i < map.Length; i++)
            {
                element[i] = p.U[map[i]];
            }

            var local = MemberMatrices.Multiply(cache.NodeToLocal, element);
            var (kc, fc, recover, recover0) = Connected(_members[m], p.AxialForce[m],
                data.MemberLoads.ContainsKey(member.Id) ? data.FixedEnd(member, cache) : new double[MemberMatrices.Size]);
            var forces = MemberMatrices.Multiply(kc, local);
            for (var i = 0; i < 12; i++)
            {
                ends[12 * m + i] = forces[i] + fc[i];
            }

            if (recover is not null)
            {
                local = MemberMatrices.Multiply(recover, local);
                for (var i = 0; i < 12; i++)
                {
                    local[i] += recover0![i];
                }
            }

            second[13 * m] = p.AxialForce[m];
            local.CopyTo(second, 13 * m + 1);
        }

        return _recovery.Result(loadCase.Name, p, data, terms, _memberIds, ends, PackedRows.SecondOrder(_memberIds, second), [.. terms.Select(t => _cases.GetValue(t.Result, Read).U)]);
    }

    /// <summary>Rigidez local com o esforço normal, engastamento e recuperação das pontas, com as ligações condensadas.</summary>
    private static (double[,] K, double[] F, double[,]? Recover, double[]? Recover0) Connected(Bars bar, double axial, double[] fixedEnd)
    {
        var k = (double[,])bar.Cache.Local.Clone();
        var geometric = bar.Cache.GeometricLocal;
        for (var i = 0; i < MemberMatrices.Size; i++)
        {
            for (var j = 0; j < MemberMatrices.Size; j++)
            {
                k[i, j] += axial * geometric[i, j];
            }
        }

        return bar.Geometric is not null ? (k, fixedEnd, null, null) : MemberMatrices.ApplyConnections(bar.Member, bar.Cache.Stiffness.GJ, k, fixedEnd);
    }

    /// <summary>Normal de cada barra (na ordem do modelo) e, por casca, a menor membrana principal nos nós (quadrilátero) ou no centro.</summary>
    private double[] Lowest(double[] axial, double[] membrane)
    {
        var values = new double[_members.Length + _rows.Length];
        axial.CopyTo(values, 0);
        for (var s = 0; s < _rows.Length; s++)
        {
            var v = membrane.AsSpan(_at[s].._at[s + 1]);
            var least = double.PositiveInfinity;
            for (var i = v.Length == 15 ? 0 : v.Length - 3; i < (v.Length == 15 ? 12 : v.Length); i += 3)
            {
                least = Math.Min(least, StabilityBound.Principal(v[i], v[i + 1], v[i + 2]));
            }

            values[_members.Length + s] = least;
        }

        return values;
    }

    /// <summary>Passa à conferência de estabilidade a 1ª ordem das combinações que vão ser calculadas.</summary>
    public void Expect(IEnumerable<IReadOnlyList<(AnalysisResult Result, double Factor)>> combinations)
    {
        var (axial, membrane) = (new double[_members.Length], new double[_at[^1]]);
        foreach (var terms in combinations)
        {
            Array.Clear(axial);
            Array.Clear(membrane);
            foreach (var (result, factor) in terms)
            {
                var part = _cases.GetValue(result, Read);
                for (var i = 0; i < axial.Length; i++)
                {
                    axial[i] += factor * part.Axial[i];
                }

                for (var i = 0; i < membrane.Length; i++)
                {
                    membrane[i] += factor * part.Membrane[i];
                }
            }

            Stability.Expect(Lowest(axial, membrane));
        }
    }

    /// <summary>Soma dos casos em 1ª ordem.</summary>
    private void Sum(IReadOnlyList<(AnalysisResult Result, double Factor)> terms, State sum)
    {
        Array.Clear(sum.U);
        Array.Clear(sum.Axial);
        Array.Clear(sum.Membrane);
        foreach (var (result, factor) in terms)
        {
            var part = _cases.GetValue(result, Read);
            Add(sum.U, part.U, factor);
            Add(sum.Axial, part.Axial, factor);
            Add(sum.Membrane, part.Membrane, factor);
        }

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
        _recovery.Shells.SelectMany(s => r.ShellNodalResults[s.Shell.Id].AtNodes.Append(r.Shell(s.Shell.Id)).SelectMany(f => new[] { f.Nx, f.Ny, f.Nxy })).ToArray());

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
            if (cache.LinkGeometric is { } link)
            {
                var moments = MemberMatrices.Multiply(link, element);
                for (var i = 0; i < moments.Length; i++)
                {
                    force[map[i]] -= n * moments[i];
                }
            }

            if (unit is not null)
            {
                for (var i = 0; i < MemberMatrices.Size; i++)
                {
                    force[map[i]] -= n * Cholesky.Dot(unit.AsSpan(i * MemberMatrices.Size, MemberMatrices.Size), own);
                }

                continue;
            }

            // Ligação condensada: a diferença para a barra de 1ª ordem, na rigidez e no engastamento, depois de condensar.
            var fixedEnd = data.MemberLoads.ContainsKey(member.Id) ? data.FixedEnd(member, cache) : new double[MemberMatrices.Size];
            var linear = MemberMatrices.Multiply(cache.LoadMap, fixedEnd);
            var (kc, fc, _, _) = Connected(_members[m], n, fixedEnd);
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

    private void AddShells(double[] force, double[] u, double[] membrane)
    {
        var buffer = new double[4, 4];
        for (var s = 0; s < _rows.Length; s++)
        {
            var (shell, matrices, map) = _recovery.Shells[s];
            var v = membrane.AsSpan(_at[s].._at[s + 1]);
            var g = buffer;
            if (matrices is ShellMatrices quad)
            {
                quad.GeometricIntegrals(v[..12], g);
            }
            else
            {
                g = matrices.GeometricIntegrals(v[^3], v[^2], v[^1]);
            }

            // Capa sobre nervuras: a rigidez geométrica só no plano dela, como na montagem.
            var normal = shell.Modifiers is { Topping: true } ? matrices.Normal : null;
            var count = map.Length / 6;
            for (var i = 0; i < count; i++)
            {
                double x = 0, y = 0, z = 0;
                for (var j = 0; j < count; j++)
                {
                    var (value, at) = (g[i, j], map[6 * j]);
                    x += value * u[at];
                    y += value * u[at + 1];
                    z += value * u[at + 2];
                }

                if (normal is not null)
                {
                    var along = x * normal[0] + y * normal[1] + z * normal[2];
                    (x, y, z) = (x - along * normal[0], y - along * normal[1], z - along * normal[2]);
                }

                var to = map[6 * i];
                force[to] -= x;
                force[to + 1] -= y;
                force[to + 2] -= z;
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
