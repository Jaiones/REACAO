using Reacao.Core.Model;
using Reacao.Solver.Linear;

namespace Reacao.Solver;

/// <summary>Lei força × deformação (e velocidade) de um elemento de ligação não linear.</summary>
public abstract record LinkLaw
{
    /// <summary>Força e rigidez tangente para a deformação <paramref name="d"/> e a velocidade <paramref name="v"/>.</summary>
    internal abstract (double Force, double Stiffness, double Damping) Evaluate(double d, double v, double plastic);

    /// <summary>Deformação plástica depois de o passo convergir.</summary>
    internal virtual double Commit(double d, double plastic) => plastic;

    /// <summary>
    /// Folga (só compressão): reage quando o encurtamento passa da abertura, f = k·(d + abertura) para d &lt; −abertura.
    /// Apoio de contato, batente, choque entre edifícios.
    /// </summary>
    public static LinkLaw Gap(double stiffness, double opening = 0) => new GapLaw(stiffness, opening, -1);

    /// <summary>Gancho (só tração): reage quando o alongamento passa da abertura. Tirante com folga, cabo frouxo.</summary>
    public static LinkLaw Hook(double stiffness, double opening = 0) => new GapLaw(stiffness, opening, 1);

    /// <summary>
    /// Mola elástica não linear por pontos (deformação, força), ímpar quando só o lado positivo é dado; depois do
    /// último ponto a força fica constante. Curvas p-y, t-z e q-z de estacas, apoios com rigidez variável.
    /// </summary>
    public static LinkLaw MultiLinear(IReadOnlyList<(double Deformation, double Force)> points) => new MultiLinearLaw(points);

    /// <summary>Amortecedor viscoso: f = c·|v|^α·sinal(v). Com α = 1 é o amortecedor linear.</summary>
    public static LinkLaw Damper(double coefficient, double exponent = 1.0) => new DamperLaw(coefficient, exponent);

    /// <summary>
    /// Mola elastoplástica bilinear com encruamento cinemático: rigidez inicial k, força de escoamento Fy e razão
    /// entre a rigidez depois do escoamento e a inicial. Dissipador metálico, mola de solo com plastificação,
    /// isolador de borracha com núcleo de chumbo.
    /// </summary>
    public static LinkLaw Plastic(double stiffness, double yieldForce, double postYieldRatio = 0) =>
        new PlasticLaw(stiffness, yieldForce, postYieldRatio);

    /// <summary>
    /// Isolador de pêndulo com atrito numa direção horizontal, com carga vertical constante W: força restauradora
    /// W/R·d mais o atrito μ·W, este com rigidez elástica inicial k antes de deslizar (Zayas e Low, "A simple pendulum
    /// technique for achieving seismic isolation", Earthquake Spectra, 1990). O atrito não varia com a velocidade
    /// nem com a força normal.
    /// </summary>
    public static LinkLaw FrictionPendulum(double weight, double radius, double friction, double stiffness)
    {
        // Soma em paralelo: mola W/R e elemento elastoplástico (k, μW) = bilinear com k1 = k + W/R.
        var restoring = weight / radius;
        return new PlasticLaw(stiffness + restoring, friction * weight * (stiffness + restoring) / stiffness, restoring / (stiffness + restoring));
    }

    private sealed record GapLaw(double Stiffness, double Opening, int Sign) : LinkLaw
    {
        internal override (double, double, double) Evaluate(double d, double v, double plastic)
        {
            var travel = Sign * d - Opening;
            return travel > 0 ? (Sign * Stiffness * travel, Stiffness, 0) : (0, 0, 0);
        }
    }

    private sealed record MultiLinearLaw(IReadOnlyList<(double Deformation, double Force)> Points) : LinkLaw
    {
        internal override (double, double, double) Evaluate(double d, double v, double plastic)
        {
            var odd = Points[0].Deformation >= 0;
            var x = odd ? Math.Abs(d) : d;
            var sign = odd && d < 0 ? -1.0 : 1.0;
            double x0 = odd ? 0 : Points[0].Deformation, f0 = odd ? 0 : Points[0].Force;
            if (!odd && x <= x0)
            {
                return (f0, 0, 0);
            }

            foreach (var (x1, f1) in odd ? Points : Points.Skip(1))
            {
                if (x1 <= x0)
                {
                    (x0, f0) = (x1, f1);
                    continue;
                }

                if (x <= x1)
                {
                    var slope = (f1 - f0) / (x1 - x0);
                    return (sign * (f0 + slope * (x - x0)), slope, 0);
                }

                (x0, f0) = (x1, f1);
            }

            return (sign * f0, 0, 0);
        }
    }

    private sealed record DamperLaw(double Coefficient, double Exponent) : LinkLaw
    {
        internal override (double, double, double) Evaluate(double d, double v, double plastic)
        {
            if (Exponent == 1.0)
            {
                return (Coefficient * v, 0, Coefficient);
            }

            // Derivada limitada perto de v = 0 (α < 1 tem inclinação infinita na origem).
            var speed = Math.Max(Math.Abs(v), 1e-9);
            return (Coefficient * Math.Pow(Math.Abs(v), Exponent) * Math.Sign(v), 0, Coefficient * Exponent * Math.Pow(speed, Exponent - 1));
        }
    }

    private sealed record PlasticLaw(double Stiffness, double YieldForce, double Ratio) : LinkLaw
    {
        private (double Force, double Stiffness, double Plastic) Solve(double d, double plastic)
        {
            // Parcela elástica r·k·d em paralelo com a elastoplástica perfeita (1 − r)·k, que escoa em (1 − r)·Fy.
            var k = (1 - Ratio) * Stiffness;
            var limit = (1 - Ratio) * YieldForce;
            var trial = k * (d - plastic);
            if (Math.Abs(trial) <= limit)
            {
                return (Ratio * Stiffness * d + trial, Stiffness, plastic);
            }

            var force = Math.Sign(trial) * limit;
            return (Ratio * Stiffness * d + force, Ratio * Stiffness, d - force / k);
        }

        internal override (double, double, double) Evaluate(double d, double v, double plastic)
        {
            var (force, stiffness, _) = Solve(d, plastic);
            return (force, stiffness, 0);
        }

        internal override double Commit(double d, double plastic) => Solve(d, plastic).Plastic;
    }
}

/// <summary>
/// Elemento de ligação não linear entre dois nós (ou entre um nó e o terreno, com <paramref name="Second"/> nulo),
/// que trabalha numa direção: a deformação é o deslocamento do segundo nó menos o do primeiro, projetado em
/// <paramref name="Direction"/> (alongamento positivo); com o terreno, é o deslocamento do nó nessa direção.
/// Com <see cref="Rotational"/>, a deformação é a rotação relativa em torno da direção.
/// </summary>
public sealed record NonlinearLink(Node First, Node? Second, Vector3 Direction, LinkLaw Law)
{
    public bool Rotational { get; init; }
}

/// <summary>Estado de um passo da análise estática não linear com ligações.</summary>
public sealed record NonlinearLinkStep(
    double LoadFactor, CombinedResult State, IReadOnlyList<(double Deformation, double Force)> Links, int Iterations);

/// <summary>Resposta no tempo de uma análise não linear com ligações.</summary>
public sealed class NonlinearHistory
{
    private readonly LinearStaticAnalysis.Snapshot _snapshot;
    private readonly double[][] _q;
    private readonly Dictionary<int, int> _position;

    internal NonlinearHistory(
        double[] times, LinearStaticAnalysis.Snapshot snapshot, double[][] q, double[][] linkDeformation, double[][] linkForce)
    {
        Times = times;
        _snapshot = snapshot;
        _q = q;
        LinkDeformations = linkDeformation;
        LinkForces = linkForce;
        _position = NonlinearLinkAnalysis.Positions(snapshot);
    }

    public IReadOnlyList<double> Times { get; }

    /// <summary>Deformação de cada ligação em cada instante [ligação][instante].</summary>
    public IReadOnlyList<double[]> LinkDeformations { get; }

    /// <summary>Força de cada ligação em cada instante [ligação][instante].</summary>
    public IReadOnlyList<double[]> LinkForces { get; }

    /// <summary>Histórico de um deslocamento de nó: componente 0 a 5 = Ux, Uy, Uz, Rx, Ry, Rz (relativo ao terreno).</summary>
    public double[] Displacement(Node node, int component)
    {
        var row = NonlinearLinkAnalysis.Row(_snapshot, _position, node, component);
        return _q.Select(q => row.Sum(t => t.Coefficient * q[t.Q])).ToArray();
    }
}

/// <summary>
/// Análises com elementos de ligação não lineares sobre uma estrutura linear: estática por passos de carga e
/// histórico no tempo por integração direta (Newmark com aceleração média constante), com iteração de Newton-Raphson
/// em cada passo. A estrutura entra pela sua rigidez e massa lineares; a não linearidade fica concentrada nas
/// ligações. Referências: Cook, Malkus e Plesha, Concepts and Applications of Finite Element Analysis, 3ª ed., cap. 13
/// (integração direta) e cap. 17 (Newton-Raphson); Chopra, Dynamics of Structures, cap. 5 (método de Newmark para
/// sistemas não lineares).
/// </summary>
public static class NonlinearLinkAnalysis
{
    internal static Dictionary<int, int> Positions(LinearStaticAnalysis.Snapshot snapshot)
    {
        var position = new Dictionary<int, int>();
        for (var i = 0; i < snapshot.Free.Length; i++)
        {
            position[snapshot.Free[i]] = i;
        }

        return position;
    }

    /// <summary>Um deslocamento de nó como combinação das incógnitas independentes.</summary>
    internal static List<(int Q, double Coefficient)> Row(
        LinearStaticAnalysis.Snapshot snapshot, Dictionary<int, int> position, Node node, int component)
    {
        var index = -1;
        for (var i = 0; i < snapshot.Nodes.Count; i++)
        {
            if (ReferenceEquals(snapshot.Nodes[i], node) || snapshot.Nodes[i].Id == node.Id)
            {
                index = i;
                break;
            }
        }

        if (index < 0)
        {
            throw new ArgumentException($"O nó {node.Id} não pertence ao modelo.");
        }

        if (snapshot.InclinedNodes.Any(n => n.Offset == 6 * index))
        {
            throw new NotSupportedException($"O nó {node.Id} tem apoio inclinado: ligações não lineares e históricos nesse nó não são aceitos.");
        }

        if (!position.TryGetValue(6 * index + component, out var free))
        {
            return new List<(int, double)>();
        }

        return snapshot.Transform is null ? new List<(int, double)> { (free, 1.0) } : snapshot.Transform[free];
    }

    private static List<(int Q, double Coefficient)>[] LinkRows(
        LinearStaticAnalysis.Snapshot snapshot, IReadOnlyList<NonlinearLink> links)
    {
        var position = Positions(snapshot);
        var rows = new List<(int, double)>[links.Count];
        for (var l = 0; l < links.Count; l++)
        {
            var link = links[l];
            var direction = link.Direction.Normalized();
            var components = new[] { direction.X, direction.Y, direction.Z };
            var terms = new Dictionary<int, double>();
            void Add(Node node, double sign)
            {
                for (var c = 0; c < 3; c++)
                {
                    if (components[c] == 0)
                    {
                        continue;
                    }

                    foreach (var (q, coefficient) in Row(snapshot, position, node, c + (link.Rotational ? 3 : 0)))
                    {
                        terms[q] = terms.GetValueOrDefault(q) + sign * components[c] * coefficient;
                    }
                }
            }

            if (link.Second is null)
            {
                Add(link.First, 1.0);
            }
            else
            {
                Add(link.First, -1.0);
                Add(link.Second, 1.0);
            }

            rows[l] = terms.Select(kv => (kv.Key, kv.Value)).ToList();
        }

        return rows;
    }

    private static double Deformation(List<(int Q, double Coefficient)> row, double[] q) => row.Sum(t => t.Coefficient * q[t.Q]);

    /// <summary>
    /// Análise estática não linear: o caso de carga cresce em passos iguais e cada passo é equilibrado por Newton.
    /// </summary>
    public static IReadOnlyList<NonlinearLinkStep> RunStatic(
        StructuralModel model, LoadCase loadCase, IReadOnlyList<NonlinearLink> links, int steps = 10,
        double tolerance = 1e-9, int maxIterations = 60)
    {
        LinearStaticAnalysis.RunOnce(model, loadCase, new LinearStaticAnalysis.SolveOptions { AssembleOnly = true }, out var snapshot);
        var k = snapshot.Stiffness;
        var load = snapshot.ReducedLoad;
        var n = load.Length;
        var rows = LinkRows(snapshot, links);
        var plastic = new double[links.Count];
        var q = new double[n];
        var homogeneous = new LoadCase(loadCase.Name);
        var zeros = new double[n];
        var fixedState = ModalAnalysis.Recover(model, null, zeros, loadCase);
        var none = new HashSet<int>();
        var scale = Math.Max(load.Max(Math.Abs), double.Epsilon);
        var stiffnessScale = Enumerable.Range(0, n).Max(i => Math.Abs(k[i, i]));
        var results = new List<NonlinearLinkStep>();
        for (var step = 1; step <= steps; step++)
        {
            var lambda = (double)step / steps;
            var converged = false;
            var iterations = 0;
            var state = new (double D, double F)[links.Count];
            for (var iteration = 1; iteration <= maxIterations; iteration++)
            {
                iterations = iteration;
                var residual = k.Multiply(q);
                var tangent = new SparseMatrix(n);
                for (var i = 0; i < n; i++)
                {
                    residual[i] = lambda * load[i] - residual[i];
                    foreach (var (j, value) in k.Row(i))
                    {
                        tangent[i, j] = value;
                    }
                }

                for (var l = 0; l < links.Count; l++)
                {
                    var d = Deformation(rows[l], q);
                    var (force, stiffness, _) = links[l].Law.Evaluate(d, 0, plastic[l]);
                    state[l] = (d, force);
                    foreach (var (a, ca) in rows[l])
                    {
                        residual[a] -= ca * force;
                        foreach (var (b, cb) in rows[l])
                        {
                            tangent[a, b] += stiffness * ca * cb;
                        }
                    }
                }

                // Piso de arredondamento: K·q é a diferença de parcelas da ordem de K_ii·q.
                var norm = residual.Max(Math.Abs);
                var roundoff = 1e-13 * stiffnessScale * q.Max(Math.Abs);
                if (norm <= Math.Max(roundoff, tolerance * Math.Max(lambda * scale, state.Select(s => Math.Abs(s.F)).DefaultIfEmpty(0).Max())))
                {
                    converged = true;
                    break;
                }

                var chol = Cholesky.TryFactor(tangent, out _)
                    ?? throw new InvalidOperationException(
                        $"A estrutura ficou sem rigidez no passo {step} de {steps} (fator de carga {lambda:G4}): as ligações chegaram ao patamar e formou-se um mecanismo.");
                var delta = chol.Solve(residual);
                for (var i = 0; i < n; i++)
                {
                    q[i] += delta[i];
                }
            }

            if (!converged)
            {
                throw new InvalidOperationException($"A análise não linear com ligações não convergiu no passo {step} de {steps}.");
            }

            for (var l = 0; l < links.Count; l++)
            {
                plastic[l] = links[l].Law.Commit(state[l].D, plastic[l]);
            }

            var deformed = ModalAnalysis.Recover(model, null, (double[])q.Clone(), homogeneous);
            results.Add(new NonlinearLinkStep(
                lambda,
                new CombinedResult(loadCase.Name, new[] { (deformed, 1.0, (IReadOnlySet<int>)none), (fixedState, lambda, none) }, none, Array.Empty<string>()),
                state.Select(s => (s.D, s.F)).ToList(),
                iterations));
        }

        return results;
    }

    /// <summary>
    /// Histórico no tempo não linear por integração direta: aceleração do terreno e/ou carga variável no tempo,
    /// amortecimento de Rayleigh na estrutura e ligações não lineares. Parte do repouso.
    /// </summary>
    /// <param name="initialLoad">
    /// Carga estática que já atua antes do histórico e continua durante ele (peso próprio, protensão): a estrutura
    /// parte do equilíbrio estático não linear sob essa carga, com as ligações no estado correspondente.
    /// </param>
    public static NonlinearHistory RunTimeHistory(
        StructuralModel model, TimeHistoryOptions options, IReadOnlyList<NonlinearLink> links, ModalOptions? massOptions = null,
        double tolerance = 1e-9, int maxIterations = 40, LoadCase? initialLoad = null)
    {
        massOptions ??= new ModalOptions();
        var loadCase = options.Load ?? new LoadCase("dinâmica");
        LinearStaticAnalysis.RunOnce(
            model,
            loadCase,
            new LinearStaticAnalysis.SolveOptions { AssembleOnly = true, Mass = massOptions.Mass, MaterialMass = massOptions.MaterialMass, NodalMasses = massOptions.NodalMasses },
            out var snapshot);
        var k = snapshot.Stiffness;
        var m = snapshot.Extra!;
        var n = snapshot.Independent.Length;
        var dt = options.TimeStep;
        var steps = (int)Math.Round(options.Duration / dt);
        var times = Enumerable.Range(0, steps + 1).Select(i => i * dt).ToArray();
        var rows = LinkRows(snapshot, links);
        var groundForce = m.Multiply(snapshot.Influence((int)options.GroundDirection));
        var load = options.Load is null ? null : snapshot.ReducedLoad;
        double a = options.MassProportional, b = options.StiffnessProportional;

        // Estado inicial: equilíbrio estático sob a carga permanente, em passos, com as ligações.
        var q = new double[n];
        var plastic = new double[links.Count];
        var initialState = new (double D, double F)[links.Count];
        double[]? permanent = null;
        if (initialLoad is not null)
        {
            LinearStaticAnalysis.RunOnce(model, initialLoad, new LinearStaticAnalysis.SolveOptions { AssembleOnly = true }, out var preload);
            permanent = preload.ReducedLoad;
            var scale = Math.Max(permanent.Max(Math.Abs), double.Epsilon);
            var stiffnessScale = Enumerable.Range(0, n).Max(i => Math.Abs(k[i, i]));
            const int preloadSteps = 10;
            for (var step = 1; step <= preloadSteps; step++)
            {
                var lambda = (double)step / preloadSteps;
                var done = false;
                for (var iteration = 1; iteration <= 60 && !done; iteration++)
                {
                    var residual = k.Multiply(q);
                    var tangent = new SparseMatrix(n);
                    for (var i = 0; i < n; i++)
                    {
                        residual[i] = lambda * permanent[i] - residual[i];
                        foreach (var (j, value) in k.Row(i))
                        {
                            tangent[i, j] = value;
                        }
                    }

                    for (var l = 0; l < links.Count; l++)
                    {
                        var d = Deformation(rows[l], q);
                        var (force, stiffness, _) = links[l].Law.Evaluate(d, 0, plastic[l]);
                        initialState[l] = (d, force);
                        foreach (var (ia, ca) in rows[l])
                        {
                            residual[ia] -= ca * force;
                            foreach (var (ib, cb) in rows[l])
                            {
                                tangent[ia, ib] += stiffness * ca * cb;
                            }
                        }
                    }

                    var roundoff = 1e-13 * stiffnessScale * q.Max(Math.Abs);
                    if (residual.Max(Math.Abs) <= Math.Max(roundoff, tolerance * Math.Max(lambda * scale, initialState.Select(st => Math.Abs(st.F)).DefaultIfEmpty(0).Max())))
                    {
                        done = true;
                        break;
                    }

                    var factor = Cholesky.TryFactor(tangent, out _)
                        ?? throw new InvalidOperationException("A estrutura não tem rigidez para a carga estática inicial do histórico (mecanismo).");
                    var delta = factor.Solve(residual);
                    for (var i = 0; i < n; i++)
                    {
                        q[i] += delta[i];
                    }
                }

                if (!done)
                {
                    throw new InvalidOperationException("O equilíbrio estático inicial do histórico não linear não convergiu.");
                }

                for (var l = 0; l < links.Count; l++)
                {
                    plastic[l] = links[l].Law.Commit(initialState[l].D, plastic[l]);
                }
            }
        }

        double[] Dynamic(double t)
        {
            var f = new double[n];
            var ag = options.GroundAcceleration?.At(t) ?? 0.0;
            var g = options.LoadFunction?.At(t) ?? (load is null ? 0.0 : 1.0);
            for (var i = 0; i < n; i++)
            {
                f[i] = -groundForce[i] * ag + (load is null ? 0.0 : load[i] * g);
            }

            return f;
        }

        double[] Force(double t)
        {
            var f = Dynamic(t);
            if (permanent is not null)
            {
                for (var i = 0; i < n; i++)
                {
                    f[i] += permanent[i];
                }
            }

            return f;
        }

        // Parte linear da rigidez efetiva: K·(1 + 2b/Δt) + M·(2a/Δt + 4/Δt²).
        var linear = new SparseMatrix(n);
        for (var i = 0; i < n; i++)
        {
            foreach (var (j, value) in k.Row(i))
            {
                linear[i, j] += (1 + 2 * b / dt) * value;
            }

            foreach (var (j, value) in m.Row(i))
            {
                linear[i, j] += (2 * a / dt + 4 / (dt * dt)) * value;
            }
        }

        var v = new double[n];
        // A carga permanente já está equilibrada: só a parcela dinâmica acelera a estrutura no instante inicial.
        var acc = TimeHistoryAnalysis.InitialAcceleration(m, Dynamic(0));
        var history = new double[steps + 1][];
        history[0] = (double[])q.Clone();
        var deformations = links.Select(_ => new double[steps + 1]).ToArray();
        var forces = links.Select(_ => new double[steps + 1]).ToArray();
        for (var l = 0; l < links.Count; l++)
        {
            deformations[l][0] = initialState[l].D;
            forces[l][0] = initialState[l].F;
        }

        // A fatoração da matriz efetiva só é refeita quando a rigidez tangente de alguma ligação muda.
        Cholesky? effective = null;
        double[]? factored = null;
        var forceScale = 0.0;
        for (var step = 1; step <= steps; step++)
        {
            var p = Force(times[step]);
            forceScale = Math.Max(forceScale, p.Max(Math.Abs));
            var next = (double[])q.Clone();
            var state = new (double D, double F)[links.Count];
            var converged = false;
            for (var iteration = 1; iteration <= maxIterations; iteration++)
            {
                var accNext = new double[n];
                var vNext = new double[n];
                var damping = new double[n];
                for (var i = 0; i < n; i++)
                {
                    vNext[i] = 2 / dt * (next[i] - q[i]) - v[i];
                    accNext[i] = 4 / (dt * dt) * (next[i] - q[i]) - 4 / dt * v[i] - acc[i];
                    damping[i] = accNext[i] + a * vNext[i];
                }

                var inertia = m.Multiply(damping);
                var elastic = k.Multiply(next.Select((x, i) => x + b * vNext[i]).ToArray());
                var residual = new double[n];
                for (var i = 0; i < n; i++)
                {
                    residual[i] = p[i] - inertia[i] - elastic[i];
                }

                var linkScale = 0.0;
                var tangents = new double[links.Count];
                for (var l = 0; l < links.Count; l++)
                {
                    var d = Deformation(rows[l], next);
                    var rate = Deformation(rows[l], vNext);
                    var (force, stiffness, viscous) = links[l].Law.Evaluate(d, rate, plastic[l]);
                    state[l] = (d, force);
                    linkScale = Math.Max(linkScale, Math.Abs(force));
                    tangents[l] = stiffness + 2 / dt * viscous;
                    foreach (var (ia, ca) in rows[l])
                    {
                        residual[ia] -= ca * force;
                    }
                }

                var norm = residual.Max(Math.Abs);
                var reference = Math.Max(Math.Max(forceScale, linkScale), Math.Max(inertia.Max(Math.Abs), elastic.Max(Math.Abs)));
                if (iteration > 1 && norm <= tolerance * Math.Max(reference, double.Epsilon))
                {
                    converged = true;
                    break;
                }

                if (effective is null || !tangents.AsSpan().SequenceEqual(factored))
                {
                    var tangent = new SparseMatrix(n);
                    for (var i = 0; i < n; i++)
                    {
                        foreach (var (j, value) in linear.Row(i))
                        {
                            tangent[i, j] = value;
                        }
                    }

                    for (var l = 0; l < links.Count; l++)
                    {
                        foreach (var (ia, ca) in rows[l])
                        {
                            foreach (var (ib, cb) in rows[l])
                            {
                                tangent[ia, ib] += tangents[l] * ca * cb;
                            }
                        }
                    }

                    effective = Cholesky.TryFactor(tangent, out _, 1e-24)
                        ?? throw new InvalidOperationException($"A matriz efetiva não é positiva definida no instante {times[step]:G5}.");
                    factored = tangents;
                }

                var delta = effective.Solve(residual);
                for (var i = 0; i < n; i++)
                {
                    next[i] += delta[i];
                }
            }

            if (!converged)
            {
                throw new InvalidOperationException($"O histórico não linear não convergiu no instante {times[step]:G5}. Reduza o passo de tempo.");
            }

            for (var i = 0; i < n; i++)
            {
                var vNew = 2 / dt * (next[i] - q[i]) - v[i];
                acc[i] = 4 / (dt * dt) * (next[i] - q[i]) - 4 / dt * v[i] - acc[i];
                v[i] = vNew;
                q[i] = next[i];
            }

            history[step] = (double[])q.Clone();
            for (var l = 0; l < links.Count; l++)
            {
                plastic[l] = links[l].Law.Commit(state[l].D, plastic[l]);
                deformations[l][step] = state[l].D;
                forces[l][step] = state[l].F;
            }
        }

        return new NonlinearHistory(times, snapshot, history, deformations, forces);
    }
}
