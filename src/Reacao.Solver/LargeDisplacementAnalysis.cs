using Reacao.Core.Model;
using Reacao.Solver.Linear;

namespace Reacao.Solver;

/// <summary>Esforços de uma barra na análise de grandes deslocamentos, nos eixos que acompanham a barra deformada.</summary>
/// <param name="Axial">Esforço normal (tração positiva).</param>
/// <param name="MomentStart">Momento fletor na extremidade inicial (convenção de My: positivo traciona a face −z local).</param>
/// <param name="MomentEnd">Momento fletor na extremidade final (mesma convenção).</param>
public sealed record LargeDisplacementMember(double Axial, double MomentStart, double MomentEnd);

/// <summary>Estado convergido de um passo de carga.</summary>
public sealed record LargeDisplacementStep(
    double LoadFactor,
    IReadOnlyDictionary<int, NodeDisplacement> Displacements,
    IReadOnlyDictionary<int, SupportReaction> Reactions,
    IReadOnlyDictionary<int, LargeDisplacementMember> Members,
    int Iterations);

/// <summary>
/// Análise estática com grandes deslocamentos e grandes rotações (não linearidade geométrica completa), pela
/// formulação corrotacional: cada barra tem um sistema de eixos que acompanha a sua corda; nele as deformações são
/// pequenas e valem as relações lineares da barra, e toda a não linearidade vem da mudança de posição e de direção.
/// O carregamento (forças nodais de direção fixa e deslocamentos impostos) cresce em passos e cada passo é
/// equilibrado por Newton-Raphson com a rigidez tangente (material + geométrica).
/// Referências: Crisfield, Non-linear Finite Element Analysis of Solids and Structures, vol. 1, cap. 7 (viga
/// corrotacional plana) e cap. 3 (treliça); Cook, Malkus e Plesha, 3ª ed., cap. 17 (problemas não lineares).
/// </summary>
/// <remarks>
/// Aceita barras de treliça (plano ou espaço) e barras de pórtico do modelo plano, prismáticas, com ligações
/// rígidas, sem trechos rígidos, sem base elástica e sem deformação por cortante. Cargas só nos nós. O pórtico
/// espacial com grandes rotações ainda não está disponível.
/// </remarks>
public static class LargeDisplacementAnalysis
{
    private const int Dof = 6;

    /// <param name="steps">Número de passos de carga iguais.</param>
    /// <param name="tolerance">Tolerância relativa do desequilíbrio de forças.</param>
    public static IReadOnlyList<LargeDisplacementStep> Run(
        StructuralModel model, LoadCase loadCase, int steps = 10, double tolerance = 1e-9, int maxIterations = 50)
    {
        var issues = model.Validate().Where(i => i.Severity == Core.Validation.IssueSeverity.Error).ToList();
        if (issues.Count > 0)
        {
            throw new InvalidModelException(issues);
        }

        CheckScope(model, loadCase);
        var plane = model.Space == ModelSpace.PlaneXZ;
        var nodes = model.Nodes.OrderBy(n => n.Id).ToList();
        var index = nodes.Select((n, i) => (n.Id, i)).ToDictionary(x => x.Id, x => x.i);
        var n = Dof * nodes.Count;

        var restrained = new bool[n];
        var springs = new double[n];
        var hasFrame = new HashSet<int>();
        foreach (var m in model.Members.Where(m => m.Behavior == MemberBehavior.Frame))
        {
            hasFrame.Add(m.Start.Id);
            hasFrame.Add(m.End.Id);
        }

        foreach (var node in nodes)
        {
            var a = Dof * index[node.Id];
            if (plane)
            {
                restrained[a + 1] = restrained[a + 3] = restrained[a + 5] = true;
            }

            if (!hasFrame.Contains(node.Id))
            {
                restrained[a + 3] = restrained[a + 4] = restrained[a + 5] = true;
            }
        }

        var supported = new bool[n];
        foreach (var s in model.Supports)
        {
            var a = Dof * index[s.Node.Id];
            for (var c = 0; c < Dof; c++)
            {
                if (s.Fixes[c])
                {
                    restrained[a + c] = supported[a + c] = true;
                }
                else
                {
                    springs[a + c] = s.Springs[c];
                }
            }
        }

        var external = new double[n];
        foreach (var nl in loadCase.NodalLoads)
        {
            var a = Dof * index[nl.Node.Id];
            var values = new[] { nl.Fx, nl.Fy, nl.Fz, nl.Mx, nl.My, nl.Mz };
            for (var c = 0; c < Dof; c++)
            {
                external[a + c] += values[c];
            }
        }

        var imposed = new double[n];
        foreach (var sd in loadCase.SupportDisplacements)
        {
            var a = Dof * index[sd.Node.Id];
            for (var c = 0; c < Dof; c++)
            {
                if (sd.Values[c] != 0 && !supported[a + c])
                {
                    throw new NotSupportedException(
                        $"Deslocamento imposto no nó {sd.Node.Id} num grau de liberdade sem apoio fixo: na análise de grandes deslocamentos ele precisa de apoio fixo.");
                }

                imposed[a + c] += sd.Values[c];
            }
        }

        var free = Enumerable.Range(0, n).Where(d => !restrained[d]).ToArray();
        var elements = model.Members.Select(m => new Element(m, Dof * index[m.Start.Id], Dof * index[m.End.Id])).ToList();
        var u = new double[n];
        var results = new List<LargeDisplacementStep>();
        var forceScale = Math.Max(external.Max(Math.Abs), 0);
        var roundoff = model.Members.Max(m => m.Material.ElasticModulus * m.Section.Area) * 1e-3;

        for (var step = 1; step <= steps; step++)
        {
            var lambda = (double)step / steps;
            for (var d = 0; d < n; d++)
            {
                if (supported[d])
                {
                    u[d] = lambda * imposed[d];
                }
            }

            var converged = false;
            var iterations = 0;
            double[] inner = Array.Empty<double>();
            for (var iteration = 1; iteration <= maxIterations; iteration++)
            {
                iterations = iteration;
                var k = new double[n, n];
                inner = new double[n];
                foreach (var e in elements)
                {
                    e.Assemble(u, k, inner);
                }

                for (var d = 0; d < n; d++)
                {
                    inner[d] += springs[d] * u[d];
                    k[d, d] += springs[d];
                }

                var residual = new double[free.Length];
                var norm = 0.0;
                var scale = lambda * forceScale;
                for (var i = 0; i < free.Length; i++)
                {
                    residual[i] = lambda * external[free[i]] - inner[free[i]];
                    norm = Math.Max(norm, Math.Abs(residual[i]));
                }

                for (var d = 0; d < n; d++)
                {
                    if (restrained[d])
                    {
                        scale = Math.Max(scale, Math.Abs(inner[d]));
                    }
                }

                // Piso de arredondamento: as forças internas são diferenças de parcelas da ordem de EA.
                if (iteration > 1 && norm <= Math.Max(tolerance * scale, 1e-12 * roundoff))
                {
                    converged = true;
                    break;
                }

                var kff = new double[free.Length, free.Length];
                for (var i = 0; i < free.Length; i++)
                {
                    for (var j = 0; j < free.Length; j++)
                    {
                        kff[i, j] = k[free[i], free[j]];
                    }
                }

                double[] delta;
                try
                {
                    delta = free.Length == 0 ? Array.Empty<double>() : DenseLu.Solve(kff, residual);
                }
                catch (InvalidOperationException)
                {
                    throw new InvalidOperationException(
                        $"A rigidez tangente ficou singular no passo {step}: a estrutura chegou a um ponto limite ou é um mecanismo.");
                }

                for (var i = 0; i < free.Length; i++)
                {
                    u[free[i]] += delta[i];
                }

                if (free.Length == 0)
                {
                    // Tudo imposto: basta avaliar as forças internas mais uma vez.
                    continue;
                }
            }

            if (!converged)
            {
                throw new InvalidOperationException(
                    $"A análise de grandes deslocamentos não convergiu no passo {step} de {steps}. Aumente o número de passos.");
            }

            foreach (var e in elements)
            {
                e.Commit();
            }

            results.Add(Collect(model, nodes, index, elements, u, inner, external, supported, springs, lambda, iterations));
        }

        return results;
    }

    private static LargeDisplacementStep Collect(
        StructuralModel model, List<Node> nodes, Dictionary<int, int> index, List<Element> elements, double[] u,
        double[] inner, double[] external, bool[] supported, double[] springs, double lambda, int iterations)
    {
        var displacements = nodes.ToDictionary(
            node => node.Id,
            node =>
            {
                var a = Dof * index[node.Id];
                return new NodeDisplacement(node.Id, u[a], u[a + 1], u[a + 2], u[a + 3], u[a + 4], u[a + 5]);
            });
        var reactions = new Dictionary<int, SupportReaction>();
        foreach (var s in model.Supports)
        {
            var a = Dof * index[s.Node.Id];
            var r = new double[Dof];
            for (var c = 0; c < Dof; c++)
            {
                var d = a + c;
                r[c] = supported[d] ? inner[d] - lambda * external[d] : -springs[d] * u[d];
            }

            reactions[s.Node.Id] = new SupportReaction(s.Node.Id, r[0], r[1], r[2], r[3], r[4], r[5]);
        }

        return new LargeDisplacementStep(
            lambda, displacements, reactions, elements.ToDictionary(e => e.Member.Id, e => e.Forces), iterations);
    }

    private static void CheckScope(StructuralModel model, LoadCase loadCase)
    {
        if (loadCase.IncludeSelfWeight || loadCase.UniformLoads.Count + loadCase.DistributedLoads.Count
            + loadCase.PointLoads.Count + loadCase.PointMoments.Count + loadCase.DistributedMoments.Count
            + loadCase.TemperatureLoads.Count + loadCase.Elongations.Count > 0)
        {
            throw new NotSupportedException(
                "A análise de grandes deslocamentos só aceita cargas nos nós e deslocamentos impostos. Divida a barra e aplique as cargas nos nós.");
        }

        if (model.Diaphragms.Count > 0 || model.Shells.Count > 0 || model.Supports.Any(s => s.Axes is not null))
        {
            throw new NotSupportedException("A análise de grandes deslocamentos ainda não aceita cascas, diafragmas nem apoios inclinados.");
        }

        foreach (var m in model.Members)
        {
            if (m.Behavior == MemberBehavior.Truss)
            {
                continue;
            }

            var simple = m.ConnectionAtStart == EndConnection.Rigid && m.ConnectionAtEnd == EndConnection.Rigid
                && m.SectionAtEnd is null && m.Foundation is not { IsActive: true }
                && m.OffsetAtStart == Vector3.Zero && m.OffsetAtEnd == Vector3.Zero && m.AxialLimit == AxialLimit.None;
            if (model.Space != ModelSpace.PlaneXZ || !simple)
            {
                throw new NotSupportedException(
                    $"Barra {m.Id}: a análise de grandes deslocamentos aceita treliças e barras de pórtico do modelo plano, prismáticas e com ligações rígidas.");
            }
        }
    }

    /// <summary>Barra corrotacional: treliça no espaço ou pórtico no plano XZ.</summary>
    private sealed class Element
    {
        private readonly int _a;
        private readonly int _b;
        private readonly double _l0;
        private readonly double _ea;
        private readonly double _ei;
        private readonly double _beta0;
        private double _alpha;
        private double _alphaTrial;

        public Element(Member member, int a, int b)
        {
            Member = member;
            _a = a;
            _b = b;
            _l0 = member.Length;
            _ea = member.Material.ElasticModulus * member.Section.Area;
            _ei = member.Material.ElasticModulus * member.Section.InertiaY;
            _beta0 = Math.Atan2(member.End.Z - member.Start.Z, member.End.X - member.Start.X);
        }

        public Member Member { get; }

        public LargeDisplacementMember Forces { get; private set; } = new(0, 0, 0);

        public void Commit() => _alpha = _alphaTrial;

        public void Assemble(double[] u, double[,] k, double[] f)
        {
            if (Member.Behavior == MemberBehavior.Truss)
            {
                Truss(u, k, f);
            }
            else
            {
                Frame(u, k, f);
            }
        }

        private void Truss(double[] u, double[,] k, double[] f)
        {
            var d = new[]
            {
                Member.End.X - Member.Start.X + u[_b] - u[_a],
                Member.End.Y - Member.Start.Y + u[_b + 1] - u[_a + 1],
                Member.End.Z - Member.Start.Z + u[_b + 2] - u[_a + 2],
            };
            var l = Math.Sqrt(d[0] * d[0] + d[1] * d[1] + d[2] * d[2]);
            var axial = _ea * (l * l - _l0 * _l0) / (_l0 * (l + _l0));
            Forces = new LargeDisplacementMember(axial, 0, 0);
            for (var i = 0; i < 3; i++)
            {
                var ni = d[i] / l;
                f[_a + i] -= axial * ni;
                f[_b + i] += axial * ni;
                for (var j = 0; j < 3; j++)
                {
                    var nj = d[j] / l;
                    var value = _ea / _l0 * ni * nj + axial / l * ((i == j ? 1.0 : 0.0) - ni * nj);
                    k[_a + i, _a + j] += value;
                    k[_b + i, _b + j] += value;
                    k[_a + i, _b + j] -= value;
                    k[_b + i, _a + j] -= value;
                }
            }
        }

        private void Frame(double[] u, double[,] k, double[] f)
        {
            // Graus de liberdade no plano: (Ux, Uz, θ) por nó, com θ = −Ry (giro de X para Z).
            int[] map = { _a, _a + 2, _a + 4, _b, _b + 2, _b + 4 };
            double[] sign = { 1, 1, -1, 1, 1, -1 };
            var dx = Member.End.X - Member.Start.X + u[_b] - u[_a];
            var dz = Member.End.Z - Member.Start.Z + u[_b + 2] - u[_a + 2];
            var l = Math.Sqrt(dx * dx + dz * dz);
            var c = dx / l;
            var s = dz / l;

            // Giro de corpo rígido da corda, acompanhado sem saltos de 2π a partir do último estado convergido.
            var raw = Math.Atan2(dz, dx) - _beta0;
            var alpha = raw + 2 * Math.PI * Math.Round((_alpha - raw) / (2 * Math.PI));
            _alphaTrial = alpha;

            var stretch = (l * l - _l0 * _l0) / (l + _l0);
            var t1 = -u[_a + 4] - alpha;
            var t2 = -u[_b + 4] - alpha;
            var axial = _ea * stretch / _l0;
            var m1 = _ei / _l0 * (4 * t1 + 2 * t2);
            var m2 = _ei / _l0 * (2 * t1 + 4 * t2);
            // Momento fletor (convenção de My) nas duas extremidades, a partir dos momentos de extremidade em θ.
            Forces = new LargeDisplacementMember(axial, m1, -m2);

            double[] r = { -c, -s, 0, c, s, 0 };
            double[] z = { s, -c, 0, -s, c, 0 };
            var b = new double[3, 6];
            for (var j = 0; j < 6; j++)
            {
                b[0, j] = r[j];
                b[1, j] = -z[j] / l;
                b[2, j] = -z[j] / l;
            }

            b[1, 2] += 1;
            b[2, 5] += 1;
            double[,] kl =
            {
                { _ea / _l0, 0, 0 },
                { 0, 4 * _ei / _l0, 2 * _ei / _l0 },
                { 0, 2 * _ei / _l0, 4 * _ei / _l0 },
            };
            double[] q = { axial, m1, m2 };
            for (var i = 0; i < 6; i++)
            {
                var fi = 0.0;
                for (var p = 0; p < 3; p++)
                {
                    fi += b[p, i] * q[p];
                }

                f[map[i]] += sign[i] * fi;
                for (var j = 0; j < 6; j++)
                {
                    var value = axial / l * z[i] * z[j] + (m1 + m2) / (l * l) * (r[i] * z[j] + z[i] * r[j]);
                    for (var p = 0; p < 3; p++)
                    {
                        for (var w = 0; w < 3; w++)
                        {
                            value += b[p, i] * kl[p, w] * b[w, j];
                        }
                    }

                    k[map[i], map[j]] += sign[i] * sign[j] * value;
                }
            }
        }
    }
}
