using Reacao.Core.Model;
using Reacao.Solver.Linear;

namespace Reacao.Solver;

/// <summary>Função do tempo dada por pontos, com interpolação linear; vale zero fora do intervalo.</summary>
public sealed record TimeFunction(IReadOnlyList<double> Times, IReadOnlyList<double> Values)
{
    /// <summary>Registro com passo constante a partir de t = 0.</summary>
    public static TimeFunction Uniform(double step, IReadOnlyList<double> values) =>
        new(Enumerable.Range(0, values.Count).Select(i => i * step).ToArray(), values);

    public double At(double time)
    {
        if (time < Times[0] || time > Times[^1])
        {
            return 0.0;
        }

        var hi = 1;
        var lo = 0;
        var top = Times.Count - 1;
        while (top - lo > 1)
        {
            var mid = (lo + top) / 2;
            if (Times[mid] <= time)
            {
                lo = mid;
            }
            else
            {
                top = mid;
            }
        }

        hi = Math.Min(lo + 1, Times.Count - 1);
        if (hi == lo)
        {
            return Values[lo];
        }

        var t = (time - Times[lo]) / (Times[hi] - Times[lo]);
        return Values[lo] + t * (Values[hi] - Values[lo]);
    }
}

/// <summary>Excitação e amortecimento de uma análise no tempo.</summary>
public sealed record TimeHistoryOptions
{
    /// <summary>Passo de integração e de saída.</summary>
    public required double TimeStep { get; init; }

    public required double Duration { get; init; }

    /// <summary>Aceleração da base (na unidade do modelo) e sua direção.</summary>
    public TimeFunction? GroundAcceleration { get; init; }

    public GroundDirection GroundDirection { get; init; } = GroundDirection.X;

    /// <summary>Caso de carga multiplicado por <see cref="LoadFunction"/> ao longo do tempo.</summary>
    public LoadCase? Load { get; init; }

    public TimeFunction? LoadFunction { get; init; }

    /// <summary>Fração do amortecimento crítico igual em todos os modos (só na análise modal).</summary>
    public double ModalDamping { get; init; }

    /// <summary>Amortecimento de Rayleigh C = a·M + b·K: coeficiente a (proporcional à massa).</summary>
    public double MassProportional { get; init; }

    /// <summary>Amortecimento de Rayleigh C = a·M + b·K: coeficiente b (proporcional à rigidez).</summary>
    public double StiffnessProportional { get; init; }
}

/// <summary>
/// Resultado de uma análise no tempo. A resposta é uma combinação linear de estados de referência (modos ou
/// deslocamentos unitários), o que permite tirar o histórico de qualquer grandeza linear.
/// Em análise com movimento da base, os deslocamentos são relativos à base.
/// </summary>
public sealed class TimeHistoryResult
{
    private readonly IReadOnlyList<Func<AnalysisResult>> _basis;
    private readonly AnalysisResult?[] _cache;
    private readonly double[][] _coordinates;

    internal TimeHistoryResult(double[] times, IReadOnlyList<Func<AnalysisResult>> basis, double[][] coordinates)
    {
        Times = times;
        _basis = basis;
        _cache = new AnalysisResult?[basis.Count];
        _coordinates = coordinates;
    }

    public IReadOnlyList<double> Times { get; }

    /// <summary>Histórico de uma grandeza linear (deslocamento, reação, esforço) em todos os instantes.</summary>
    public double[] History(Func<AnalysisResult, double> quantity)
    {
        var series = new double[Times.Count];
        for (var k = 0; k < _basis.Count; k++)
        {
            var coordinate = _coordinates[k];
            if (coordinate.All(c => c == 0))
            {
                continue;
            }

            var value = quantity(_cache[k] ??= _basis[k]());
            if (value == 0)
            {
                continue;
            }

            for (var i = 0; i < series.Length; i++)
            {
                series[i] += coordinate[i] * value;
            }
        }

        return series;
    }

    /// <summary>Maior valor absoluto da grandeza ao longo do tempo.</summary>
    public double PeakAbsolute(Func<AnalysisResult, double> quantity) => History(quantity).Max(Math.Abs);
}

/// <summary>
/// Análise dinâmica linear no tempo, por superposição modal ou por integração direta.
/// Referências: Chopra, Dynamics of Structures (método da interpolação da excitação, cap. 5, e superposição modal,
/// caps. 12 e 13); Newmark (1959) e Cook, Malkus e Plesha, 3ª ed., seções 13.6 e 13.11 (integração direta implícita);
/// Logan, 4ª ed., seção 16.3 (método de Newmark).
/// </summary>
public static class TimeHistoryAnalysis
{
    /// <summary>
    /// Superposição modal: cada modo é um oscilador de um grau de liberdade, integrado de forma exata para excitação
    /// linear entre os pontos (não há erro de integração nem limite de estabilidade; o passo só precisa descrever a
    /// excitação). O amortecimento do modo é <see cref="TimeHistoryOptions.ModalDamping"/> somado ao de Rayleigh.
    /// </summary>
    public static TimeHistoryResult RunModal(ModalResult modal, TimeHistoryOptions options)
    {
        var model = modal.Model ?? throw new ArgumentException("O resultado modal não veio de ModalAnalysis.Run.", nameof(modal));
        var steps = StepCount(options);
        var times = Enumerable.Range(0, steps + 1).Select(i => i * options.TimeStep).ToArray();
        var load = LoadVector(model, modal.AxialForces, options, out var fixedState);

        var basis = new List<Func<AnalysisResult>>();
        var coordinates = new List<double[]>();
        foreach (var mode in modal.Modes)
        {
            var w = mode.AngularFrequency;
            var zeta = options.ModalDamping + options.MassProportional / (2 * w) + options.StiffnessProportional * w / 2;
            if (zeta >= 1)
            {
                throw new NotSupportedException($"O modo {mode.Number} ficou com amortecimento crítico ou maior ({zeta:F2}).");
            }

            var gamma = mode.Participation[(int)options.GroundDirection];
            var modalLoad = load is null ? 0.0 : ModalAnalysis.Dot(mode.Vector, load);
            var p = new double[steps + 1];
            for (var i = 0; i <= steps; i++)
            {
                p[i] = -gamma * (options.GroundAcceleration?.At(times[i]) ?? 0.0)
                    + modalLoad * (options.LoadFunction?.At(times[i]) ?? 0.0);
            }

            coordinates.Add(IntegrateOscillator(w, zeta, options.TimeStep, p));
            var vector = mode.Vector;
            basis.Add(() => ModalAnalysis.Recover(model, modal.AxialForces, vector));
        }

        AddFixedState(basis, coordinates, fixedState, options, times);
        return new TimeHistoryResult(times, basis, coordinates.ToArray());
    }

    /// <summary>
    /// Integração direta pelo método de Newmark com aceleração média constante (γ = 1/2, β = 1/4; é o método de
    /// Hilber-Hughes-Taylor com α = 0), incondicionalmente estável, com amortecimento de Rayleigh.
    /// </summary>
    public static TimeHistoryResult RunDirect(StructuralModel model, TimeHistoryOptions options, ModalOptions? massOptions = null)
    {
        massOptions ??= new ModalOptions();
        IReadOnlyDictionary<int, double>? axial = null;
        IReadOnlyDictionary<int, (double Nx, double Ny, double Nxy)>? membrane = null;
        if (massOptions.StiffnessCase is not null)
        {
            PDeltaAnalysis.Solve(model, massOptions.StiffnessCase, 1e-9, out axial, out var shellMembrane);
            membrane = shellMembrane;
        }

        LinearStaticAnalysis.RunOnce(
            model,
            new LoadCase("dinâmica"),
            new LinearStaticAnalysis.SolveOptions { AxialForces = axial, ShellMembrane = membrane, Mass = massOptions.Mass, MaterialMass = massOptions.MaterialMass, NodalMasses = massOptions.NodalMasses },
            out var snapshot);
        // Matrizes esparsas do começo ao fim: a integração direta serve a modelos grandes (cascas).
        var k = snapshot.Stiffness;
        var m = snapshot.Extra!;
        var n = snapshot.Independent.Length;
        var steps = StepCount(options);
        var dt = options.TimeStep;
        var times = Enumerable.Range(0, steps + 1).Select(i => i * dt).ToArray();
        var load = LoadVector(model, axial, options, out var fixedState);
        var groundForce = m.Multiply(snapshot.Influence((int)options.GroundDirection));
        double a = options.MassProportional, b = options.StiffnessProportional;

        double[] Force(double t)
        {
            var f = new double[n];
            var ag = options.GroundAcceleration?.At(t) ?? 0.0;
            var g = options.LoadFunction?.At(t) ?? 0.0;
            for (var i = 0; i < n; i++)
            {
                f[i] = -groundForce[i] * ag + (load is null ? 0.0 : load[i] * g);
            }

            return f;
        }

        // K efetiva = K + (2/Δt)·C + (4/Δt²)·M, com C = a·M + b·K.
        var effective = new SparseMatrix(n);
        var kFactor = 1 + 2 / dt * b;
        var mFactor = 2 / dt * a + 4 / (dt * dt);
        for (var i = 0; i < n; i++)
        {
            foreach (var (j, value) in k.Row(i))
            {
                effective[i, j] += kFactor * value;
            }

            foreach (var (j, value) in m.Row(i))
            {
                effective[i, j] += mFactor * value;
            }
        }

        var chol = Cholesky.TryFactor(effective, out _, 1e-24)
            ?? throw new InvalidOperationException("A matriz efetiva da integração não é positiva definida.");
        var u = new double[n];
        var v = new double[n];
        var history = new double[n][];
        for (var i = 0; i < n; i++)
        {
            history[i] = new double[steps + 1];
        }

        // Aceleração inicial: M·ü₀ = F(0) (parte do repouso). A massa pode ser singular; ü₀ só entra onde há massa.
        var acc = InitialAcceleration(m, Force(0));
        for (var step = 1; step <= steps; step++)
        {
            var f = Force(times[step]);
            var mTerm = new double[n];
            var cTerm = new double[n];
            for (var i = 0; i < n; i++)
            {
                mTerm[i] = 4 / (dt * dt) * u[i] + 4 / dt * v[i] + acc[i];
                cTerm[i] = 2 / dt * u[i] + v[i];
            }

            // M·(…) + C·(…), com C = a·M + b·K.
            var massVector = new double[n];
            for (var i = 0; i < n; i++)
            {
                massVector[i] = mTerm[i] + a * cTerm[i];
            }

            var rhs = m.Multiply(massVector);
            if (b != 0)
            {
                var stiffnessPart = k.Multiply(cTerm);
                for (var i = 0; i < n; i++)
                {
                    rhs[i] += b * stiffnessPart[i];
                }
            }

            for (var i = 0; i < n; i++)
            {
                rhs[i] += f[i];
            }

            var next = chol.Solve(rhs);
            for (var i = 0; i < n; i++)
            {
                var vNext = 2 / dt * (next[i] - u[i]) - v[i];
                acc[i] = 4 / (dt * dt) * (next[i] - u[i]) - 4 / dt * v[i] - acc[i];
                v[i] = vNext;
                u[i] = next[i];
                history[i][step] = next[i];
            }
        }

        var basis = new List<Func<AnalysisResult>>();
        var coordinates = new List<double[]>();
        for (var i = 0; i < n; i++)
        {
            var unit = new double[n];
            unit[i] = 1.0;
            basis.Add(() => ModalAnalysis.Recover(model, axial, unit));
            coordinates.Add(history[i]);
        }

        AddFixedState(basis, coordinates, fixedState, options, times);
        return new TimeHistoryResult(times, basis, coordinates.ToArray());
    }

    /// <summary>
    /// Oscilador q̈ + 2ζω·q̇ + ω²·q = p(t), partindo do repouso, com p linear em cada passo: fórmulas de recorrência
    /// exatas (Chopra, Dynamics of Structures, Tabela 5.2.1; Nigam e Jennings, 1969).
    /// </summary>
    internal static double[] IntegrateOscillator(double w, double zeta, double dt, double[] p)
    {
        var k = w * w;
        var root = Math.Sqrt(1 - zeta * zeta);
        var wd = w * root;
        var e = Math.Exp(-zeta * w * dt);
        var s = Math.Sin(wd * dt);
        var c = Math.Cos(wd * dt);
        var a = e * (zeta / root * s + c);
        var b = e * s / wd;
        var cc = 1 / k * (2 * zeta / (w * dt)
            + e * (((1 - 2 * zeta * zeta) / (wd * dt) - zeta / root) * s - (1 + 2 * zeta / (w * dt)) * c));
        var d = 1 / k * (1 - 2 * zeta / (w * dt) + e * ((2 * zeta * zeta - 1) / (wd * dt) * s + 2 * zeta / (w * dt) * c));
        var a1 = -e * (w / root * s);
        var b1 = e * (c - zeta / root * s);
        var c1 = 1 / k * (-1 / dt + e * ((w / root + zeta / (dt * root)) * s + c / dt));
        var d1 = 1 / (k * dt) * (1 - e * (zeta / root * s + c));

        var q = new double[p.Length];
        double u = 0, v = 0;
        for (var i = 0; i < p.Length - 1; i++)
        {
            var un = a * u + b * v + cc * p[i] + d * p[i + 1];
            var vn = a1 * u + b1 * v + c1 * p[i] + d1 * p[i + 1];
            u = un;
            v = vn;
            q[i + 1] = u;
        }

        return q;
    }

    private static int StepCount(TimeHistoryOptions options)
    {
        if (options.TimeStep <= 0 || options.Duration <= 0)
        {
            throw new ArgumentException("O passo e a duração precisam ser positivos.", nameof(options));
        }

        return (int)Math.Round(options.Duration / options.TimeStep);
    }

    /// <summary>Vetor de cargas do caso dinâmico e o estado de engastamento (todas as incógnitas nulas) das cargas de barra.</summary>
    private static double[]? LoadVector(
        StructuralModel model, IReadOnlyDictionary<int, double>? axial, TimeHistoryOptions options, out Func<AnalysisResult>? fixedState)
    {
        fixedState = null;
        if (options.Load is null)
        {
            return null;
        }

        var loadCase = options.Load;
        LinearStaticAnalysis.RunOnce(
            model, loadCase, new LinearStaticAnalysis.SolveOptions { AxialForces = axial }, out var snapshot);
        var zeros = new double[snapshot.Independent.Length];
        fixedState = () => ModalAnalysis.Recover(model, axial, zeros, loadCase);
        return snapshot.ReducedLoad;
    }

    private static void AddFixedState(
        List<Func<AnalysisResult>> basis, List<double[]> coordinates, Func<AnalysisResult>? fixedState,
        TimeHistoryOptions options, double[] times)
    {
        if (fixedState is null)
        {
            return;
        }

        basis.Add(fixedState);
        coordinates.Add(times.Select(t => options.LoadFunction?.At(t) ?? 0.0).ToArray());
    }

    internal static double[] InitialAcceleration(SparseMatrix sparse, double[] f)
    {
        var n = f.Length;
        if (f.All(x => x == 0))
        {
            return new double[n];
        }

        // Massa possivelmente singular: resolve só nos graus de liberdade com massa (regulariza a diagonal).
        var scale = Enumerable.Range(0, n).Max(i => Math.Abs(sparse[i, i]));
        var regular = new SparseMatrix(n);
        var massless = new bool[n];
        for (var i = 0; i < n; i++)
        {
            massless[i] = Math.Abs(sparse[i, i]) <= 1e-12 * scale;
        }

        for (var i = 0; i < n; i++)
        {
            if (massless[i])
            {
                regular[i, i] = scale;
                f[i] = 0;
                continue;
            }

            foreach (var (j, value) in sparse.Row(i))
            {
                if (!massless[j])
                {
                    regular[i, j] = value;
                }
            }
        }

        return Cholesky.TryFactor(regular, out _)?.Solve(f) ?? new double[n];
    }
}
