using Reacao.Core.Model;
using Reacao.Solver.Linear;

namespace Reacao.Solver;

/// <summary>Lei força × deformação (e velocidade) de um elemento de ligação não linear.</summary>
public abstract record LinkLaw
{
    /// <summary>Força e rigidez tangente para a deformação <paramref name="d"/> e a velocidade <paramref name="v"/>.</summary>
    internal abstract (double Force, double Stiffness, double Damping) Evaluate(double d, double v, LinkState state);

    /// <summary>Estado da ligação (deformação plástica etc.) depois de o passo convergir.</summary>
    internal virtual LinkState Commit(double d, LinkState state) => state;

    /// <summary>
    /// Mola elastoplástica com degradação de resistência: a força de escoamento cai com a deformação plástica
    /// acumulada p (soma dos deslizamentos, nos dois sentidos), Fy(p) = Fy0·[ρ + (1 − ρ)·e^(−p/δ)], até o valor
    /// residual ρ·Fy0. Ligações e dissipadores que perdem resistência com os ciclos, solo com amolecimento.
    /// Com <paramref name="stiffnessResidualRatio"/> menor que 1, a rigidez de descarga e recarga cai do mesmo modo,
    /// k(p) = k0·[ρk + (1 − ρk)·e^(−p/δ)].
    /// </summary>
    /// <param name="residualRatio">Razão ρ entre a resistência residual e a inicial (0 a 1).</param>
    /// <param name="decay">Deformação plástica acumulada δ em que a parcela que degrada cai a 1/e.</param>
    /// <param name="stiffnessResidualRatio">Razão ρk entre a rigidez residual e a inicial (1 = a rigidez não degrada).</param>
    public static LinkLaw Degrading(
        double stiffness, double yieldForce, double residualRatio, double decay, double stiffnessResidualRatio = 1.0)
    {
        Positive(stiffness, "rigidez");
        Positive(yieldForce, "força de escoamento");
        Positive(decay, "deformação de degradação");
        InRange(residualRatio, "razão residual de resistência", allowOne: true);
        InRange(stiffnessResidualRatio, "razão residual de rigidez", allowOne: true, allowZero: false);
        return new DegradingLaw(stiffness, yieldForce, residualRatio, decay, stiffnessResidualRatio);
    }

    /// <summary>Número finito e positivo, ou exceção com o nome do parâmetro.</summary>
    private static void Positive(double value, string name)
    {
        if (!(double.IsFinite(value) && value > 0))
        {
            throw new ArgumentException($"A lei da ligação precisa de {name} com valor finito e positivo (recebeu {value}).");
        }
    }

    /// <summary>Número finito não negativo.</summary>
    private static void NonNegative(double value, string name)
    {
        if (!(double.IsFinite(value) && value >= 0))
        {
            throw new ArgumentException($"A lei da ligação precisa de {name} com valor finito e não negativo (recebeu {value}).");
        }
    }

    /// <summary>Razão em [0, 1) ou [0, 1], conforme o caso.</summary>
    private static void InRange(double value, string name, bool allowOne = false, bool allowZero = true)
    {
        var ok = double.IsFinite(value) && (allowZero ? value >= 0 : value > 0) && (allowOne ? value <= 1 : value < 1);
        if (!ok)
        {
            throw new ArgumentException($"A {name} da ligação precisa estar em {(allowZero ? "[0" : "(0")}, 1{(allowOne ? "]" : ")")} (recebeu {value}).");
        }
    }

    /// <summary>
    /// Folga (só compressão): reage quando o encurtamento passa da abertura, f = k·(d + abertura) para d &lt; −abertura.
    /// Apoio de contato, batente, choque entre edifícios.
    /// </summary>
    public static LinkLaw Gap(double stiffness, double opening = 0)
    {
        Positive(stiffness, "rigidez");
        NonNegative(opening, "abertura");
        return new GapLaw(stiffness, opening, -1);
    }

    /// <summary>Gancho (só tração): reage quando o alongamento passa da abertura. Tirante com folga, cabo frouxo.</summary>
    public static LinkLaw Hook(double stiffness, double opening = 0)
    {
        Positive(stiffness, "rigidez");
        NonNegative(opening, "abertura");
        return new GapLaw(stiffness, opening, 1);
    }

    /// <summary>
    /// Mola elástica não linear por pontos (deformação, força), ímpar quando só o lado positivo é dado; depois do
    /// último ponto a força fica constante. Curvas p-y, t-z e q-z de estacas, apoios com rigidez variável.
    /// </summary>
    public static LinkLaw MultiLinear(IReadOnlyList<(double Deformation, double Force)> points)
    {
        ArgumentNullException.ThrowIfNull(points);
        if (points.Count == 0 || points.Any(p => !double.IsFinite(p.Deformation) || !double.IsFinite(p.Force)))
        {
            throw new ArgumentException("A curva multilinear da ligação precisa de pontos (deformação, força) finitos.");
        }

        for (var i = 1; i < points.Count; i++)
        {
            if (!(points[i].Deformation > points[i - 1].Deformation))
            {
                throw new ArgumentException($"As deformações da curva multilinear precisam ser estritamente crescentes (ponto {i + 1}).");
            }
        }

        if (points[0].Deformation >= 0 ? points[0].Deformation == 0 && points[0].Force != 0 : false)
        {
            throw new ArgumentException("Na curva multilinear ímpar, deformação nula precisa ter força nula.");
        }

        return new MultiLinearLaw(points.ToArray());
    }

    /// <summary>Amortecedor viscoso: f = c·|v|^α·sinal(v). Com α = 1 é o amortecedor linear.</summary>
    public static LinkLaw Damper(double coefficient, double exponent = 1.0)
    {
        Positive(coefficient, "constante de amortecimento");
        Positive(exponent, "expoente da velocidade");
        return new DamperLaw(coefficient, exponent);
    }

    /// <summary>
    /// Mola elastoplástica bilinear com encruamento cinemático: rigidez inicial k, força de escoamento Fy e razão
    /// entre a rigidez depois do escoamento e a inicial. Dissipador metálico, mola de solo com plastificação,
    /// isolador de borracha com núcleo de chumbo.
    /// </summary>
    public static LinkLaw Plastic(double stiffness, double yieldForce, double postYieldRatio = 0)
    {
        Positive(stiffness, "rigidez");
        Positive(yieldForce, "força de escoamento");
        InRange(postYieldRatio, "razão de rigidez depois do escoamento");
        return new PlasticLaw(stiffness, yieldForce, postYieldRatio);
    }

    /// <summary>
    /// Isolador de pêndulo com atrito numa direção horizontal, com carga vertical constante W: força restauradora
    /// W/R·d mais o atrito μ·W, este com rigidez elástica inicial k antes de deslizar (Zayas e Low, "A simple pendulum
    /// technique for achieving seismic isolation", Earthquake Spectra, 1990). O atrito não varia com a velocidade
    /// nem com a força normal.
    /// </summary>
    public static LinkLaw FrictionPendulum(double weight, double radius, double friction, double stiffness)
    {
        Positive(weight, "carga vertical");
        Positive(radius, "raio");
        NonNegative(friction, "coeficiente de atrito");
        Positive(stiffness, "rigidez inicial");
        // Soma em paralelo: mola W/R e elemento elastoplástico (k, μW) = bilinear com k1 = k + W/R.
        var restoring = weight / radius;
        return new PlasticLaw(stiffness + restoring, friction * weight * (stiffness + restoring) / stiffness, restoring / (stiffness + restoring));
    }

    private sealed record GapLaw(double Stiffness, double Opening, int Sign) : LinkLaw
    {
        internal override (double, double, double) Evaluate(double d, double v, LinkState state)
        {
            var travel = Sign * d - Opening;
            return travel > 0 ? (Sign * Stiffness * travel, Stiffness, 0) : (0, 0, 0);
        }
    }

    private sealed record MultiLinearLaw(IReadOnlyList<(double Deformation, double Force)> Points) : LinkLaw
    {
        internal override (double, double, double) Evaluate(double d, double v, LinkState state)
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
        internal override (double, double, double) Evaluate(double d, double v, LinkState state)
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

        internal override (double, double, double) Evaluate(double d, double v, LinkState state)
        {
            var (force, stiffness, _) = Solve(d, state.A);
            return (force, stiffness, 0);
        }

        internal override LinkState Commit(double d, LinkState state) => new(Solve(d, state.A).Plastic, 0);
    }

    /// <summary>Estado: A = deformação de força nula (onde a reta elástica cruza o zero), B = deformação plástica acumulada.</summary>
    private sealed record DegradingLaw(double Stiffness, double YieldForce, double Residual, double Decay, double StiffnessResidual) : LinkLaw
    {
        private double Strength(double cumulative) => YieldForce * (Residual + (1 - Residual) * Math.Exp(-cumulative / Decay));

        private double Elastic(double cumulative) => Stiffness * (StiffnessResidual + (1 - StiffnessResidual) * Math.Exp(-cumulative / Decay));

        private (double Force, double Tangent, LinkState State) Solve(double d, LinkState state)
        {
            var k = Elastic(state.B);
            var trial = k * (d - state.A);
            if (Math.Abs(trial) <= Strength(state.B))
            {
                return (trial, k, state);
            }

            // Deslizamento Δ do passo: |trial| − k·Δ = Fy(p + Δ), função crescente de Δ menos decrescente: bissecção.
            double lo = 0, hi = Math.Abs(trial) / k;
            for (var i = 0; i < 100; i++)
            {
                var mid = 0.5 * (lo + hi);
                if (Math.Abs(trial) - k * mid > Strength(state.B + mid))
                {
                    lo = mid;
                }
                else
                {
                    hi = mid;
                }
            }

            var slip = 0.5 * (lo + hi);
            var cumulative = state.B + slip;
            var force = Math.Sign(trial) * Strength(cumulative);
            // Tangente: f = Fy(p) com k·(d − p) = Fy(p) ⇒ df/dd = h·k/(k + h), h = dFy/dp (negativo).
            var h = -YieldForce * (1 - Residual) / Decay * Math.Exp(-cumulative / Decay);
            // A reta de descarga passa pelo ponto atual com a rigidez já degradada.
            return (force, h * k / (k + h), new LinkState(d - force / Elastic(cumulative), cumulative));
        }

        internal override (double, double, double) Evaluate(double d, double v, LinkState state)
        {
            var (force, tangent, _) = Solve(d, state);
            return (force, tangent, 0);
        }

        internal override LinkState Commit(double d, LinkState state) => Solve(d, state).State;
    }
}

/// <summary>Variáveis de história de uma ligação (o significado é da lei).</summary>
internal readonly record struct LinkState(double A, double B);

/// <summary>
/// Isolador de pêndulo com atrito nas duas direções horizontais, com a força normal que estiver atuando: o apoio só
/// trabalha comprimido (rigidez vertical <paramref name="VerticalStiffness"/>; descola se a normal zerar), a força
/// restauradora é N/R·d e o atrito é μ·N na direção contrária ao deslizamento, com rigidez elástica
/// <paramref name="Stiffness"/> antes de deslizar. N é a compressão do instante, de modo que o tombamento e a
/// componente vertical do sismo mudam o atrito e a força restauradora de cada apoio (Zayas e Low, 1990; modelo de
/// plasticidade bidirecional de Nagarajaiah, Reinhorn e Constantinou, "Nonlinear dynamic analysis of 3-D
/// base-isolated structures", Journal of Structural Engineering, 1991). O eixo vertical é o Z global; a deformação
/// é o deslocamento de <paramref name="Second"/> menos o de <paramref name="First"/> (com o terreno, o do nó).
/// O coeficiente de atrito pode variar com a velocidade de deslizamento (<see cref="SlowFriction"/>) e com a pressão
/// de contato (<see cref="PressureExponent"/>).
/// </summary>
public sealed record FrictionPendulumIsolator(
    Node First, Node? Second, double Radius, double Friction, double Stiffness, double VerticalStiffness)
{
    /// <summary>
    /// Coeficiente de atrito em velocidade muito baixa. Quando informado, o atrito varia com a velocidade de
    /// deslizamento v: μ(v) = μ_rápido − (μ_rápido − μ_lento)·e^(−a·|v|), com μ_rápido = <see cref="Friction"/> e
    /// a = <see cref="RateParameter"/> (Constantinou, Mokha e Reinhorn, "Teflon bearings in base isolation II:
    /// modeling", Journal of Structural Engineering, 1990). Na análise estática vale o atrito lento.
    /// </summary>
    public double? SlowFriction { get; init; }

    /// <summary>Parâmetro a da variação do atrito com a velocidade (tempo/comprimento).</summary>
    public double RateParameter { get; init; }

    /// <summary>
    /// Variação do atrito com a pressão de contato: o coeficiente é multiplicado por (N/N_ref)^(−n), com
    /// N_ref = <see cref="ReferenceNormal"/> e n = <see cref="PressureExponent"/> (o atrito do PTFE cai quando a
    /// pressão sobe; n entre 0 e 0,3 nos ensaios de Constantinou, Mokha e Reinhorn, 1990). Zero = não varia.
    /// </summary>
    public double PressureExponent { get; init; }

    /// <summary>Força normal em que o coeficiente de atrito informado foi medido.</summary>
    public double ReferenceNormal { get; init; }
}

/// <summary>Estado de um isolador: deslizamento horizontal, forças horizontais e compressão (positiva).</summary>
public sealed record IsolatorState(double Dx, double Dy, double Fx, double Fy, double Normal);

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
    double LoadFactor, CombinedResult State, IReadOnlyList<(double Deformation, double Force)> Links, int Iterations)
{
    /// <summary>Estado de cada isolador de pêndulo com atrito.</summary>
    public IReadOnlyList<IsolatorState> Isolators { get; init; } = Array.Empty<IsolatorState>();

    /// <summary>
    /// Reações de apoio com as forças dos sólidos plásticos e das cascas em camadas (quando a análise os tem);
    /// sem eles, são as de <see cref="State"/>.
    /// </summary>
    public IReadOnlyDictionary<int, SupportReaction>? Reactions { get; init; }

    /// <summary>Tensão média de cada sólido plástico.</summary>
    public IReadOnlyDictionary<int, SolidStress> SolidStresses { get; init; } = new Dictionary<int, SolidStress>();

    /// <summary>Esforços no centro de cada casca com seção em camadas.</summary>
    public IReadOnlyDictionary<int, ShellForces> LayeredShells { get; init; } = new Dictionary<int, ShellForces>();
}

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

    /// <summary>Estado de cada isolador de pêndulo com atrito em cada instante [isolador][instante].</summary>
    public IReadOnlyList<IsolatorState[]> IsolatorStates { get; init; } = Array.Empty<IsolatorState[]>();

    /// <summary>Total de iterações de equilíbrio em todos os instantes.</summary>
    public int Iterations { get; init; }

    /// <summary>Esforços no centro das cascas em camadas em cada instante [instante][casca] (vazio sem elas).</summary>
    public IReadOnlyList<IReadOnlyDictionary<int, ShellForces>> LayeredShells { get; init; } = Array.Empty<IReadOnlyDictionary<int, ShellForces>>();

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

    private static double Deformation(List<(int Q, double Coefficient)> row, double[] q) => row.Sum(t => t.Coefficient * q[t.Q]);

    /// <summary>
    /// Conjunto das ligações e dos isoladores de uma análise: deformações a partir das incógnitas, forças, rigidez
    /// tangente e estado de cada um.
    /// </summary>
    private sealed class LinkSet
    {
        private readonly IReadOnlyList<NonlinearLink> _links;
        private readonly IReadOnlyList<FrictionPendulumIsolator> _isolators;
        private readonly List<(int Q, double Coefficient)>[] _rows;

        /// <summary>
        /// Parte da deformação de cada ligação que vem de deslocamentos impostos (recalques) em graus restringidos dos
        /// nós dela, por fator unitário: esses graus não são incógnitas e ficariam fora da linha da ligação.
        /// </summary>
        private readonly double[] _offset;

        /// <summary>Fator dos deslocamentos impostos no instante atual (o mesmo das cargas do caso).</summary>
        public double ImposedFactor { get; set; }
        private readonly List<(int Q, double Coefficient)>[][] _isolatorRows;
        private readonly LinkState[] _state;
        private readonly double[][] _slip;
        private readonly double[][] _trialSlip;
        private readonly double[] _force;
        private readonly double[] _tangent;
        private readonly double[][] _isolatorForce;
        private readonly double[][,] _isolatorTangent;

        private readonly IReadOnlyList<INonlinearPart> _extras;

        public LinkSet(
            LinearStaticAnalysis.Snapshot snapshot, IReadOnlyList<NonlinearLink> links, IReadOnlyList<FrictionPendulumIsolator>? isolators,
            IReadOnlyList<INonlinearPart>? extras = null, LoadCase? imposed = null)
        {
            _extras = extras ?? Array.Empty<INonlinearPart>();
            _links = links;
            _isolators = isolators ?? Array.Empty<FrictionPendulumIsolator>();
            var position = Positions(snapshot);
            List<(int, double)> Relative(Node first, Node? second, double[] components, int offset)
            {
                var terms = new Dictionary<int, double>();
                void Add(Node node, double sign)
                {
                    for (var c = 0; c < 3; c++)
                    {
                        if (components[c] == 0)
                        {
                            continue;
                        }

                        foreach (var (q, coefficient) in Row(snapshot, position, node, c + offset))
                        {
                            terms[q] = terms.GetValueOrDefault(q) + sign * components[c] * coefficient;
                        }
                    }
                }

                if (second is null)
                {
                    Add(first, 1.0);
                }
                else
                {
                    Add(first, -1.0);
                    Add(second, 1.0);
                }

                return terms.Select(kv => (kv.Key, kv.Value)).ToList();
            }

            _rows = links.Select(link =>
            {
                var direction = link.Direction.Normalized();
                return Relative(link.First, link.Second, new[] { direction.X, direction.Y, direction.Z }, link.Rotational ? 3 : 0);
            }).ToArray();

            // Recalques nos graus restringidos dos nós das ligações (deformação = segundo − primeiro, ou o nó só).
            double Imposed(Node node, int component)
            {
                if (imposed is null || Row(snapshot, position, node, component).Count > 0)
                {
                    return 0;
                }

                return imposed.SupportDisplacements.Where(d => d.Node.Id == node.Id).Sum(d => d.Values[component]);
            }

            _offset = links.Select(link =>
            {
                var direction = link.Direction.Normalized();
                double[] u = { direction.X, direction.Y, direction.Z };
                var offset = link.Rotational ? 3 : 0;
                var value = 0.0;
                for (var c = 0; c < 3; c++)
                {
                    if (u[c] == 0)
                    {
                        continue;
                    }

                    value += u[c] * (link.Second is null ? Imposed(link.First, c + offset) : Imposed(link.Second, c + offset) - Imposed(link.First, c + offset));
                }

                return value;
            }).ToArray();
            if (imposed is not null && _isolators.Any(i => imposed.SupportDisplacements.Any(d => (d.Node.Id == i.First.Id || d.Node.Id == i.Second?.Id) && d.Values.Any(v => v != 0))))
            {
                throw new NotSupportedException("Recalque imposto no nó de um isolador de pêndulo não é aceito.");
            }
            _isolatorRows = _isolators.Select(i =>
            {
                if (i.Radius <= 0 || i.Friction < 0 || i.Stiffness <= 0 || i.VerticalStiffness <= 0)
                {
                    throw new ArgumentException("Isolador de pêndulo: raio e rigidezes positivos e atrito não negativo.");
                }

                return new[]
                {
                    Relative(i.First, i.Second, new[] { 1.0, 0, 0 }, 0),
                    Relative(i.First, i.Second, new[] { 0, 1.0, 0 }, 0),
                    Relative(i.First, i.Second, new[] { 0, 0, 1.0 }, 0),
                };
            }).ToArray();
            _state = new LinkState[links.Count];
            _slip = _isolators.Select(_ => new double[2]).ToArray();
            _trialSlip = _isolators.Select(_ => new double[2]).ToArray();
            _force = new double[links.Count];
            _tangent = new double[links.Count];
            _isolatorForce = _isolators.Select(_ => new double[3]).ToArray();
            _isolatorTangent = _isolators.Select(_ => new double[3, 3]).ToArray();
            States = new (double D, double F)[links.Count];
            Isolators = new IsolatorState[_isolators.Count];
        }

        public (double D, double F)[] States { get; private set; }

        public IsolatorState[] Isolators { get; private set; }

        /// <summary>Maior força entre as ligações e os isoladores (escala da tolerância).</summary>
        public double MaxForce { get; private set; }

        /// <summary>Rigidezes tangentes atuais, para saber se a matriz fatorada ainda serve.</summary>
        public double[] Signature { get; private set; } = Array.Empty<double>();

        /// <summary>A tangente dos isoladores tem termos não simétricos (resolução por LU).</summary>
        public bool Nonsymmetric { get; private set; }

        /// <summary>Avalia tudo para as incógnitas q (e velocidades, quando houver); a parcela viscosa entra na tangente multiplicada por <paramref name="viscousFactor"/>.</summary>
        public void Evaluate(double[] q, double[]? rate, double viscousFactor)
        {
            Nonsymmetric = false;
            var states = new (double D, double F)[_links.Count];
            var isolators = new IsolatorState[_isolators.Count];
            var max = 0.0;
            for (var l = 0; l < _links.Count; l++)
            {
                var d = Deformation(_rows[l], q) + ImposedFactor * _offset[l];
                var v = rate is null ? 0.0 : Deformation(_rows[l], rate);
                var (force, stiffness, viscous) = _links[l].Law.Evaluate(d, v, _state[l]);
                states[l] = (d, force);
                _force[l] = force;
                _tangent[l] = stiffness + viscousFactor * viscous;
                max = Math.Max(max, Math.Abs(force));
            }

            for (var i = 0; i < _isolators.Count; i++)
            {
                var isolator = _isolators[i];
                var d = _isolatorRows[i].Select(row => Deformation(row, q)).ToArray();
                var friction = isolator.Friction;
                double speed = 0, frictionRate = 0;
                double[] velocity = { 0, 0 };
                if (isolator.SlowFriction is { } slow)
                {
                    // Atrito pela velocidade de deslizamento, com a derivada dμ/dv para a tangente.
                    if (rate is not null)
                    {
                        velocity = new[] { Deformation(_isolatorRows[i][0], rate), Deformation(_isolatorRows[i][1], rate) };
                        speed = Math.Sqrt(velocity[0] * velocity[0] + velocity[1] * velocity[1]);
                    }

                    var decay = Math.Exp(-isolator.RateParameter * speed);
                    frictionRate = (friction - slow) * isolator.RateParameter * decay;
                    friction -= (friction - slow) * decay;
                }

                var normal = Math.Max(0, -isolator.VerticalStiffness * d[2]);
                var pressureFactor = 1.0;
                if (isolator.PressureExponent != 0 && isolator.ReferenceNormal > 0 && normal > 0)
                {
                    pressureFactor = Math.Pow(normal / isolator.ReferenceNormal, -isolator.PressureExponent);
                    friction *= pressureFactor;
                    frictionRate *= pressureFactor;
                }

                // Variação da força normal com o deslocamento vertical (contato) e do limite μ·N com a normal:
                // d(μ·N)/dN = μ·(1 − n), com μ ∝ N^(−n).
                var normalRate = d[2] <= 0 && normal > 0 ? -isolator.VerticalStiffness : 0.0;
                var limitRate = friction * (1 - (pressureFactor != 1.0 ? isolator.PressureExponent : 0));

                var k = _isolatorTangent[i];
                Array.Clear(k);
                var f = _isolatorForce[i];
                f[2] = -normal;
                k[2, 2] = d[2] <= 0 ? isolator.VerticalStiffness : 0;
                // Atrito: plasticidade com superfície circular de raio μ·N.
                double tx = isolator.Stiffness * (d[0] - _slip[i][0]), ty = isolator.Stiffness * (d[1] - _slip[i][1]);
                var size = Math.Sqrt(tx * tx + ty * ty);
                var limit = friction * normal;
                var restoring = normal / isolator.Radius;
                if (size <= limit)
                {
                    (f[0], f[1]) = (restoring * d[0] + tx, restoring * d[1] + ty);
                    k[0, 0] = k[1, 1] = restoring + isolator.Stiffness;
                    k[0, 2] = d[0] / isolator.Radius * normalRate;
                    k[1, 2] = d[1] / isolator.Radius * normalRate;
                    _slip[i].CopyTo(_trialSlip[i], 0);
                }
                else
                {
                    double nx = tx / size, ny = ty / size;
                    (f[0], f[1]) = (restoring * d[0] + limit * nx, restoring * d[1] + limit * ny);
                    var ratio = limit / size * isolator.Stiffness;
                    k[0, 0] = restoring + ratio * (1 - nx * nx);
                    k[1, 1] = restoring + ratio * (1 - ny * ny);
                    k[0, 1] = k[1, 0] = -ratio * nx * ny;
                    // Termos não simétricos: a força horizontal muda com o deslocamento vertical (normal) e com a
                    // velocidade (μ(v)); a vertical não depende dos horizontais.
                    k[0, 2] = (d[0] / isolator.Radius + limitRate * nx) * normalRate;
                    k[1, 2] = (d[1] / isolator.Radius + limitRate * ny) * normalRate;
                    if (speed > 0 && frictionRate != 0)
                    {
                        var dLimit = normal * frictionRate * viscousFactor / speed;
                        k[0, 0] += nx * dLimit * velocity[0];
                        k[0, 1] += nx * dLimit * velocity[1];
                        k[1, 0] += ny * dLimit * velocity[0];
                        k[1, 1] += ny * dLimit * velocity[1];
                    }

                    _trialSlip[i][0] = d[0] - limit * nx / isolator.Stiffness;
                    _trialSlip[i][1] = d[1] - limit * ny / isolator.Stiffness;
                }

                Nonsymmetric |= k[0, 2] != 0 || k[1, 2] != 0 || k[0, 1] != k[1, 0];

                isolators[i] = new IsolatorState(d[0], d[1], f[0], f[1], normal);
                max = Math.Max(max, Math.Max(normal, Math.Sqrt(f[0] * f[0] + f[1] * f[1])));
            }

            foreach (var extra in _extras)
            {
                extra.Evaluate(q);
                max = Math.Max(max, extra.MaxForce);
            }

            States = states;
            Isolators = isolators;
            MaxForce = max;
            Signature = _tangent.Concat(_isolatorTangent.SelectMany(k => k.Cast<double>())).ToArray();
        }

        public void SubtractForces(double[] residual)
        {
            foreach (var extra in _extras)
            {
                extra.SubtractForces(residual);
            }

            for (var l = 0; l < _links.Count; l++)
            {
                foreach (var (a, ca) in _rows[l])
                {
                    residual[a] -= ca * _force[l];
                }
            }

            for (var i = 0; i < _isolators.Count; i++)
            {
                for (var c = 0; c < 3; c++)
                {
                    foreach (var (a, ca) in _isolatorRows[i][c])
                    {
                        residual[a] -= ca * _isolatorForce[i][c];
                    }
                }
            }
        }

        /// <summary>
        /// Soma a rigidez tangente. A do isolador fica simétrica: a variação do atrito e da força restauradora com a
        /// normal não entra na tangente (o resíduo é exato; o Newton fecha em algumas iterações a mais).
        /// </summary>
        public void AddTangent(SparseMatrix tangent)
        {
            foreach (var extra in _extras)
            {
                extra.AddTangent(tangent);
            }

            for (var l = 0; l < _links.Count; l++)
            {
                foreach (var (a, ca) in _rows[l])
                {
                    foreach (var (b, cb) in _rows[l])
                    {
                        tangent[a, b] += _tangent[l] * ca * cb;
                    }
                }
            }

            for (var i = 0; i < _isolators.Count; i++)
            {
                for (var r = 0; r < 3; r++)
                {
                    for (var c = 0; c < 3; c++)
                    {
                        var value = _isolatorTangent[i][r, c];
                        if (value == 0)
                        {
                            continue;
                        }

                        foreach (var (a, ca) in _isolatorRows[i][r])
                        {
                            foreach (var (b, cb) in _isolatorRows[i][c])
                            {
                                tangent[a, b] += value * ca * cb;
                            }
                        }
                    }
                }
            }
        }

        /// <summary>Passo convergido: o estado avaliado por último passa a ser o guardado.</summary>
        public void Commit()
        {
            foreach (var extra in _extras)
            {
                extra.Commit();
            }

            for (var l = 0; l < _links.Count; l++)
            {
                _state[l] = _links[l].Law.Commit(States[l].D, _state[l]);
            }

            for (var i = 0; i < _isolators.Count; i++)
            {
                _trialSlip[i].CopyTo(_slip[i], 0);
            }
        }
    }

    /// <summary>
    /// Resolve com a tangente completa: Cholesky quando ela é simétrica; LU denso quando não é (até
    /// <paramref name="denseLimit"/> incógnitas); acima disso, GMRES pré-condicionado pela parte simétrica fatorada,
    /// que resolve a tangente completa sem montar a matriz densa (se não convergir, fica a parte simétrica, que só custa
    /// iterações de Newton). Nulo = matriz singular.
    /// </summary>
    internal static Func<double[], double[]>? Factor(SparseMatrix tangent, int n, bool nonsymmetric, double tolerance = 1e-12, int denseLimit = 2000)
    {
        if (!nonsymmetric)
        {
            var chol = Cholesky.TryFactor(tangent, out _, tolerance);
            if (chol is not null)
            {
                return chol.Solve;
            }

            // Simétrica indefinida mas regular (ramo de amolecimento, mola de rigidez negativa): LU com pivotamento até o
            // limite denso; só se ele também falhar a matriz é singular de fato.
            if (n > denseLimit)
            {
                return null;
            }

            return Linear.DenseLu.Factor(tangent.ToDense())?.Solve;
        }

        if (n <= denseLimit)
        {
            var dense = tangent.ToDense();
            return rhs =>
            {
                var solution = DenseLu.Solve(dense, rhs);
                if (solution.Any(x => !double.IsFinite(x)))
                {
                    throw new InvalidOperationException("Matriz singular.").With("MATRIZ_SINGULAR");
                }

                // Dois passos de refinamento iterativo: com partes muito rígidas o LU perde dígitos.
                for (var pass = 0; pass < 2; pass++)
                {
                    var product = tangent.Multiply(solution);
                    var correction = DenseLu.Solve(dense, rhs.Select((b, i) => b - product[i]).ToArray());
                    for (var i = 0; i < n; i++)
                    {
                        solution[i] += correction[i];
                    }
                }

                return solution;
            };
        }

        var symmetric = new SparseMatrix(n);
        for (var i = 0; i < n; i++)
        {
            foreach (var (j, value) in tangent.Row(i))
            {
                symmetric[i, j] += 0.5 * value;
                symmetric[j, i] += 0.5 * value;
            }
        }

        var factor = Cholesky.TryFactor(symmetric, out _, tolerance);
        if (factor is null)
        {
            return null;
        }

        return rhs =>
        {
            var (x, converged, _) = Gmres.Solve(tangent.Multiply, factor.Solve, rhs, 1e-13);
            return converged ? x : factor.Solve(rhs);
        };
    }

    private static SparseMatrix Copy(SparseMatrix source, int n)
    {
        var copy = new SparseMatrix(n);
        for (var i = 0; i < n; i++)
        {
            foreach (var (j, value) in source.Row(i))
            {
                copy[i, j] = value;
            }
        }

        return copy;
    }

    /// <summary>
    /// Equilíbrio estático com as ligações para a carga dada (Newton a partir de q, que é atualizado). Devolve o
    /// número de iterações, ou −1 se a rigidez ficar singular e −2 se não convergir.
    /// </summary>
    private static int Equilibrate(
        SparseMatrix k, double[] load, double[] q, LinkSet set, double scale, double stiffnessScale, double tolerance, int maxIterations)
    {
        var n = q.Length;
        for (var iteration = 1; iteration <= maxIterations; iteration++)
        {
            AnalysisScope.Check();
            var residual = k.Multiply(q);
            for (var i = 0; i < n; i++)
            {
                residual[i] = load[i] - residual[i];
            }

            set.Evaluate(q, null, 0);
            set.SubtractForces(residual);
            // Piso de arredondamento: K·q é a diferença de parcelas da ordem de K_ii·q.
            var roundoff = 1e-13 * stiffnessScale * q.Max(Math.Abs);
            if (residual.Max(Math.Abs) <= Math.Max(roundoff, tolerance * Math.Max(scale, set.MaxForce)))
            {
                return iteration;
            }

            var tangent = Copy(k, n);
            set.AddTangent(tangent);
            var solve = Factor(tangent, n, set.Nonsymmetric);
            if (solve is null)
            {
                return -1;
            }

            double[] delta;
            try
            {
                delta = solve(residual);
            }
            catch (InvalidOperationException)
            {
                return -1;
            }
            for (var i = 0; i < n; i++)
            {
                q[i] += delta[i];
            }
        }

        return -2;
    }

    /// <summary>
    /// Análise estática não linear: o caso de carga cresce em passos iguais e cada passo é equilibrado por Newton.
    /// Com <paramref name="path"/>, o fator de carga visita os valores dados em sequência (carregamento cíclico), cada
    /// trecho em <paramref name="steps"/> passos; sem ele, vai de 0 a 1.
    /// </summary>
    public static IReadOnlyList<NonlinearLinkStep> RunStatic(
        StructuralModel model,
        LoadCase loadCase,
        IReadOnlyList<NonlinearLink> links,
        int steps = 10,
        double tolerance = 1e-9,
        int maxIterations = 60,
        IReadOnlyList<FrictionPendulumIsolator>? isolators = null,
        IReadOnlyList<double>? path = null,
        IReadOnlyDictionary<SolidElement, SolidPlasticMaterial>? solidMaterials = null,
        IReadOnlyDictionary<ShellElement, LayeredSection>? layeredSections = null)
    {
        using var scope = AnalysisScope.Enter("ligações não lineares");
        return RunStaticCore(model, loadCase, links, steps, tolerance, maxIterations, isolators, path, solidMaterials, layeredSections);
    }

    /// <summary>
    /// A mesma análise, com cancelamento e progresso: <paramref name="cancellationToken"/> é conferido entre passos e
    /// iterações (interrompe com <see cref="OperationCanceledException"/>) e <paramref name="progress"/> recebe o
    /// andamento (<see cref="AnalysisProgress"/>). O resultado é o mesmo da outra sobrecarga.
    /// </summary>
    public static IReadOnlyList<NonlinearLinkStep> RunStatic(
        StructuralModel model,
        LoadCase loadCase,
        IReadOnlyList<NonlinearLink> links,
        CancellationToken cancellationToken,
        IProgress<AnalysisProgress>? progress = null,
        int steps = 10,
        double tolerance = 1e-9,
        int maxIterations = 60,
        IReadOnlyList<FrictionPendulumIsolator>? isolators = null,
        IReadOnlyList<double>? path = null,
        IReadOnlyDictionary<SolidElement, SolidPlasticMaterial>? solidMaterials = null,
        IReadOnlyDictionary<ShellElement, LayeredSection>? layeredSections = null)
    {
        using var scope = AnalysisScope.Enter("ligações não lineares", cancellationToken, progress);
        return RunStaticCore(model, loadCase, links, steps, tolerance, maxIterations, isolators, path, solidMaterials, layeredSections);
    }

    /// <summary>Corpo da análise (o contexto de cancelamento e progresso já está aberto).</summary>
    private static IReadOnlyList<NonlinearLinkStep> RunStaticCore(
        StructuralModel model, LoadCase loadCase, IReadOnlyList<NonlinearLink> links, int steps = 10,
        double tolerance = 1e-9, int maxIterations = 60, IReadOnlyList<FrictionPendulumIsolator>? isolators = null,
        IReadOnlyList<double>? path = null,
        IReadOnlyDictionary<SolidElement, SolidPlasticMaterial>? solidMaterials = null,
        IReadOnlyDictionary<ShellElement, LayeredSection>? layeredSections = null)
    {
        // Sólidos plásticos saem da rigidez linear (fator zero) e entram pela sua força interna; as cascas em camadas
        // somam a diferença para o material homogêneo.
        var mixed = solidMaterials is { Count: > 0 } || layeredSections is { Count: > 0 };
        var solidScale = solidMaterials is null ? new Dictionary<int, double>() : SolidPlasticPart.LinearScale(solidMaterials);
        LinearStaticAnalysis.SolveOptions Options(double[]? imposed) => new() { SolidScale = solidScale, AssembleOnly = imposed is null, Imposed = imposed };
        if (mixed && (model.Supports.Any(s => s.Axes is not null) || loadCase.SupportDisplacements.Any(d => d.Values.Any(v => v != 0))))
        {
            throw new NotSupportedException("Com sólidos plásticos ou cascas em camadas a análise não aceita apoios inclinados nem recalques impostos.");
        }

        LinearStaticAnalysis.RunOnce(model, loadCase, Options(null), out var snapshot);
        var k = snapshot.Stiffness;
        var load = snapshot.ReducedLoad;
        var n = load.Length;
        var solidPart = solidMaterials is { Count: > 0 } ? new SolidPlasticPart(solidMaterials, snapshot) : null;
        var layeredPart = layeredSections is { Count: > 0 } ? new LayeredPart(layeredSections, snapshot) : null;
        var extras = new List<INonlinearPart>();
        if (solidPart is not null)
        {
            extras.Add(solidPart);
        }

        if (layeredPart is not null)
        {
            extras.Add(layeredPart);
        }

        var set = new LinkSet(snapshot, links, isolators, extras, loadCase);
        var q = new double[n];
        var homogeneous = new LoadCase(loadCase.Name);
        var zeros = new double[n];
        AnalysisResult Recover(double[] values, LoadCase lc) =>
            mixed ? LinearStaticAnalysis.RunOnce(model, lc, Options(values), out _) : ModalAnalysis.Recover(model, null, values, lc);
        var fixedState = Recover(zeros, loadCase);
        var none = new HashSet<int>();
        var scale = Math.Max(load.Max(Math.Abs), double.Epsilon);
        var stiffnessScale = Enumerable.Range(0, n).Max(i => Math.Abs(k[i, i]));
        var results = new List<NonlinearLinkStep>();
        var origin = 0.0;
        foreach (var destination in path ?? new[] { 1.0 })
        {
          for (var step = 1; step <= steps; step++)
          {
            AnalysisScope.Step(results.Count, steps * (path?.Count ?? 1));
            var lambda = origin + (destination - origin) * step / steps;
            set.ImposedFactor = lambda;
            var iterations = Equilibrate(
                k, load.Select(x => lambda * x).ToArray(), q, set, Math.Max(Math.Abs(lambda), 1e-3) * scale, stiffnessScale, tolerance, maxIterations);
            if (iterations == -1)
            {
                throw new InvalidOperationException(
                    $"A estrutura ficou sem rigidez no passo {step} de {steps} (fator de carga {lambda:G4}): as ligações chegaram ao patamar e formou-se um mecanismo.").With("LIGACOES_MECANISMO", ("passo", step), ("passos", steps), ("fator", lambda));
            }

            if (iterations < 0)
            {
                throw new InvalidOperationException($"A análise não linear com ligações não convergiu no passo {step} de {steps}.").With("LIGACOES_NAO_CONVERGIU", ("passo", step), ("passos", steps));
            }

            set.Commit();
            var deformed = Recover((double[])q.Clone(), homogeneous);
            var state = new CombinedResult(
                loadCase.Name, new[] { (deformed, 1.0, (IReadOnlySet<int>)none), (fixedState, lambda, none) }, none, Array.Empty<Diagnostic>());
            Dictionary<int, SupportReaction>? reactions = null;
            if (mixed)
            {
                var extra = new Dictionary<int, double[]>();
                foreach (var part in extras)
                {
                    part.AddNodeForces(extra);
                }

                reactions = model.Supports.ToDictionary(s => s.Node.Id, s =>
                {
                    var r = state.Reaction(s.Node.Id);
                    var e = extra.GetValueOrDefault(s.Node.Id) ?? new double[6];
                    double R(int c, double linear) => linear + (s.Fixes[c] ? e[c] : 0);
                    return new SupportReaction(s.Node.Id, R(0, r.Fx), R(1, r.Fy), R(2, r.Fz), R(3, r.Mx), R(4, r.My), R(5, r.Mz));
                });
            }

            results.Add(new NonlinearLinkStep(lambda, state, set.States.ToList(), iterations)
            {
                Isolators = set.Isolators.ToList(),
                Reactions = reactions,
                SolidStresses = solidPart?.Stresses ?? new Dictionary<int, SolidStress>(),
                LayeredShells = layeredSections?.Keys.ToDictionary(sh => sh.Id, sh => layeredPart!.Forces(sh.Id)!) ?? new Dictionary<int, ShellForces>(),
            });
          }

          origin = destination;
        }

        return results;
    }

    /// <summary>
    /// Histórico no tempo não linear por integração direta: aceleração do terreno e/ou carga variável no tempo,
    /// amortecimento de Rayleigh na estrutura e ligações não lineares. Parte do repouso. Sólidos plásticos
    /// (<paramref name="solidMaterials"/>) e cascas em camadas (<paramref name="layeredSections"/>) entram como na
    /// análise estática: a força interna deles é a das leis do material, com história, e a matriz efetiva é refeita a
    /// cada iteração. O amortecimento proporcional à rigidez usa a rigidez elástica inicial (também a dos sólidos).
    /// </summary>
    /// <param name="initialLoad">
    /// Carga estática que já atua antes do histórico e continua durante ele (peso próprio, protensão): a estrutura
    /// parte do equilíbrio estático não linear sob essa carga, com as ligações no estado correspondente.
    /// </param>
    public static NonlinearHistory RunTimeHistory(
        StructuralModel model,
        TimeHistoryOptions options,
        IReadOnlyList<NonlinearLink> links,
        ModalOptions? massOptions = null,
        double tolerance = 1e-9,
        int maxIterations = 40,
        LoadCase? initialLoad = null,
        IReadOnlyList<FrictionPendulumIsolator>? isolators = null,
        IReadOnlyDictionary<SolidElement, SolidPlasticMaterial>? solidMaterials = null,
        IReadOnlyDictionary<ShellElement, LayeredSection>? layeredSections = null)
    {
        using var scope = AnalysisScope.Enter("histórico com ligações não lineares");
        return RunTimeHistoryCore(model, options, links, massOptions, tolerance, maxIterations, initialLoad, isolators, solidMaterials, layeredSections);
    }

    /// <summary>
    /// A mesma análise, com cancelamento e progresso: <paramref name="cancellationToken"/> é conferido entre passos e
    /// iterações (interrompe com <see cref="OperationCanceledException"/>) e <paramref name="progress"/> recebe o
    /// andamento (<see cref="AnalysisProgress"/>). O resultado é o mesmo da outra sobrecarga.
    /// </summary>
    public static NonlinearHistory RunTimeHistory(
        StructuralModel model,
        TimeHistoryOptions options,
        IReadOnlyList<NonlinearLink> links,
        CancellationToken cancellationToken,
        IProgress<AnalysisProgress>? progress = null,
        ModalOptions? massOptions = null,
        double tolerance = 1e-9,
        int maxIterations = 40,
        LoadCase? initialLoad = null,
        IReadOnlyList<FrictionPendulumIsolator>? isolators = null,
        IReadOnlyDictionary<SolidElement, SolidPlasticMaterial>? solidMaterials = null,
        IReadOnlyDictionary<ShellElement, LayeredSection>? layeredSections = null)
    {
        using var scope = AnalysisScope.Enter("histórico com ligações não lineares", cancellationToken, progress);
        return RunTimeHistoryCore(model, options, links, massOptions, tolerance, maxIterations, initialLoad, isolators, solidMaterials, layeredSections);
    }

    /// <summary>Corpo da análise (o contexto de cancelamento e progresso já está aberto).</summary>
    private static NonlinearHistory RunTimeHistoryCore(
        StructuralModel model, TimeHistoryOptions options, IReadOnlyList<NonlinearLink> links, ModalOptions? massOptions = null,
        double tolerance = 1e-9, int maxIterations = 40, LoadCase? initialLoad = null,
        IReadOnlyList<FrictionPendulumIsolator>? isolators = null,
        IReadOnlyDictionary<SolidElement, SolidPlasticMaterial>? solidMaterials = null,
        IReadOnlyDictionary<ShellElement, LayeredSection>? layeredSections = null)
    {
        TimeHistoryAnalysis.CheckDamping(options);
        massOptions ??= new ModalOptions();
        var loadCase = options.Load ?? new LoadCase("dinâmica");
        var hasSolids = solidMaterials is { Count: > 0 };
        var mixed = hasSolids || layeredSections is { Count: > 0 };
        if (mixed && model.Supports.Any(s => s.Axes is not null))
        {
            throw new NotSupportedException("Com sólidos plásticos ou cascas em camadas o histórico não aceita apoios inclinados.");
        }

        var solidScale = hasSolids ? SolidPlasticPart.LinearScale(solidMaterials!) : null;
        LinearStaticAnalysis.SolveOptions Assembly(IReadOnlyDictionary<int, double>? scale) => new()
        {
            AssembleOnly = true, Mass = massOptions.Mass, MaterialMass = massOptions.MaterialMass, NodalMasses = massOptions.NodalMasses,
            RotaryInertia = massOptions.RotaryInertia, SolidScale = scale,
        };
        LinearStaticAnalysis.RunOnce(model, loadCase, Assembly(solidScale), out var snapshot);
        var k = snapshot.Stiffness;
        var kDamping = k;
        if (hasSolids)
        {
            LinearStaticAnalysis.RunOnce(model, loadCase, Assembly(null), out var elasticSnapshot);
            kDamping = elasticSnapshot.Stiffness;
        }

        var extras = new List<INonlinearPart>();
        if (hasSolids)
        {
            extras.Add(new SolidPlasticPart(solidMaterials!, snapshot));
        }

        var layeredPart = layeredSections is { Count: > 0 } ? new LayeredPart(layeredSections, snapshot) : null;
        if (layeredPart is not null)
        {
            extras.Add(layeredPart);
        }
        var m = snapshot.Extra!;
        var n = snapshot.Independent.Length;
        var dt = options.TimeStep;
        var steps = TimeHistoryAnalysis.StepCount(options);
        var times = Enumerable.Range(0, steps + 1).Select(i => i * dt).ToArray();
        var totalIterations = 0;
        if (new[] { options.Load, initialLoad }.Any(lc => lc is not null && lc.SupportDisplacements.Any(d => d.Values.Any(v => v != 0)
            && links.Any(l => l.First.Id == d.Node.Id || l.Second?.Id == d.Node.Id))))
        {
            throw new NotSupportedException("Recalque imposto em nó de ligação não linear no histórico no tempo ainda não é aceito; use a análise estática com ligações.");
        }

        var set = new LinkSet(snapshot, links, isolators, extras);
        var groundForce = m.Multiply(snapshot.Influence((int)options.GroundDirection));
        var load = options.Load is null ? null : snapshot.ReducedLoad;
        double a = options.MassProportional, b = options.StiffnessProportional;

        // Estado inicial: equilíbrio estático sob a carga permanente, em passos, com as ligações.
        var q = new double[n];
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
                AnalysisScope.Check();
                var lambda = (double)step / preloadSteps;
                var outcome = Equilibrate(k, permanent.Select(x => lambda * x).ToArray(), q, set, lambda * scale, stiffnessScale, tolerance, 60);
                if (outcome == -1)
                {
                    throw new InvalidOperationException("A estrutura não tem rigidez para a carga estática inicial do histórico (mecanismo).").With("HISTORICO_CARGA_INICIAL_MECANISMO");
                }

                if (outcome < 0)
                {
                    throw new InvalidOperationException("O equilíbrio estático inicial do histórico não linear não convergiu.").With("HISTORICO_CARGA_INICIAL_NAO_CONVERGIU");
                }

                set.Commit();
            }
        }
        else
        {
            set.Evaluate(q, null, 0);
        }

        double[] Dynamic(double t)
        {
            var f = new double[n];
            var ag = options.GroundAcceleration?.At(t) ?? 0.0;
            var g = TimeHistoryAnalysis.LoadFactor(options, t);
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

        // Parte linear da rigidez efetiva: K + K₀·2b/Δt + M·(2a/Δt + 4/Δt²).
        var linear = new SparseMatrix(n);
        for (var i = 0; i < n; i++)
        {
            foreach (var (j, value) in k.Row(i))
            {
                linear[i, j] += value;
            }

            foreach (var (j, value) in kDamping.Row(i))
            {
                linear[i, j] += 2 * b / dt * value;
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
        var isolatorHistory = set.Isolators.Select(_ => new IsolatorState[steps + 1]).ToArray();
        var layeredHistory = new List<IReadOnlyDictionary<int, ShellForces>>();
        void Record(int step)
        {
            if (layeredPart is not null)
            {
                layeredHistory.Add(layeredSections!.Keys.ToDictionary(sh => sh.Id, sh => layeredPart.Forces(sh.Id)!));
            }

            for (var l = 0; l < links.Count; l++)
            {
                deformations[l][step] = set.States[l].D;
                forces[l][step] = set.States[l].F;
            }

            for (var i = 0; i < isolatorHistory.Length; i++)
            {
                isolatorHistory[i][step] = set.Isolators[i];
            }
        }

        Record(0);

        // A fatoração da matriz efetiva só é refeita quando a rigidez tangente de alguma ligação muda.
        Func<double[], double[]>? effective = null;
        double[]? factored = null;
        var forceScale = 0.0;
        var peakForce = 0.0;
        for (var step = 1; step <= steps; step++)
        {
            AnalysisScope.Step(step - 1, steps, times[step - 1]);
            var p = Force(times[step]);
            // Escala do passo atual, com piso de 10⁻³ do maior valor já visto: a do pico não pode deixar frouxa a
            // tolerância quando a solicitação diminui (vibração livre depois de um pulso).
            peakForce = Math.Max(peakForce, p.Max(Math.Abs));
            forceScale = Math.Max(p.Max(Math.Abs), 1e-3 * peakForce);
            var next = (double[])q.Clone();
            var converged = false;
            for (var iteration = 1; iteration <= maxIterations; iteration++)
            {
                AnalysisScope.Check();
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
                var elastic = k.Multiply(next);
                if (b != 0)
                {
                    var viscous = kDamping.Multiply(vNext);
                    for (var i = 0; i < n; i++)
                    {
                        elastic[i] += b * viscous[i];
                    }
                }
                var residual = new double[n];
                for (var i = 0; i < n; i++)
                {
                    residual[i] = p[i] - inertia[i] - elastic[i];
                }

                totalIterations++;
                set.Evaluate(next, vNext, 2 / dt);
                set.SubtractForces(residual);
                var norm = residual.Max(Math.Abs);
                var reference = Math.Max(Math.Max(forceScale, set.MaxForce), Math.Max(inertia.Max(Math.Abs), elastic.Max(Math.Abs)));
                if (iteration > 1 && norm <= tolerance * Math.Max(reference, double.Epsilon))
                {
                    converged = true;
                    break;
                }

                if (effective is null || extras.Count > 0 || !set.Signature.AsSpan().SequenceEqual(factored))
                {
                    var tangent = Copy(linear, n);
                    set.AddTangent(tangent);
                    effective = Factor(tangent, n, set.Nonsymmetric, 1e-24)
                        ?? throw new InvalidOperationException($"A matriz efetiva não é positiva definida no instante {times[step]:G5}.").With("HISTORICO_MATRIZ_NAO_POSITIVA", ("instante", times[step]));
                    factored = set.Signature;
                }

                var delta = effective(residual);
                for (var i = 0; i < n; i++)
                {
                    next[i] += delta[i];
                }
            }

            if (!converged)
            {
                throw new InvalidOperationException($"O histórico não linear não convergiu no instante {times[step]:G5}. Reduza o passo de tempo.").With("HISTORICO_NAO_CONVERGIU", ("instante", times[step]));
            }

            for (var i = 0; i < n; i++)
            {
                var vNew = 2 / dt * (next[i] - q[i]) - v[i];
                acc[i] = 4 / (dt * dt) * (next[i] - q[i]) - 4 / dt * v[i] - acc[i];
                v[i] = vNew;
                q[i] = next[i];
            }

            history[step] = (double[])q.Clone();
            set.Commit();
            Record(step);
        }

        return new NonlinearHistory(times, snapshot, history, deformations, forces)
        {
            IsolatorStates = isolatorHistory, Iterations = totalIterations, LayeredShells = layeredHistory,
        };
    }
}
