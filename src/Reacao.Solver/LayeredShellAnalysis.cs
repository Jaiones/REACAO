using Reacao.Core.Model;
using Reacao.Solver.Linear;

namespace Reacao.Solver;

/// <summary>Material de uma camada de casca, em estado plano de tensões.</summary>
public abstract record LayerMaterial
{
    /// <summary>Tensões [σx, σy, τxy] para as deformações [εx, εy, γxy] (eixos locais do elemento).</summary>
    internal abstract double[] Stress(double[] strain);

    /// <summary>Elástico linear isotrópico.</summary>
    public static LayerMaterial Elastic(double modulus, double poisson) => new ElasticLayer(modulus, poisson);

    /// <summary>
    /// Elastoplástico perfeito com o critério de von Mises em estado plano de tensões (aço), por retorno radial sobre
    /// a deformação total (Simo e Taylor, "A return mapping algorithm for plane stress elastoplasticity", IJNME,
    /// 1986). Vale para carregamento crescente.
    /// </summary>
    public static LayerMaterial VonMises(double modulus, double poisson, double yieldStress) =>
        new VonMisesLayer(modulus, poisson, yieldStress);

    /// <summary>
    /// Concreto com fissuração distribuída de direção variável: a lei uniaxial é aplicada a cada deformação principal
    /// e as tensões são giradas de volta (modelo de fissura rotativa, sem efeito de Poisson; Cook, Malkus e Plesha,
    /// 3ª ed., seção 17.6, materiais sem resistência à tração).
    /// </summary>
    public static LayerMaterial Concrete(UniaxialMaterial law) => new PrincipalLayer(law);

    /// <summary>
    /// Armadura distribuída numa direção (ângulo em radianos a partir do eixo x local): a espessura da camada é a
    /// área de aço por unidade de largura.
    /// </summary>
    public static LayerMaterial Reinforcement(UniaxialMaterial law, double angle = 0) => new BarLayer(law, angle);

    private sealed record ElasticLayer(double Modulus, double Poisson) : LayerMaterial
    {
        internal override double[] Stress(double[] e)
        {
            var c = Modulus / (1 - Poisson * Poisson);
            return new[] { c * (e[0] + Poisson * e[1]), c * (e[1] + Poisson * e[0]), c * (1 - Poisson) / 2 * e[2] };
        }
    }

    private sealed record VonMisesLayer(double Modulus, double Poisson, double YieldStress) : LayerMaterial
    {
        internal override double[] Stress(double[] e)
        {
            var c = Modulus / (1 - Poisson * Poisson);
            var g = Modulus / (2 * (1 + Poisson));
            double sx = c * (e[0] + Poisson * e[1]), sy = c * (e[1] + Poisson * e[0]), sxy = g * e[2];
            double Mises(double a, double b, double t) => Math.Sqrt(a * a - a * b + b * b + 3 * t * t);
            if (Mises(sx, sy, sxy) <= YieldStress)
            {
                return new[] { sx, sy, sxy };
            }

            // Componentes desacopladas: p = (σx + σy)/2, q = (σx − σy)/2 e τ, com fatores de retorno próprios.
            double p = (sx + sy) / 2, q = (sx - sy) / 2;
            double a1 = Modulus / (3 * (1 - Poisson)), a2 = 2 * g;
            double Yield(double gamma)
            {
                var pp = p / (1 + a1 * gamma);
                var qq = q / (1 + a2 * gamma);
                var tt = sxy / (1 + a2 * gamma);
                return Mises(pp + qq, pp - qq, tt) - YieldStress;
            }

            double lo = 0, hi = 1e-12;
            while (Yield(hi) > 0)
            {
                hi *= 2;
            }

            for (var i = 0; i < 80; i++)
            {
                var mid = (lo + hi) / 2;
                if (Yield(mid) > 0)
                {
                    lo = mid;
                }
                else
                {
                    hi = mid;
                }
            }

            var gm = (lo + hi) / 2;
            var p1 = p / (1 + a1 * gm);
            var q1 = q / (1 + a2 * gm);
            return new[] { p1 + q1, p1 - q1, sxy / (1 + a2 * gm) };
        }
    }

    private sealed record PrincipalLayer(UniaxialMaterial Law) : LayerMaterial
    {
        internal override double[] Stress(double[] e)
        {
            var mean = (e[0] + e[1]) / 2;
            var radius = Math.Sqrt((e[0] - e[1]) * (e[0] - e[1]) / 4 + e[2] * e[2] / 4);
            var angle = 0.5 * Math.Atan2(e[2], e[0] - e[1]);
            var s1 = Law.Evaluate(mean + radius).Stress;
            var s2 = Law.Evaluate(mean - radius).Stress;
            double c = Math.Cos(angle), s = Math.Sin(angle);
            return new[] { s1 * c * c + s2 * s * s, s1 * s * s + s2 * c * c, (s1 - s2) * s * c };
        }
    }

    private sealed record BarLayer(UniaxialMaterial Law, double Angle) : LayerMaterial
    {
        internal override double[] Stress(double[] e)
        {
            double c = Math.Cos(Angle), s = Math.Sin(Angle);
            var stress = Law.Evaluate(e[0] * c * c + e[1] * s * s + e[2] * s * c).Stress;
            return new[] { stress * c * c, stress * s * s, stress * s * c };
        }
    }
}

/// <summary>Camada de uma casca: cota do meio da camada (z local a partir do plano médio), espessura e material.</summary>
public sealed record ShellLayer(double Z, double Thickness, LayerMaterial Material);

/// <summary>Seção de casca em camadas.</summary>
public sealed record LayeredSection(IReadOnlyList<ShellLayer> Layers)
{
    /// <summary>Camadas iguais de um só material ao longo da espessura.</summary>
    public static LayeredSection Uniform(double thickness, LayerMaterial material, int layers = 10) => new(
        Enumerable.Range(0, layers).Select(i => new ShellLayer(-thickness / 2 + (i + 0.5) * thickness / layers, thickness / layers, material)).ToList());

    /// <summary>A mesma seção com mais camadas (armaduras).</summary>
    public LayeredSection With(params ShellLayer[] more) => new(Layers.Concat(more).ToList());
}

/// <summary>Opções da análise de cascas em camadas.</summary>
public sealed record LayeredShellOptions
{
    public int Steps { get; init; } = 10;

    /// <summary>Nó de controle para o controle de deslocamento; nulo = controle de carga até o fator 1.</summary>
    public Node? ControlNode { get; init; }

    /// <summary>Componente do deslocamento de controle: 0 a 5 = Ux, Uy, Uz, Rx, Ry, Rz.</summary>
    public int ControlComponent { get; init; } = 2;

    public double TargetDisplacement { get; init; }
    public double Tolerance { get; init; } = 1e-7;
    public int MaxIterations { get; init; } = 60;
}

/// <summary>Estado convergido de um passo da análise de cascas em camadas.</summary>
public sealed record LayeredShellStep(
    double LoadFactor,
    IReadOnlyDictionary<int, NodeDisplacement> Displacements,
    IReadOnlyDictionary<int, SupportReaction> Reactions,
    IReadOnlyDictionary<int, ShellForces> Shells);

/// <summary>
/// Não linearidade do material em cascas: seção em camadas, cada uma em estado plano de tensões (aço com
/// plastificação, concreto com fissuração, armadura distribuída), integrada nos pontos de Gauss do quadrilátero.
/// Parte-se do elemento linear (membrana, flexão, cortante e rotação em torno da normal) e troca-se a parcela de
/// membrana e flexão do material homogêneo pela das camadas; o cortante transversal continua elástico. Com camadas
/// elásticas iguais ao material do elemento, o resultado é o da análise linear. Deslocamentos pequenos, carregamento
/// crescente. Referências: Cook, Malkus e Plesha, 3ª ed., cap. 17; Owen e Hinton, Finite Elements in Plasticity,
/// cap. 9 (placas em camadas).
/// </summary>
public static class LayeredShellAnalysis
{
    private const int Dof = 6;

    public static IReadOnlyList<LayeredShellStep> Run(
        StructuralModel model, LoadCase loadCase, IReadOnlyDictionary<ShellElement, LayeredSection> sections, LayeredShellOptions? options = null)
    {
        options ??= new LayeredShellOptions();
        if (model.Members.Count > 0 || model.Solids.Count > 0 || model.HasConstraints || model.Supports.Any(s => s.Axes is not null))
        {
            throw new NotSupportedException("A análise de cascas em camadas aceita modelos só de cascas, sem restrições entre nós nem apoios inclinados.");
        }

        if (model.Shells.Any(s => s.IsTriangle || s.Orthotropy is not null || s.FoundationModulus > 0))
        {
            throw new NotSupportedException("A análise de cascas em camadas aceita quadriláteros isotrópicos sem base elástica.");
        }

        var nodes = model.Nodes.OrderBy(n => n.Id).ToList();
        var index = nodes.Select((n, i) => (n.Id, i)).ToDictionary(x => x.Id, x => x.i);
        var size = Dof * nodes.Count;

        // Estado linear de referência: rigidez, cargas e apoios.
        LinearStaticAnalysis.RunOnce(model, loadCase, new LinearStaticAnalysis.SolveOptions { AssembleOnly = true }, out var snapshot);
        var reference = snapshot.NodalLoad;
        var restrained = new bool[size];
        var springs = new double[size];
        foreach (var s in model.Supports)
        {
            for (var c = 0; c < Dof; c++)
            {
                restrained[Dof * index[s.Node.Id] + c] = s.Fixes[c];
                springs[Dof * index[s.Node.Id] + c] = s.Fixes[c] ? 0 : s.Springs[c];
            }
        }

        var elements = model.Shells.OrderBy(s => s.Id).Select(s => new Element(s, sections.GetValueOrDefault(s), index)).ToList();
        var free = Enumerable.Range(0, size).Where(d => !restrained[d]).ToArray();
        var freeIndex = Enumerable.Repeat(-1, size).ToArray();
        for (var i = 0; i < free.Length; i++)
        {
            freeIndex[free[i]] = i;
        }

        var u = new double[size];
        (SparseMatrix K, double[] Internal) Assemble()
        {
            var k = new SparseMatrix(size);
            var inner = new double[size];
            var parts = new (double[] Force, double[,] Tangent)[elements.Count];
            Parallel.For(0, elements.Count, i => parts[i] = elements[i].Compute(u));
            for (var e = 0; e < elements.Count; e++)
            {
                var map = elements[e].Map;
                var (force, tangent) = parts[e];
                for (var i = 0; i < 24; i++)
                {
                    inner[map[i]] += force[i];
                    for (var j = 0; j < 24; j++)
                    {
                        if (tangent[i, j] != 0)
                        {
                            k[map[i], map[j]] += tangent[i, j];
                        }
                    }
                }
            }

            for (var d = 0; d < size; d++)
            {
                if (springs[d] != 0)
                {
                    inner[d] += springs[d] * u[d];
                    k[d, d] += springs[d];
                }
            }

            return (k, inner);
        }

        double[] Solve(SparseMatrix k, double[] rhs)
        {
            var reduced = new SparseMatrix(free.Length);
            for (var i = 0; i < free.Length; i++)
            {
                foreach (var (column, value) in k.Row(free[i]))
                {
                    var j = freeIndex[column];
                    if (j >= 0)
                    {
                        reduced[i, j] += 0.5 * value;
                        reduced[j, i] += 0.5 * value;
                    }
                }
            }

            return ComplexSkyline.Solve(reduced, null, rhs).Select(x => x.Real).ToArray();
        }

        var control = -1;
        if (options.ControlNode is { } controlNode)
        {
            control = freeIndex[Dof * index[controlNode.Id] + options.ControlComponent];
            if (control < 0)
            {
                throw new ArgumentException("O deslocamento de controle está impedido por apoio.");
            }
        }

        var loadVector = free.Select(d => reference[d]).ToArray();
        var scale = Math.Max(reference.Max(Math.Abs), double.Epsilon);
        var results = new List<LayeredShellStep>();
        var lambda = 0.0;
        for (var step = 1; step <= options.Steps; step++)
        {
            var target = options.TargetDisplacement * step / options.Steps;
            if (control < 0)
            {
                lambda = (double)step / options.Steps;
            }

            var converged = false;
            double[] inner = Array.Empty<double>();
            for (var iteration = 1; iteration <= options.MaxIterations; iteration++)
            {
                var (k, internalForces) = Assemble();
                inner = internalForces;
                var residual = free.Select(d => lambda * reference[d] - internalForces[d]).ToArray();
                var controlError = control < 0 ? 0.0 : target - u[free[control]];
                var reaction = Enumerable.Range(0, size).Where(d => restrained[d]).Select(d => Math.Abs(internalForces[d])).DefaultIfEmpty(0).Max();
                if (iteration > 1 && residual.Max(Math.Abs) <= options.Tolerance * Math.Max(Math.Abs(lambda) * scale, reaction)
                    && Math.Abs(controlError) <= 1e-10 * Math.Max(1e-12, Math.Abs(target)))
                {
                    converged = true;
                    break;
                }

                double[] delta;
                try
                {
                    var byResidual = Solve(k, residual);
                    if (control < 0)
                    {
                        delta = byResidual;
                    }
                    else
                    {
                        var byLoad = Solve(k, loadVector);
                        var change = (controlError - byResidual[control]) / byLoad[control];
                        lambda += change;
                        delta = byResidual.Select((x, i) => x + change * byLoad[i]).ToArray();
                    }
                }
                catch (InvalidOperationException)
                {
                    throw new InvalidOperationException(
                        $"A rigidez tangente ficou singular no passo {step}: a estrutura chegou à carga de colapso. Use o controle de deslocamento.");
                }

                for (var i = 0; i < free.Length; i++)
                {
                    u[free[i]] += delta[i];
                }
            }

            if (!converged)
            {
                throw new InvalidOperationException($"A análise de cascas em camadas não convergiu no passo {step} de {options.Steps}.");
            }

            var displacements = nodes.ToDictionary(
                n => n.Id,
                n =>
                {
                    var a = Dof * index[n.Id];
                    return new NodeDisplacement(n.Id, u[a], u[a + 1], u[a + 2], u[a + 3], u[a + 4], u[a + 5]);
                });
            var reactions = model.Supports.ToDictionary(
                s => s.Node.Id,
                s =>
                {
                    var a = Dof * index[s.Node.Id];
                    double R(int c) => restrained[a + c] ? inner[a + c] - lambda * reference[a + c] : -springs[a + c] * u[a + c];
                    return new SupportReaction(s.Node.Id, R(0), R(1), R(2), R(3), R(4), R(5));
                });
            results.Add(new LayeredShellStep(lambda, displacements, reactions, elements.ToDictionary(e => e.Shell.Id, e => e.Forces(u))));
        }

        return results;
    }

    /// <summary>Quadrilátero com a parcela de membrana e flexão integrada nas camadas.</summary>
    private sealed class Element
    {
        private static readonly double Gauss = 1 / Math.Sqrt(3);
        private readonly ShellMatrices _matrices;
        private readonly double[,] _linear;     // rigidez do elemento linear (global)
        private readonly double[,] _transform;  // local = T·global (24 × 24)
        private readonly LayeredSection? _section;
        private readonly LayeredSection _homogeneous;
        private readonly (double[,] B, double Weight)[] _points; // B: 6 × 24 (ε de membrana e curvaturas) em eixos locais

        public Element(ShellElement shell, LayeredSection? section, IReadOnlyDictionary<int, int> index)
        {
            Shell = shell;
            _section = section;
            _matrices = new ShellMatrices(shell);
            _linear = _matrices.GlobalStiffness();
            Map = new int[24];
            for (var i = 0; i < 4; i++)
            {
                for (var c = 0; c < Dof; c++)
                {
                    Map[Dof * i + c] = Dof * index[shell.Nodes[i].Id] + c;
                }
            }

            _transform = new double[24, 24];
            var unit = new double[24];
            for (var j = 0; j < 24; j++)
            {
                unit[j] = 1;
                var local = _matrices.ToLocal(unit);
                unit[j] = 0;
                for (var i = 0; i < 24; i++)
                {
                    _transform[i, j] = local[i];
                }
            }

            // Uma camada elástica com a rigidez de membrana e outra representação para a flexão não são equivalentes
            // a uma seção em camadas finas; usa-se a integração exata de uma seção homogênea: três pontos de Gauss.
            var mod = shell.Modifiers ?? new ShellModifiers();
            var t = shell.BendingThickness ?? shell.Thickness;
            var elastic = LayerMaterial.Elastic(shell.Material.ElasticModulus, shell.PoissonRatio);
            var g = Math.Sqrt(0.6) * t / 2;
            _homogeneous = new LayeredSection(new[]
            {
                new ShellLayer(-g, 5.0 / 18 * t, elastic), new ShellLayer(0, 8.0 / 18 * t, elastic), new ShellLayer(g, 5.0 / 18 * t, elastic),
            });
            if (section is not null && (shell.BendingThickness is not null || mod != new ShellModifiers()))
            {
                throw new NotSupportedException($"Casca {shell.Id}: a seção em camadas não combina com espessura de flexão própria nem com fatores de rigidez.");
            }

            _points = new (double[,], double)[4];
            var p = 0;
            foreach (var xi in new[] { -Gauss, Gauss })
            {
                foreach (var eta in new[] { -Gauss, Gauss })
                {
                    var (_, dx, dy, det) = _matrices.ShapeAt(xi, eta);
                    var b = new double[6, 24];
                    for (var i = 0; i < 4; i++)
                    {
                        b[0, 6 * i] = dx[i];
                        b[1, 6 * i + 1] = dy[i];
                        b[2, 6 * i] = dy[i];
                        b[2, 6 * i + 1] = dx[i];
                        // Rotações da normal: βx = θy e βy = −θx; ε(z) = ε_m + z·κ.
                        b[3, 6 * i + 4] = dx[i];
                        b[4, 6 * i + 3] = -dy[i];
                        b[5, 6 * i + 4] = dy[i];
                        b[5, 6 * i + 3] = -dx[i];
                    }

                    _points[p++] = (b, det);
                }
            }
        }

        public ShellElement Shell { get; }
        public int[] Map { get; }

        /// <summary>Esforços generalizados [Nx, Ny, Nxy, Mx', My', Mxy'] de uma seção para as deformações dadas.</summary>
        private static double[] SectionForces(LayeredSection section, double[] e)
        {
            var f = new double[6];
            foreach (var layer in section.Layers)
            {
                var stress = layer.Material.Stress(new[] { e[0] + layer.Z * e[3], e[1] + layer.Z * e[4], e[2] + layer.Z * e[5] });
                for (var c = 0; c < 3; c++)
                {
                    f[c] += stress[c] * layer.Thickness;
                    f[3 + c] += stress[c] * layer.Thickness * layer.Z;
                }
            }

            return f;
        }

        private double[] LocalDisplacements(double[] u)
        {
            var local = new double[24];
            for (var i = 0; i < 24; i++)
            {
                var sum = 0.0;
                for (var j = 0; j < 24; j++)
                {
                    sum += _transform[i, j] * u[Map[j]];
                }

                local[i] = sum;
            }

            return local;
        }

        public (double[] Force, double[,] Tangent) Compute(double[] u)
        {
            var force = new double[24];
            var tangent = (double[,])_linear.Clone();
            for (var i = 0; i < 24; i++)
            {
                for (var j = 0; j < 24; j++)
                {
                    force[i] += _linear[i, j] * u[Map[j]];
                }
            }

            if (_section is null)
            {
                return (force, tangent);
            }

            var local = LocalDisplacements(u);
            var fl = new double[24];
            var kl = new double[24, 24];
            foreach (var (b, weight) in _points)
            {
                var e = new double[6];
                for (var r = 0; r < 6; r++)
                {
                    for (var c = 0; c < 24; c++)
                    {
                        e[r] += b[r, c] * local[c];
                    }
                }

                // Diferença entre a seção em camadas e a homogênea elástica, com a tangente por diferenças centrais.
                var forces = SectionForces(_section, e);
                var elasticForces = SectionForces(_homogeneous, e);
                var d = new double[6, 6];
                for (var c = 0; c < 6; c++)
                {
                    var step = 1e-7 * (c < 3 ? 1.0 : 1.0 / Math.Max(Shell.Thickness, 1e-9));
                    var plus = (double[])e.Clone();
                    var minus = (double[])e.Clone();
                    plus[c] += step;
                    minus[c] -= step;
                    var fp = SectionForces(_section, plus);
                    var fm = SectionForces(_section, minus);
                    var ep = SectionForces(_homogeneous, plus);
                    var em = SectionForces(_homogeneous, minus);
                    for (var r = 0; r < 6; r++)
                    {
                        d[r, c] = (fp[r] - fm[r] - ep[r] + em[r]) / (2 * step);
                    }
                }

                for (var i = 0; i < 24; i++)
                {
                    for (var r = 0; r < 6; r++)
                    {
                        if (b[r, i] == 0)
                        {
                            continue;
                        }

                        fl[i] += weight * b[r, i] * (forces[r] - elasticForces[r]);
                        for (var j = 0; j < 24; j++)
                        {
                            var sum = 0.0;
                            for (var c = 0; c < 6; c++)
                            {
                                sum += d[r, c] * b[c, j];
                            }

                            kl[i, j] += weight * b[r, i] * sum;
                        }
                    }
                }
            }

            // Para os eixos globais: f = Tᵀ·f_l e K = Tᵀ·K_l·T.
            var half = new double[24, 24];
            for (var i = 0; i < 24; i++)
            {
                for (var j = 0; j < 24; j++)
                {
                    var sum = 0.0;
                    for (var q = 0; q < 24; q++)
                    {
                        sum += kl[i, q] * _transform[q, j];
                    }

                    half[i, j] = sum;
                }
            }

            for (var i = 0; i < 24; i++)
            {
                for (var p = 0; p < 24; p++)
                {
                    var t = _transform[p, i];
                    if (t == 0)
                    {
                        continue;
                    }

                    force[i] += t * fl[p];
                    for (var j = 0; j < 24; j++)
                    {
                        tangent[i, j] += t * half[p, j];
                    }
                }
            }

            return (force, tangent);
        }

        /// <summary>Esforços no centro (média dos pontos de Gauss) na convenção de <see cref="ShellForces"/>.</summary>
        public ShellForces Forces(double[] u)
        {
            var linear = _matrices.Forces(_matrices.ToLocal(Map.Select(d => u[d]).ToArray()));
            if (_section is null)
            {
                return linear;
            }

            var local = LocalDisplacements(u);
            var mean = new double[6];
            foreach (var (b, _) in _points)
            {
                var e = new double[6];
                for (var r = 0; r < 6; r++)
                {
                    for (var c = 0; c < 24; c++)
                    {
                        e[r] += b[r, c] * local[c];
                    }
                }

                var f = SectionForces(_section, e);
                for (var r = 0; r < 6; r++)
                {
                    mean[r] += f[r] / 4;
                }
            }

            // Momento positivo traciona a face −z: M = −∫σ·z dz.
            return new ShellForces(Shell.Id, mean[0], mean[1], mean[2], -mean[3], -mean[4], -mean[5], linear.Qx, linear.Qy);
        }
    }
}
