using Reacao.Core.Model;
using Reacao.Solver.Linear;

namespace Reacao.Solver;

/// <summary>
/// Função do tempo dada por pontos, com interpolação linear; vale zero fora do intervalo. Os pontos são conferidos
/// na criação: listas não vazias e do mesmo tamanho, tempos finitos e estritamente crescentes, valores finitos.
/// </summary>
public sealed record TimeFunction
{
    public TimeFunction(IReadOnlyList<double> Times, IReadOnlyList<double> Values)
    {
        ArgumentNullException.ThrowIfNull(Times);
        ArgumentNullException.ThrowIfNull(Values);
        if (Times.Count == 0 || Times.Count != Values.Count)
        {
            throw new ArgumentException("A função do tempo precisa de tempos e valores em listas não vazias e do mesmo tamanho.");
        }

        if (Times.Any(t => !double.IsFinite(t)) || Values.Any(v => !double.IsFinite(v)))
        {
            throw new ArgumentException("A função do tempo tem tempo ou valor que não é um número finito.");
        }

        for (var i = 1; i < Times.Count; i++)
        {
            if (!(Times[i] > Times[i - 1]))
            {
                throw new ArgumentException($"Os tempos da função precisam ser estritamente crescentes (ponto {i + 1}: {Times[i]} depois de {Times[i - 1]}).");
            }
        }

        this.Times = Times.ToArray();
        this.Values = Values.ToArray();
    }

    public IReadOnlyList<double> Times { get; }

    public IReadOnlyList<double> Values { get; }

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

    /// <summary>
    /// Fator do caso de carga no tempo. Nulo com <see cref="Load"/> informado = carga constante aplicada em t = 0
    /// (fator 1), igual no histórico linear e no com ligações não lineares.
    /// </summary>
    public TimeFunction? LoadFunction { get; init; }

    /// <summary>Fração do amortecimento crítico igual em todos os modos (só na análise modal).</summary>
    public double ModalDamping { get; init; }

    /// <summary>Amortecimento de Rayleigh C = a·M + b·K: coeficiente a (proporcional à massa).</summary>
    public double MassProportional { get; init; }

    /// <summary>Amortecimento de Rayleigh C = a·M + b·K: coeficiente b (proporcional à rigidez).</summary>
    public double StiffnessProportional { get; init; }

    /// <summary>
    /// Superposição modal: soma a resposta estática dos modos que ficaram de fora (correção estática, ou aceleração
    /// modal), para a carga e para a aceleração da base. Falso = só os modos calculados.
    /// </summary>
    public bool StaticCorrection { get; init; } = true;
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

    /// <summary>Avisos da integração (passo grande para o período da resposta ou para o registro dado).</summary>
    public IReadOnlyList<Reacao.Core.Diagnostics.Diagnostic> Diagnostics { get; init; } = [];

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
    public static TimeHistoryResult RunModal(
        ModalResult modal,
        TimeHistoryOptions options)
    {
        using var scope = AnalysisScope.Enter("histórico no tempo (superposição modal)");
        return RunModalCore(modal, options);
    }

    /// <summary>
    /// A mesma análise, com cancelamento e progresso: <paramref name="cancellationToken"/> é conferido entre passos e
    /// iterações (interrompe com <see cref="OperationCanceledException"/>) e <paramref name="progress"/> recebe o
    /// andamento (<see cref="AnalysisProgress"/>). O resultado é o mesmo da outra sobrecarga.
    /// </summary>
    public static TimeHistoryResult RunModal(
        ModalResult modal,
        TimeHistoryOptions options,
        CancellationToken cancellationToken,
        IProgress<AnalysisProgress>? progress = null)
    {
        using var scope = AnalysisScope.Enter("histórico no tempo (superposição modal)", cancellationToken, progress);
        return RunModalCore(modal, options);
    }

    /// <summary>Corpo da análise (o contexto de cancelamento e progresso já está aberto).</summary>
    private static TimeHistoryResult RunModalCore(ModalResult modal, TimeHistoryOptions options)
    {
        var model = modal.Model ?? throw new ArgumentException("O resultado modal não veio de ModalAnalysis.Run.", nameof(modal));
        CheckDamping(options);
        var steps = StepCount(options);
        var times = Enumerable.Range(0, steps + 1).Select(i => i * options.TimeStep).ToArray();
        var load = LoadVector(model, modal.Stiffness, options, out var fixedState);

        var basis = new List<Func<AnalysisResult>>();
        var coordinates = new List<double[]>();
        foreach (var mode in modal.Modes)
        {
            AnalysisScope.Step(coordinates.Count, modal.Modes.Count);
            var w = mode.AngularFrequency;
            var zeta = options.ModalDamping + options.MassProportional / (2 * w) + options.StiffnessProportional * w / 2;
            if (!(zeta >= 0))
            {
                throw new ArgumentException($"O modo {mode.Number} ficou com amortecimento negativo ({zeta:F3}).", nameof(options));
            }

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
                    + modalLoad * (LoadFactor(options, times[i]));
            }

            coordinates.Add(IntegrateOscillator(w, zeta, options.TimeStep, p));
            var vector = mode.Vector;
            basis.Add(() => ModalAnalysis.Recover(model, modal.Stiffness, vector));
        }

        if (options.StaticCorrection)
            AddStaticCorrection(modal, load, options, times, basis, coordinates);
        AddFixedState(basis, coordinates, fixedState, options, times);
        return new TimeHistoryResult(times, basis, coordinates.ToArray());
    }

    /// <summary>
    /// Integração direta pelo método de Newmark com aceleração média constante (γ = 1/2, β = 1/4; é o método de
    /// Hilber-Hughes-Taylor com α = 0), incondicionalmente estável, com amortecimento de Rayleigh.
    /// </summary>
    public static TimeHistoryResult RunDirect(
        StructuralModel model,
        TimeHistoryOptions options,
        ModalOptions? massOptions = null)
    {
        using var scope = AnalysisScope.Enter("histórico no tempo (integração direta)");
        return RunDirectCore(model, options, massOptions);
    }

    /// <summary>
    /// A mesma análise, com cancelamento e progresso: <paramref name="cancellationToken"/> é conferido entre passos e
    /// iterações (interrompe com <see cref="OperationCanceledException"/>) e <paramref name="progress"/> recebe o
    /// andamento (<see cref="AnalysisProgress"/>). O resultado é o mesmo da outra sobrecarga.
    /// </summary>
    public static TimeHistoryResult RunDirect(
        StructuralModel model,
        TimeHistoryOptions options,
        CancellationToken cancellationToken,
        IProgress<AnalysisProgress>? progress = null,
        ModalOptions? massOptions = null)
    {
        using var scope = AnalysisScope.Enter("histórico no tempo (integração direta)", cancellationToken, progress);
        return RunDirectCore(model, options, massOptions);
    }

    /// <summary>Corpo da análise (o contexto de cancelamento e progresso já está aberto).</summary>
    private static TimeHistoryResult RunDirectCore(StructuralModel model, TimeHistoryOptions options, ModalOptions? massOptions = null)
    {
        massOptions ??= new ModalOptions();
        CheckDamping(options);
        var axial = massOptions.StiffnessCase is null ? null : StiffnessState.From(model, massOptions.StiffnessCase);
        LinearStaticAnalysis.RunOnce(model, new LoadCase("dinâmica"), StiffnessState.Options(axial, massOptions), out var snapshot);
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
            var g = LoadFactor(options, t);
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
            ?? throw new InvalidOperationException("A matriz efetiva da integração não é positiva definida.").With("HISTORICO_MATRIZ_NAO_POSITIVA");
        var u = new double[n];
        var v = new double[n];
        var history = new double[n][];
        for (var i = 0; i < n; i++)
        {
            history[i] = new double[steps + 1];
        }

        // Condição inicial consistente (parte do repouso nos graus com massa). Graus sem massa (giros sem inércia) são
        // restrições algébricas: se F(0) age neles, ficam em equilíbrio estático K_ss·u_s = F_s com u_m = 0; depois
        // M·ü₀ = F(0) − K·u₀ nos graus com massa. Sem isso o primeiro passo teria um transiente espúrio.
        var force0 = Force(0);
        var start = MasslessStart(k, m, force0);
        if (start is not null)
        {
            for (var i = 0; i < n; i++)
            {
                u[i] = start[i];
                history[i][0] = start[i];
            }

            var ku = k.Multiply(start);
            for (var i = 0; i < n; i++)
            {
                force0[i] -= ku[i];
            }
        }

        var acc = InitialAcceleration(m, force0);
        for (var step = 1; step <= steps; step++)
        {
            AnalysisScope.Step(step - 1, steps);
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
        return new TimeHistoryResult(times, basis, coordinates.ToArray()) { Diagnostics = StepWarnings(k, m, history, options) };
    }

    /// <summary>
    /// Passo grande demais para a integração direta. O período que domina a resposta sai do quociente de Rayleigh
    /// uᵀKu/uᵀMu no instante de maior deslocamento; com Δt acima de T/10 a aceleração média alonga o período (≈ π²/12·(Δt/T)²)
    /// e o pico entre dois passos pode ficar de fora (Chopra, Dynamics of Structures, seç. 5.3; Logan, 4ª ed., seç. 16.3).
    /// Registro dado com pontos mais juntos que Δt também perde picos: o passo só lê a função nos seus instantes.
    /// </summary>
    internal static IReadOnlyList<Reacao.Core.Diagnostics.Diagnostic> StepWarnings(SparseMatrix k, SparseMatrix m, double[][] history, TimeHistoryOptions options)
    {
        var notes = new List<Reacao.Core.Diagnostics.Diagnostic>();
        var dt = options.TimeStep;
        var n = history.Length;
        var steps = n == 0 ? 0 : history[0].Length;
        var peak = Enumerable.Range(0, steps).Select(s => (Step: s, Norm: Enumerable.Range(0, n).Sum(i => history[i][s] * history[i][s]))).MaxBy(x => x.Norm);
        if (peak.Norm > 0)
        {
            var u = Enumerable.Range(0, n).Select(i => history[i][peak.Step]).ToArray();
            double Quad(SparseMatrix a) => a.Multiply(u).Zip(u, (x, y) => x * y).Sum();
            var (ku, mu) = (Quad(k), Quad(m));
            if (ku > 0 && mu > 0)
            {
                var period = 2 * Math.PI * Math.Sqrt(mu / ku);
                if (dt > period / 10)
                    notes.Add(new("HISTORICO_PASSO_GRANDE", string.Create(System.Globalization.CultureInfo.GetCultureInfo("pt-BR"),
                        $"O passo de {dt:0.####} s passa de um décimo do período que domina a resposta ({period:0.####} s): a integração alonga o período e pode perder o pico. Use um passo de até {period / 10:0.####} s.")));
            }
        }

        foreach (var (name, f) in new[] { ("aceleração da base", options.GroundAcceleration), ("função da carga", options.LoadFunction) })
        {
            if (f is null || f.Times.Count < 2)
                continue;
            var finest = f.Times.Zip(f.Times.Skip(1), (a, b) => b - a).Min();
            if (finest < dt * (1 - 1e-9))
                notes.Add(new("HISTORICO_PASSO_MAIOR_QUE_REGISTRO", string.Create(System.Globalization.CultureInfo.GetCultureInfo("pt-BR"),
                    $"A {name} tem pontos a cada {finest:0.####} s, menos que o passo de {dt:0.####} s: os picos entre dois passos ficam de fora. Use um passo de até {finest:0.####} s.")));
        }

        return notes;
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

    internal static int StepCount(TimeHistoryOptions options)
    {
        if (options.TimeStep <= 0 || options.Duration <= 0)
        {
            throw new ArgumentException("O passo e a duração precisam ser positivos.", nameof(options));
        }

        if (!double.IsFinite(options.TimeStep) || !double.IsFinite(options.Duration))
        {
            throw new ArgumentException("O passo e a duração precisam ser números finitos.", nameof(options));
        }

        // A duração precisa ser múltipla do passo: com Round, 10 s em passos de 0,3 s parariam em 9,9 s sem aviso.
        var steps = (int)Math.Round(options.Duration / options.TimeStep);
        if (steps < 1 || Math.Abs(steps * options.TimeStep - options.Duration) > 1e-9 * options.Duration)
        {
            throw new ArgumentException(
                $"A duração ({options.Duration}) precisa ser um múltiplo inteiro do passo ({options.TimeStep}); o múltiplo mais próximo é {Math.Max(steps, 1) * options.TimeStep}.",
                nameof(options));
        }

        return steps;
    }

    /// <summary>
    /// Fator do caso de carga no instante t: a função do tempo, ou 1 (carga constante, aplicada de repente em t = 0)
    /// quando há caso de carga sem função — o mesmo que o histórico com ligações não lineares. Antes esta análise
    /// lia zero nesse caso e ignorava a carga sem avisar.
    /// </summary>
    internal static double LoadFactor(TimeHistoryOptions options, double t) =>
        options.LoadFunction?.At(t) ?? (options.Load is null ? 0.0 : 1.0);

    /// <summary>Amortecimento não negativo: valores negativos injetam energia e fazem a resposta crescer sem causa física.</summary>
    internal static void CheckDamping(TimeHistoryOptions options)
    {
        if (!(options.ModalDamping >= 0) || !(options.MassProportional >= 0) || !(options.StiffnessProportional >= 0))
        {
            throw new ArgumentException(
                "O amortecimento modal e os coeficientes de Rayleigh (proporcionais à massa e à rigidez) não podem ser negativos.", nameof(options));
        }
    }

    /// <summary>Vetor de cargas do caso dinâmico e o estado de engastamento (todas as incógnitas nulas) das cargas de barra.</summary>
    private static double[]? LoadVector(
        StructuralModel model, StiffnessState? axial, TimeHistoryOptions options, out Func<AnalysisResult>? fixedState)
    {
        fixedState = null;
        if (options.Load is null)
        {
            return null;
        }

        var loadCase = options.Load;
        LinearStaticAnalysis.RunOnce(
            model, loadCase, StiffnessState.Options(axial), out var snapshot);
        var zeros = new double[snapshot.Independent.Length];
        fixedState = () => ModalAnalysis.Recover(model, axial, zeros, loadCase);
        return snapshot.ReducedLoad;
    }

    /// <summary>
    /// Correção estática dos modos cortados (Cook, Malkus e Plesha, 3ª ed., seç. 13.11; Chopra, Dynamics of Structures,
    /// seç. 12.12): para cada excitação f·g(t), os modos de fora respondem quase estáticos, com
    /// u_c = K⁻¹·f − Σ φᵢ·(φᵢᵀ·f)/ωᵢ², somado com a coordenada g(t). Na base, f = −M·r e g(t) = a_g(t).
    /// </summary>
    private static void AddStaticCorrection(ModalResult modal, double[]? load, TimeHistoryOptions options, double[] times,
        List<Func<AnalysisResult>> basis, List<double[]> coordinates)
    {
        if (modal.Snapshot is not { } snapshot || modal.Model is not { } model)
            return;
        var excitations = new List<(double[] Force, double[] Factor)>();
        if (load is not null)
            excitations.Add((load, times.Select(t => LoadFactor(options, t)).ToArray()));
        if (options.GroundAcceleration is { } ground && snapshot.Extra is { } mass)
            excitations.Add((mass.Multiply(snapshot.Influence((int)options.GroundDirection)).Select(x => -x).ToArray(), times.Select(ground.At).ToArray()));
        if (excitations.Count == 0)
            return;
        var chol = Cholesky.TryFactor(snapshot.Stiffness, out _);
        if (chol is null)
            return;
        foreach (var (force, factor) in excitations)
        {
            var u = chol.Solve(force);
            var full = ModalAnalysis.Dot(u, force);
            foreach (var mode in modal.Modes)
            {
                var c = ModalAnalysis.Dot(mode.Vector, force) / (mode.AngularFrequency * mode.AngularFrequency);
                for (var i = 0; i < u.Length; i++)
                    u[i] -= c * mode.Vector[i];
            }

            // Energia estática que sobra fora dos modos: desprezível quando eles já a levam quase toda.
            if (!(full > 0) || ModalAnalysis.Dot(u, force) <= 1e-9 * full)
                continue;
            basis.Add(() => ModalAnalysis.Recover(model, modal.Stiffness, u));
            coordinates.Add(factor);
        }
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
        coordinates.Add(times.Select(t => LoadFactor(options, t)).ToArray());
    }

    /// <summary>
    /// Deslocamentos iniciais dos graus sem massa em equilíbrio estático com a força inicial (graus com massa parados);
    /// nulo quando a força inicial não age em nenhum grau sem massa.
    /// </summary>
    internal static double[]? MasslessStart(SparseMatrix k, SparseMatrix m, double[] f)
    {
        var n = f.Length;
        var scale = Enumerable.Range(0, n).Select(i => Math.Abs(m[i, i])).DefaultIfEmpty(0).Max();
        var massless = Enumerable.Range(0, n).Where(i => Math.Abs(m[i, i]) <= 1e-12 * scale).ToArray();
        var forceScale = f.Select(Math.Abs).DefaultIfEmpty(0).Max();
        if (massless.Length == 0 || forceScale == 0 || massless.All(i => Math.Abs(f[i]) <= 1e-14 * forceScale))
        {
            return null;
        }

        var position = new int[n];
        Array.Fill(position, -1);
        for (var a = 0; a < massless.Length; a++)
        {
            position[massless[a]] = a;
        }

        var kss = new SparseMatrix(massless.Length);
        for (var a = 0; a < massless.Length; a++)
        {
            foreach (var (j, value) in k.Row(massless[a]))
            {
                if (position[j] >= 0)
                {
                    kss[a, position[j]] = value;
                }
            }
        }

        var solution = (Cholesky.TryFactor(kss, out _)
            ?? throw new InvalidOperationException("Os graus de liberdade sem massa não têm rigidez própria: a carga inicial neles não tem equilíbrio estático.").With("HISTORICO_SEM_MASSA_SEM_RIGIDEZ"))
            .Solve(massless.Select(i => f[i]).ToArray());
        var u = new double[n];
        for (var a = 0; a < massless.Length; a++)
        {
            u[massless[a]] = solution[a];
        }

        return u;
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
