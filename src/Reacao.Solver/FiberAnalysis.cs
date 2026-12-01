using Reacao.Core.Model;
using Reacao.Solver.Linear;

namespace Reacao.Solver;

/// <summary>
/// Lei tensão × deformação uniaxial de uma fibra (tração positiva). As leis são elásticas não lineares: valem para
/// carregamento crescente (sem descarga com deformação residual).
/// </summary>
public abstract record UniaxialMaterial
{
    internal abstract (double Stress, double Tangent) Evaluate(double strain);

    public static UniaxialMaterial Elastic(double modulus) => new ElasticLaw(modulus);

    /// <summary>Aço bilinear: módulo E até a tensão de escoamento fy, depois encruamento com a razão dada (0 = patamar).</summary>
    public static UniaxialMaterial ElasticPlastic(double modulus, double yieldStress, double hardeningRatio = 0) =>
        new BilinearLaw(modulus, yieldStress, hardeningRatio);

    /// <summary>
    /// Concreto com diagrama parábola-retângulo na compressão (ABNT NBR 6118:2014, item 8.2.10.1, com n = 2): tensão
    /// de pico <paramref name="strength"/> (positiva; use 0,85·fcd no dimensionamento ou fcm na avaliação), deformação
    /// ε_c2 no início do patamar e ε_cu no esmagamento, depois do qual a fibra não resiste. Na tração é elástico com
    /// o módulo tangente inicial até <paramref name="tensileStrength"/> e depois fissura (tensão nula).
    /// </summary>
    public static UniaxialMaterial Concrete(double strength, double peakStrain = 0.002, double ultimateStrain = 0.0035, double tensileStrength = 0) =>
        new ConcreteLaw(strength, peakStrain, ultimateStrain, tensileStrength);

    /// <summary>Material elástico só na compressão (concreto fissurado sem resistência à tração, estádio II).</summary>
    public static UniaxialMaterial NoTension(double modulus) => new NoTensionLaw(modulus);

    private sealed record NoTensionLaw(double Modulus) : UniaxialMaterial
    {
        internal override (double, double) Evaluate(double strain) => strain < 0 ? (Modulus * strain, Modulus) : (0, 0);
    }

    private sealed record ElasticLaw(double Modulus) : UniaxialMaterial
    {
        internal override (double, double) Evaluate(double strain) => (Modulus * strain, Modulus);
    }

    private sealed record BilinearLaw(double Modulus, double YieldStress, double Ratio) : UniaxialMaterial
    {
        internal override (double, double) Evaluate(double strain)
        {
            var yield = YieldStress / Modulus;
            if (Math.Abs(strain) <= yield)
            {
                return (Modulus * strain, Modulus);
            }

            var sign = Math.Sign(strain);
            return (sign * (YieldStress + Ratio * Modulus * (Math.Abs(strain) - yield)), Ratio * Modulus);
        }
    }

    private sealed record ConcreteLaw(double Strength, double PeakStrain, double UltimateStrain, double TensileStrength) : UniaxialMaterial
    {
        internal override (double, double) Evaluate(double strain)
        {
            var initial = 2 * Strength / PeakStrain;
            if (strain >= 0)
            {
                return TensileStrength > 0 && strain <= TensileStrength / initial ? (initial * strain, initial) : (0, 0);
            }

            var c = -strain;
            if (c > UltimateStrain)
            {
                return (0, 0);
            }

            if (c >= PeakStrain)
            {
                return (-Strength, 0);
            }

            var r = 1 - c / PeakStrain;
            return (-Strength * (1 - r * r), 2 * Strength * r / PeakStrain);
        }
    }
}

/// <summary>Fibra de uma seção: cota z a partir do eixo de referência (positiva para cima, no z local), área e material.</summary>
public sealed record Fiber(double Z, double Area, UniaxialMaterial Material);

/// <summary>
/// Seção discretizada em fibras para flexão num plano com esforço normal: deformação ε(z) = ε0 − κ·z (curvatura
/// positiva comprime o lado +z), N = Σσ·A e M = −Σσ·A·z. Referência: Spacone, Filippou e Taucer, "Fibre beam-column
/// model for non-linear analysis of R/C frames", Earthquake Engineering and Structural Dynamics, 1996.
/// </summary>
public sealed class FiberSection
{
    public FiberSection(IEnumerable<Fiber> fibers)
    {
        Fibers = fibers.ToList();
        if (Fibers.Count == 0)
        {
            throw new ArgumentException("A seção precisa de pelo menos uma fibra.", nameof(fibers));
        }
    }

    public IReadOnlyList<Fiber> Fibers { get; }

    /// <summary>Retângulo de largura b e altura h centrado no eixo, em camadas iguais.</summary>
    public static FiberSection Rectangle(double width, double height, UniaxialMaterial material, int layers = 40) =>
        new(Enumerable.Range(0, layers).Select(i => new Fiber(-height / 2 + (i + 0.5) * height / layers, width * height / layers, material)));

    /// <summary>A mesma seção com mais fibras (por exemplo, as barras de armadura).</summary>
    public FiberSection With(params Fiber[] more) => new(Fibers.Concat(more));

    /// <summary>Esforços e rigidez tangente [[∂N/∂ε0, ∂N/∂κ], [∂M/∂ε0, ∂M/∂κ]] para a deformação dada.</summary>
    public (double N, double M, double[,] Tangent) Response(double axialStrain, double curvature)
    {
        double n = 0, m = 0, d11 = 0, d12 = 0, d22 = 0;
        foreach (var fiber in Fibers)
        {
            var (stress, tangent) = fiber.Material.Evaluate(axialStrain - curvature * fiber.Z);
            n += stress * fiber.Area;
            m -= stress * fiber.Area * fiber.Z;
            d11 += tangent * fiber.Area;
            d12 -= tangent * fiber.Area * fiber.Z;
            d22 += tangent * fiber.Area * fiber.Z * fiber.Z;
        }

        return (n, m, new[,] { { d11, d12 }, { d12, d22 } });
    }

    /// <summary>
    /// Momento para uma curvatura, com o esforço normal dado: a deformação do eixo é achada por bissecção (o esforço
    /// normal cresce com ela), o que funciona também com as fibras no patamar.
    /// </summary>
    public double Moment(double curvature, double axial = 0)
    {
        double lo = -1e-6, hi = 1e-6;
        while (Response(lo, curvature).N > axial)
        {
            lo *= 2;
            if (lo < -1e3)
            {
                throw new InvalidOperationException("A seção não resiste a este esforço normal de compressão nesta curvatura.");
            }
        }

        while (Response(hi, curvature).N < axial)
        {
            hi *= 2;
            if (hi > 1e3)
            {
                throw new InvalidOperationException("A seção não resiste a este esforço normal de tração nesta curvatura.");
            }
        }

        for (var iteration = 0; iteration < 200; iteration++)
        {
            var mid = (lo + hi) / 2;
            if (Response(mid, curvature).N < axial)
            {
                lo = mid;
            }
            else
            {
                hi = mid;
            }
        }

        return Response((lo + hi) / 2, curvature).M;
    }
}

/// <summary>Opções da análise de pórtico plano com seções de fibras.</summary>
public sealed record FiberFrameOptions
{
    /// <summary>Número de elementos em que cada barra é dividida.</summary>
    public int Divisions { get; init; } = 8;

    public int Steps { get; init; } = 20;

    /// <summary>
    /// Nó de controle: quando informado, a análise é por controle de deslocamento (o fator de carga é incógnita) e
    /// segue além da carga máxima; nulo = controle de carga até o fator 1.
    /// </summary>
    public Node? ControlNode { get; init; }

    /// <summary>Componente do deslocamento de controle: 0 = Ux, 2 = Uz, 4 = Ry.</summary>
    public int ControlComponent { get; init; } = 2;

    /// <summary>Deslocamento de controle no fim da análise (com sinal).</summary>
    public double TargetDisplacement { get; init; }

    public double Tolerance { get; init; } = 1e-8;
    public int MaxIterations { get; init; } = 60;
}

/// <summary>Estado convergido de um passo da análise com fibras.</summary>
/// <param name="Sections">Por barra: esforço normal e momento nas seções de integração, do início ao fim.</param>
public sealed record FiberStep(
    double LoadFactor,
    IReadOnlyDictionary<int, NodeDisplacement> Displacements,
    IReadOnlyDictionary<int, SupportReaction> Reactions,
    IReadOnlyDictionary<int, IReadOnlyList<(double X, double N, double M)>> Sections);

/// <summary>
/// Plasticidade distribuída em pórticos planos: cada barra é dividida em elementos de viga (deslocamento axial linear
/// e transversal cúbico) com a seção de fibras integrada em três pontos de Gauss-Lobatto (as duas pontas e o meio),
/// de modo que as seções mais solicitadas são amostradas. Não linearidade só do material; deslocamentos pequenos.
/// O elemento é formulado em deslocamentos: dentro de cada elemento o equilíbrio vale em média, e a carga de colapso
/// converge por cima com o refinamento (cerca de 1,4% acima com 24 elementos por barra e 0,4% com 96).
/// Barras sem seção de fibras ficam elásticas. Cargas nos nós e uniformes nas barras.
/// </summary>
public static class FiberFrameAnalysis
{
    private static readonly double[] Points = { -1, 0, 1 };
    private static readonly double[] Weights = { 1.0 / 3, 4.0 / 3, 1.0 / 3 };

    public static IReadOnlyList<FiberStep> Run(
        StructuralModel model, LoadCase loadCase, IReadOnlyDictionary<Member, FiberSection> sections, FiberFrameOptions? options = null)
    {
        options ??= new FiberFrameOptions();
        if (model.Space != ModelSpace.PlaneXZ || model.Shells.Count > 0 || model.HasConstraints)
        {
            throw new NotSupportedException("A análise com fibras vale para pórticos planos (plano XZ), sem cascas nem restrições entre nós.");
        }

        if (loadCase.IncludeSelfWeight || loadCase.DistributedLoads.Count + loadCase.PointLoads.Count + loadCase.PointMoments.Count
            + loadCase.DistributedMoments.Count + loadCase.TemperatureLoads.Count + loadCase.Elongations.Count + loadCase.SupportDisplacements.Count > 0)
        {
            throw new NotSupportedException("A análise com fibras aceita cargas nos nós e cargas uniformes nas barras.");
        }

        // Malha: nós do modelo e nós internos das barras. Incógnitas locais (u, w, θ) com θ = dw/dx anti-horário.
        var position = new List<(double X, double Z)>();
        var nodeIndex = new Dictionary<int, int>();
        foreach (var n in model.Nodes.OrderBy(n => n.Id))
        {
            nodeIndex[n.Id] = position.Count;
            position.Add((n.X, n.Z));
        }

        var elements = new List<(Member Member, int A, int B, FiberSection? Section, double Start)>();
        foreach (var m in model.Members.OrderBy(m => m.Id))
        {
            if (m.Behavior != MemberBehavior.Frame || m.ConnectionAtStart != EndConnection.Rigid || m.ConnectionAtEnd != EndConnection.Rigid
                || m.SectionAtEnd is not null || !m.OffsetAtStart.IsZero || !m.OffsetAtEnd.IsZero || m.Foundation is { IsActive: true })
            {
                throw new NotSupportedException($"Barra {m.Id}: a análise com fibras aceita barras de pórtico prismáticas com ligações rígidas.");
            }

            sections.TryGetValue(m, out var section);
            var previous = nodeIndex[m.Start.Id];
            for (var i = 1; i <= options.Divisions; i++)
            {
                int next;
                if (i == options.Divisions)
                {
                    next = nodeIndex[m.End.Id];
                }
                else
                {
                    var t = (double)i / options.Divisions;
                    next = position.Count;
                    position.Add((m.Start.X + t * (m.End.X - m.Start.X), m.Start.Z + t * (m.End.Z - m.Start.Z)));
                }

                elements.Add((m, previous, next, section, m.Length * (i - 1) / options.Divisions));
                previous = next;
            }
        }

        var size = 3 * position.Count;
        var restrained = new bool[size];
        var springs = new double[size];
        foreach (var s in model.Supports)
        {
            if (s.Axes is not null)
            {
                throw new NotSupportedException("A análise com fibras não aceita apoios inclinados.");
            }

            var a = 3 * nodeIndex[s.Node.Id];
            int[] components = { 0, 2, 4 };
            for (var c = 0; c < 3; c++)
            {
                restrained[a + c] = s.Fixes[components[c]];
                springs[a + c] = s.Fixes[components[c]] ? 0 : s.Springs[components[c]];
            }
        }

        // Cargas de referência. Momento My do programa é horário no desenho: θ anti-horário recebe −My.
        var reference = new double[size];
        foreach (var nl in loadCase.NodalLoads)
        {
            var a = 3 * nodeIndex[nl.Node.Id];
            reference[a] += nl.Fx;
            reference[a + 1] += nl.Fz;
            reference[a + 2] -= nl.My;
        }

        var uniform = loadCase.UniformLoads.ToLookup(l => l.Member);
        foreach (var (m, a, b, _, _) in elements)
        {
            var (xa, za) = position[a];
            var (xb, zb) = position[b];
            var length = Math.Sqrt((xb - xa) * (xb - xa) + (zb - za) * (zb - za));
            double c = (xb - xa) / length, s = (zb - za) / length;
            foreach (var load in uniform[m])
            {
                // Componentes globais (X, Z) da carga por comprimento.
                var (qx, qz) = load.Direction switch
                {
                    LoadDirection.GlobalX => (load.Value, 0.0),
                    LoadDirection.GlobalZ => (0.0, load.Value),
                    LoadDirection.LocalX => (load.Value * c, load.Value * s),
                    LoadDirection.LocalZ => (-load.Value * s, load.Value * c),
                    _ => throw new NotSupportedException("Carga fora do plano numa análise plana."),
                };
                if (load.Projected)
                {
                    throw new NotSupportedException("A análise com fibras não aceita carga por comprimento projetado.");
                }

                // Carga transversal local (para o momento de engastamento) e nodais equivalentes.
                var transverse = -qx * s + qz * c;
                reference[3 * a] += qx * length / 2;
                reference[3 * a + 1] += qz * length / 2;
                reference[3 * a + 2] += transverse * length * length / 12;
                reference[3 * b] += qx * length / 2;
                reference[3 * b + 1] += qz * length / 2;
                reference[3 * b + 2] -= transverse * length * length / 12;
            }
        }

        var free = Enumerable.Range(0, size).Where(d => !restrained[d]).ToArray();
        var freeIndex = Enumerable.Repeat(-1, size).ToArray();
        for (var i = 0; i < free.Length; i++)
        {
            freeIndex[free[i]] = i;
        }

        var u = new double[size];
        var sectionState = new Dictionary<int, List<(double X, double N, double M)>>();
        var initialTangent = new Dictionary<FiberSection, double[,]>();

        (SparseMatrix K, double[] Internal) Assemble()
        {
            var k = new SparseMatrix(size);
            var inner = new double[size];
            sectionState.Clear();
            foreach (var (m, a, b, section, start) in elements)
            {
                var (xa, za) = position[a];
                var (xb, zb) = position[b];
                var length = Math.Sqrt((xb - xa) * (xb - xa) + (zb - za) * (zb - za));
                double c = (xb - xa) / length, s = (zb - za) / length;
                int[] map = { 3 * a, 3 * a + 1, 3 * a + 2, 3 * b, 3 * b + 1, 3 * b + 2 };
                // Local: u = c·U + s·W, w = −s·U + c·W, θ igual.
                var t = new double[6, 6];
                for (var e = 0; e < 2; e++)
                {
                    t[3 * e, 3 * e] = c;
                    t[3 * e, 3 * e + 1] = s;
                    t[3 * e + 1, 3 * e] = -s;
                    t[3 * e + 1, 3 * e + 1] = c;
                    t[3 * e + 2, 3 * e + 2] = 1;
                }

                var local = new double[6];
                for (var i = 0; i < 6; i++)
                {
                    for (var j = 0; j < 6; j++)
                    {
                        local[i] += t[i, j] * u[map[j]];
                    }
                }

                var fl = new double[6];
                var kl = new double[6, 6];
                var ea = m.Material.ElasticModulus * m.Section.Area * (m.Modifiers?.Axial ?? 1.0);
                var ei = m.Material.ElasticModulus * m.Section.InertiaY * (m.Modifiers?.BendingY ?? 1.0);
                if (!sectionState.TryGetValue(m.Id, out var states))
                {
                    sectionState[m.Id] = states = new List<(double, double, double)>();
                }

                for (var g = 0; g < 3; g++)
                {
                    var xi = Points[g];
                    // ε0 = (u2 − u1)/L; κ = w″ com as funções de Hermite.
                    var bAxial = new[] { -1 / length, 0, 0, 1 / length, 0, 0 };
                    var bBend = new[]
                    {
                        0, 6 * xi / (length * length), (3 * xi - 1) / length, 0, -6 * xi / (length * length), (3 * xi + 1) / length,
                    };
                    double strain = 0, curvature = 0;
                    for (var i = 0; i < 6; i++)
                    {
                        strain += bAxial[i] * local[i];
                        curvature += bBend[i] * local[i];
                    }

                    double n, moment;
                    double[,] d;
                    if (section is null)
                    {
                        (n, moment, d) = (ea * strain, ei * curvature, new[,] { { ea, 0 }, { 0, ei } });
                    }
                    else
                    {
                        (n, moment, d) = section.Response(strain, curvature);
                        // Piso na rigidez tangente (não altera as forças): mantém o sistema regular quando todas as
                        // fibras da seção estão no patamar.
                        if (!initialTangent.TryGetValue(section, out var d0))
                        {
                            initialTangent[section] = d0 = section.Response(0, 0).Tangent;
                        }

                        d[0, 0] = Math.Max(d[0, 0], 1e-9 * d0[0, 0]);
                        d[1, 1] = Math.Max(d[1, 1], 1e-9 * d0[1, 1]);
                    }

                    states.Add((start + (xi + 1) / 2 * length, n, moment));
                    var weight = Weights[g] * length / 2;
                    for (var i = 0; i < 6; i++)
                    {
                        fl[i] += weight * (bAxial[i] * n + bBend[i] * moment);
                        for (var j = 0; j < 6; j++)
                        {
                            kl[i, j] += weight * (bAxial[i] * (d[0, 0] * bAxial[j] + d[0, 1] * bBend[j]) + bBend[i] * (d[1, 0] * bAxial[j] + d[1, 1] * bBend[j]));
                        }
                    }
                }

                for (var i = 0; i < 6; i++)
                {
                    for (var p = 0; p < 6; p++)
                    {
                        inner[map[i]] += t[p, i] * fl[p];
                        for (var j = 0; j < 6; j++)
                        {
                            var sum = 0.0;
                            for (var q = 0; q < 6; q++)
                            {
                                sum += kl[p, q] * t[q, j];
                            }

                            k[map[i], map[j]] += t[p, i] * sum;
                        }
                    }
                }
            }

            for (var dof = 0; dof < size; dof++)
            {
                if (springs[dof] != 0)
                {
                    inner[dof] += springs[dof] * u[dof];
                    k[dof, dof] += springs[dof];
                }
            }

            return (k, inner);
        }

        double[] Solve(SparseMatrix k, double[] rhs)
        {
            var reduced = new double[free.Length, free.Length];
            for (var i = 0; i < free.Length; i++)
            {
                foreach (var (column, value) in k.Row(free[i]))
                {
                    if (freeIndex[column] >= 0)
                    {
                        reduced[i, freeIndex[column]] = value;
                    }
                }
            }

            return DenseLu.Solve(reduced, rhs);
        }

        var control = -1;
        var controlSign = 1.0;
        if (options.ControlNode is { } controlNode)
        {
            var component = options.ControlComponent switch
            {
                0 => 0,
                2 => 1,
                4 => 2,
                _ => throw new ArgumentException("O componente de controle precisa ser 0 (Ux), 2 (Uz) ou 4 (Ry)."),
            };
            controlSign = component == 2 ? -1.0 : 1.0;
            control = freeIndex[3 * nodeIndex[controlNode.Id] + component];
            if (control < 0)
            {
                throw new ArgumentException("O deslocamento de controle está impedido por apoio.");
            }
        }

        var loadVector = free.Select(d => reference[d]).ToArray();
        var scale = Math.Max(reference.Max(Math.Abs), double.Epsilon);
        var results = new List<FiberStep>();
        var lambda = 0.0;
        for (var step = 1; step <= options.Steps; step++)
        {
            var target = controlSign * options.TargetDisplacement * step / options.Steps;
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
                    && Math.Abs(controlError) <= 1e-12 * Math.Max(1.0, Math.Abs(target)))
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
                        // Controle de deslocamento: δu = δu_r + δλ·δu_t, com δλ tal que o nó de controle chegue ao alvo.
                        var byLoad = Solve(k, loadVector);
                        var change = (controlError - byResidual[control]) / byLoad[control];
                        lambda += change;
                        delta = byResidual.Select((x, i) => x + change * byLoad[i]).ToArray();
                    }
                }
                catch (InvalidOperationException)
                {
                    throw new InvalidOperationException(
                        $"A rigidez tangente ficou singular no passo {step}: a estrutura chegou à carga de colapso. Use o controle de deslocamento para seguir a curva.");
                }

                for (var i = 0; i < free.Length; i++)
                {
                    u[free[i]] += delta[i];
                }
            }

            if (!converged)
            {
                throw new InvalidOperationException($"A análise com fibras não convergiu no passo {step} de {options.Steps}.");
            }

            var displacements = model.Nodes.ToDictionary(
                n => n.Id,
                n =>
                {
                    var a = 3 * nodeIndex[n.Id];
                    return new NodeDisplacement(n.Id, u[a], 0, u[a + 1], 0, -u[a + 2], 0);
                });
            var reactions = model.Supports.ToDictionary(
                s => s.Node.Id,
                s =>
                {
                    var a = 3 * nodeIndex[s.Node.Id];
                    double R(int c) => restrained[a + c] ? inner[a + c] - lambda * reference[a + c] : -springs[a + c] * u[a + c];
                    return new SupportReaction(s.Node.Id, R(0), 0, R(1), 0, -R(2), 0);
                });
            results.Add(new FiberStep(
                lambda, displacements, reactions,
                sectionState.ToDictionary(kv => kv.Key, kv => (IReadOnlyList<(double, double, double)>)kv.Value.ToList())));
        }

        return results;
    }
}
