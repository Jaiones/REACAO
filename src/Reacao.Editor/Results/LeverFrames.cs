using System.Runtime.CompilerServices;
using Reacao.Catalogs.Materials;
using Reacao.Core.Diagnostics;
using Reacao.Core.Model;
using Reacao.Solver;

namespace Reacao.Editor.Results;

/// <summary>
/// Pórtico dos pilares de divisa com as vigas alavanca (NBR 6118, 14.6.7), que a análise não tem porque a viga não está no modelo.
/// Em cada combinação, o momento M e a descida δ do pé do pilar de divisa e o momento M2 no pé do interno são os que igualam o giro e a
/// descida no prédio inteiro (um caso unitário de cada, em todas as vigas juntas) aos da viga, apoiada no centro da sapata e no pilar
/// interno. Os esforços deles somam-se aos da combinação nas barras e nas reações.
/// shortcut: casos unitários em 1ª ordem e sem o recalque do solo; a viga no modelo de análise tira o primeiro.
/// </summary>
internal sealed class LeverFrames
{
    // Eixo do giro A = d × z (d = direção até o pilar interno): a ponta do balanço desce, e o pé do pilar gira no sentido de A.
    private sealed record Lever(Foundation Footing, int Node, int Inner, double Ax, double Ay, double Eccentricity, double Span, double Stiffness);

    private const double UnitDrop = 1e-3;

    private static readonly ConditionalWeakTable<ResultSet, Lazy<LeverFrames>> Cache = new();

    private readonly List<Lever> _levers = [];
    // Por alavanca, três casos: momento 1 no pé do pilar de divisa, descida de 1 mm dele e momento 1 no pé do interno (nulo quando o pé
    // é rotulado na barra); em cada combinação, quanto de cada um.
    private readonly List<AnalysisResult?> _units = [];
    private readonly Dictionary<string, double[]> _shares = [];

    public static LeverFrames Of(ResultSet set) => Cache.GetValue(set, s => new(() => new LeverFrames(s))).Value;

    private LeverFrames(ResultSet set)
    {
        _model = set.Model;
        if (set.Model is not { } model || !model.Foundations.Any(f => f is { Kind: FoundationKind.EdgeFooting, LeverBeam: not null }))
            return;
        // Com a rigidez reduzida de 15.7.3 nas vigas do modelo, a alavanca leva a mesma redução.
        var factor = Math.Clamp(model.Members.Where(m => m.Material.Kind is MaterialKind.CastInPlaceConcrete or MaterialKind.PrecastConcrete && Math.Abs(m.End.Z - m.Start.Z) < 0.01 * m.Length)
            .Select(m => m.Modifiers?.BendingY ?? 1).DefaultIfEmpty(1).Min(), 0.4, 1);
        var factors = new LinearStaticAnalysis.FactorCache();
        foreach (var f in model.Foundations.Where(f => f.Kind == FoundationKind.EdgeFooting))
        {
            if (f.LeverBeam is not { } beam || f.LeverNode is not { } inner || model.FindNode(f.Columns[0].Node) is not { } n1 || model.FindNode(inner) is not { } n2)
                continue;
            var span = Math.Sqrt(Math.Pow(n2.X - n1.X, 2) + Math.Pow(n2.Y - n1.Y, 2));
            if (!(span > 1e-6))
                continue;
            var (dx, dy) = ((n2.X - n1.X) / span, (n2.Y - n1.Y) / span);
            var (e, ax, ay) = (Math.Abs(f.OffsetX * dx + f.OffsetY * dy), dy, -dx);
            // shortcut: com a base já presa ao giro na análise, o pilar fica com o momento dela; entra aqui só a base rotulada.
            if (!(e > 1e-6 && e < span) || model.Supports.Where(s => s.Node.Id == n1.Id).Any(s => Held(s, 3) && (s.Axes is not null || Math.Abs(ax) > 1e-6) || Held(s, 4) && (s.Axes is not null || Math.Abs(ay) > 1e-6)))
                continue;
            if (Run(new NodalLoad(n1, Mx: ax, My: ay)) is not { } turn)
                continue; // pé rotulado na própria barra: nada segura o giro
            var drop = new LoadCase("Descida");
            drop.Add(new SupportDisplacement(n1, Uz: -UnitDrop));
            _units.AddRange([turn, LinearStaticAnalysis.Run(model, drop, factors), Run(new NodalLoad(n2, Mx: ax, My: ay))]);
            _levers.Add(new(f, n1.Id, n2.Id, ax, ay, e, span, factor * Concrete.FromFck(f.Fck / 1000).SecantModulus * beam.Width * Math.Pow(beam.Height, 3) / 12));
        }

        if (_levers.Count == 0)
            return;
        foreach (var s in set.States.Where(s => s.Kind == ResultKind.Combination && s.State is not null))
            _shares[s.Name] = Solve(s.State!);

        AnalysisResult? Run(NodalLoad load)
        {
            var unit = new LoadCase("Momento");
            unit.Add(load);
            try
            {
                return LinearStaticAnalysis.Run(model, unit, factors);
            }
            catch (MechanismException)
            {
                return null;
            }
        }

        static bool Held(Support s, int i) => s.Fixes[i] || s.Springs[i] > 0;
    }

    /// <summary>O mesmo pórtico com a viga alavanca da fundação em outra altura: só as equações dela mudam; nulo sem essa alavanca.</summary>
    public LeverFrames? WithHeight(ResultSet set, int foundation, double height)
    {
        if (_levers.FindIndex(l => l.Footing.Id == foundation) is not (>= 0 and var k) || _levers[k].Footing.LeverBeam is not { } beam)
            return null;
        var copy = new LeverFrames([.. _levers], _units, _model);
        copy._levers[k] = _levers[k] with { Stiffness = _levers[k].Stiffness * Math.Pow(height / beam.Height, 3) };
        foreach (var s in set.States.Where(s => _shares.ContainsKey(s.Name) && s.Kind == ResultKind.Combination))
            copy._shares[s.Name] = copy.Solve(s.State!);
        return copy;
    }

    private LeverFrames(List<Lever> levers, List<AnalysisResult?> units, StructuralModel? model) => (_levers, _units, _model) = (levers, units, model);

    // Três equações por alavanca: giro e descida do pé do pilar de divisa e giro do pé do interno. Giros positivos no sentido de A; a viga
    // recebe N para baixo e −M na ponta do balanço e −M2 no pilar interno (vão v = ℓ − e).
    private double[] Solve(IResultState state)
    {
        var n = _units.Count;
        var a = new double[n, n + 1];
        for (var i = 0; i < n; i += 3)
        {
            var l = _levers[i / 3];
            double Turn(IResultState s, int node)
            {
                var u = s.Displacement(node);
                return u.Rx * l.Ax + u.Ry * l.Ay;
            }

            var (e, v, ei) = (l.Eccentricity, l.Span - l.Eccentricity, l.Stiffness);
            var (turnByN, dropByN, innerByN) = (e * (e / 2 + v / 3) / ei, e * e * l.Span / 3 / ei, -e * v / 6 / ei);
            for (var j = 0; j < n; j++)
            {
                if (_units[j] is not { } unit)
                    continue;
                var normal = unit.Reaction(l.Node).Fz;
                a[i, j] = Turn(unit, l.Node) - turnByN * normal;
                a[i + 1, j] = -dropByN * normal;
                a[i + 2, j] = Turn(unit, l.Inner) - innerByN * normal;
            }

            var own = state.Reaction(l.Node).Fz;
            (a[i, n], a[i + 1, n], a[i + 2, n]) = (turnByN * own - Turn(state, l.Node), dropByN * own, innerByN * own - Turn(state, l.Inner));
            a[i, i] += (e + v / 3) / ei;
            a[i + 1, i] += turnByN;
            a[i + 1, i + 1] += UnitDrop;
            a[i + 2, i] -= v / 6 / ei;
            if (_units[i + 2] is null)
            {
                for (var j = 0; j <= n; j++)
                    a[i + 2, j] = j == i + 2 ? 1 : 0;
                continue;
            }

            a[i, i + 2] -= v / 6 / ei;
            a[i + 1, i + 2] -= e * v / 6 / ei;
            a[i + 2, i + 2] += v / 3 / ei;
        }

        for (var k = 0; k < n; k++)
        {
            var pivot = Enumerable.Range(k, n - k).MaxBy(i => Math.Abs(a[i, k]));
            for (var j = k; j <= n; j++)
                (a[k, j], a[pivot, j]) = (a[pivot, j], a[k, j]);
            for (var i = 0; i < n; i++)
            {
                if (i == k)
                    continue;
                var m = a[i, k] / a[k, k];
                for (var j = k; j <= n; j++)
                    a[i, j] -= m * a[k, j];
            }
        }

        return [.. Enumerable.Range(0, n).Select(i => a[i, n] / a[i, i])];
    }

    /// <summary>Esforços da combinação no trecho <paramref name="member"/> do modelo de análise, com a parcela das vigas alavanca.</summary>
    public InternalForces Add(InternalForces f, string combination, int member, double x)
    {
        if (!_shares.TryGetValue(combination, out var shares))
            return f;
        var ends = _ends.GetOrAdd(member, static (id, l) => l._model!.GetMember(id).Foundation is null ? [.. l._units.Select(u => u?.InternalForcesAt(id, 0))] : null, this);
        var (n, vy, vz, t, my, mz) = (f.N, f.Vy, f.Vz, f.T, f.My, f.Mz);
        for (var i = 0; i < shares.Length; i++)
        {
            if ((ends is null ? _units[i]?.InternalForcesAt(member, x) : ends[i]) is not { } u)
                continue;
            // Com os esforços do começo, o momento da seção é o da cortante até ela.
            var at = ends is null ? 0 : x;
            var m = shares[i];
            (n, vy, vz, t, my, mz) = (n + m * u.N, vy + m * u.Vy, vz + m * u.Vz, t + m * u.T, my + m * (u.My + at * u.Vz), mz + m * (u.Mz + at * u.Vy));
        }

        return f with { N = n, Vy = vy, Vz = vz, T = t, My = my, Mz = mz };
    }

    // Os casos unitários não têm carga no vão e não mudam com a combinação: bastam os esforços do começo da barra, lidos uma vez.
    // Nulo na barra sobre base elástica, que tem a reação do solo no vão.
    private readonly System.Collections.Concurrent.ConcurrentDictionary<int, InternalForces?[]?> _ends = new();
    private readonly StructuralModel? _model;

    /// <summary>O que a combinação descarrega na fundação do nó, com a parcela das vigas alavanca; o empuxo entre as duas bases fica na viga.</summary>
    /// <exception cref="KeyNotFoundException">O nó não tem apoio.</exception>
    public SupportReaction Reaction(IResultState state, string combination, int node)
    {
        var r = state.Reaction(node);
        if (!_shares.TryGetValue(combination, out var shares))
            return r;
        for (var i = 0; i < shares.Length; i++)
        {
            if (_units[i]?.Reaction(node) is not { } u)
                continue;
            var m = shares[i];
            r = r with { Fx = r.Fx + m * u.Fx, Fy = r.Fy + m * u.Fy, Fz = r.Fz + m * u.Fz, Mx = r.Mx + m * u.Mx, My = r.My + m * u.My, Mz = r.Mz + m * u.Mz };
        }

        // O pilar de divisa empurra a base para o interno, e a viga alavanca, que liga as duas, leva o empuxo comprimida até a outra: não chega
        // ao solo. shortcut: se o empuxo for o contrário (viga tracionada), fica no solo, a favor da segurança.
        for (var k = 0; k < _levers.Count; k++)
        {
            var l = _levers[k];
            if (l.Node != node && l.Inner != node)
                continue;
            var push = (l.Node == node ? 1 : -1) * Math.Max(0, Thrust(l, shares));
            r = r with { Fx = r.Fx - push * l.Ay, Fy = r.Fy + push * l.Ax };
        }

        return r;
    }

    /// <summary>
    /// Momento no pé do pilar da sapata de divisa e o empuxo na base (ao longo da viga, positivo para o pilar interno, levado
    /// até ele pela viga) que as vigas alavanca dão; nulo quando este pórtico não foi calculado ou a viga mudou depois do cálculo.
    /// </summary>
    public (double Moment, double Thrust)? At(Foundation f, string combination)
    {
        ArgumentNullException.ThrowIfNull(f);
        if (_levers.FindIndex(l => l.Node == f.Columns[0].Node) is not (>= 0 and var k) || !_shares.TryGetValue(combination, out var shares))
            return null;
        var (own, used) = (_levers[k], _levers[k].Footing);
        if (used.LeverBeam != f.LeverBeam || used.LeverNode != f.LeverNode || used.OffsetX != f.OffsetX || used.OffsetY != f.OffsetY || used.Fck != f.Fck)
            return null;
        return (shares[3 * k], Thrust(own, shares));
    }

    // d = (−Ay, Ax); o pilar empurra a base com o oposto da reação.
    private double Thrust(Lever l, double[] shares) =>
        shares.Select((m, i) => _units[i]?.Reaction(l.Node) is { } u ? m * (l.Ay * u.Fx - l.Ax * u.Fy) : 0).Sum();
}
