using Reacao.Solver.Linear;

namespace Reacao.Solver;

/// <summary>Nó do meridiano: raio r (≥ 0) e cota z, em m.</summary>
public sealed record AxisymmetricNode(double R, double Z);

/// <summary>
/// Trecho cônico do meridiano entre dois nós (índices na lista de nós), com espessura t (m), módulo E (kN/m²) e Poisson ν.
/// <see cref="Pressure"/> dá a pressão (kN/m²) em cada ponto (r, z), positiva para a direita de quem anda do nó inicial
/// ao final no plano (r, z) com r para a direita e z para cima: no trecho que sobe, para fora (+r); no que sai do eixo
/// para fora, para baixo (−z). Nula = sem pressão.
/// </summary>
public sealed record AxisymmetricSegment(int Start, int End, double Thickness, double E, double Poisson)
{
    public Func<double, double, double>? Pressure { get; init; }
}

/// <summary>Apoio num nó: translação radial, axial e giro do meridiano impedidos.</summary>
public sealed record AxisymmetricSupport(int Node, bool Radial, bool Axial, bool Rotation);

/// <summary>Carga em anel num nó, por metro de circunferência: Fr e Fz em kN/m, M em kN·m/m (no sentido do giro β).</summary>
public sealed record AxisymmetricRingLoad(int Node, double Fr, double Fz, double M = 0);

/// <summary>Deslocamentos de um nó: radial, axial (m) e giro do meridiano β (rad).</summary>
public sealed record AxisymmetricDisplacement(double Ur, double Uz, double Rotation);

/// <summary>
/// Esforços por metro numa ponta do trecho: N_s (meridiano) e N_θ (anel) em kN/m, M_s e M_θ em kN·m/m, tração e momento
/// que traciona a face do lado da normal positivos.
/// </summary>
public sealed record AxisymmetricForces(double Ns, double Ntheta, double Ms, double Mtheta);

/// <summary>Resultado: deslocamentos dos nós, esforços nas duas pontas de cada trecho e reações por metro de circunferência.</summary>
public sealed record AxisymmetricResult(
    IReadOnlyList<AxisymmetricDisplacement> Displacements,
    IReadOnlyList<(AxisymmetricForces Start, AxisymmetricForces End)> Forces,
    IReadOnlyDictionary<int, AxisymmetricRingLoad> Reactions);

/// <summary>
/// Casca de revolução com carga axissimétrica (tanque, silo, cúpula, fundo de reservatório), pelo elemento cônico de
/// Grafton e Strome: deslocamento no meridiano linear, normal cúbico de Hermite, três graus por nó (radial, axial e giro
/// do meridiano), teoria de Kirchhoff com membrana e flexão, integração de Gauss de 4 pontos sobre o anel inteiro
/// (Cook, Malkus e Plesha, Concepts and Applications of Finite Element Analysis, 3ª ed., cap. 10; Zienkiewicz e Taylor,
/// The Finite Element Method, casca axissimétrica). Um meridiano de dezenas de trechos substitui a malha de cascas
/// planas em volta do tanque inteiro. Nó no eixo (r = 0) tem o radial e o giro presos pela simetria.
/// </summary>
public static class AxisymmetricShell
{
    private static readonly (double X, double W)[] Gauss =
    [
        (0.5 - 0.5 * 0.8611363115940526, 0.5 * 0.3478548451374538),
        (0.5 - 0.5 * 0.3399810435848563, 0.5 * 0.6521451548625461),
        (0.5 + 0.5 * 0.3399810435848563, 0.5 * 0.6521451548625461),
        (0.5 + 0.5 * 0.8611363115940526, 0.5 * 0.3478548451374538),
    ];

    public static AxisymmetricResult Run(
        IReadOnlyList<AxisymmetricNode> nodes, IReadOnlyList<AxisymmetricSegment> segments, IReadOnlyList<AxisymmetricSupport> supports,
        IReadOnlyList<AxisymmetricRingLoad>? loads = null)
    {
        ArgumentNullException.ThrowIfNull(nodes);
        ArgumentNullException.ThrowIfNull(segments);
        ArgumentNullException.ThrowIfNull(supports);
        if (nodes.Any(n => n.R < 0))
        {
            throw new ArgumentException("O raio dos nós não pode ser negativo.", nameof(nodes));
        }

        var size = 3 * nodes.Count;
        var k = new double[size, size];
        var f = new double[size];
        foreach (var seg in segments)
        {
            var (ke, fe) = Element(nodes[seg.Start], nodes[seg.End], seg);
            var map = Map(seg);
            for (var i = 0; i < 6; i++)
            {
                f[map[i]] += fe[i];
                for (var j = 0; j < 6; j++)
                {
                    k[map[i], map[j]] += ke[i, j];
                }
            }
        }

        foreach (var load in loads ?? [])
        {
            var ring = 2 * Math.PI * nodes[load.Node].R;
            f[3 * load.Node] += ring * load.Fr;
            f[3 * load.Node + 1] += ring * load.Fz;
            f[3 * load.Node + 2] += ring * load.M;
        }

        var fixedDofs = new bool[size];
        foreach (var s in supports)
        {
            fixedDofs[3 * s.Node] |= s.Radial;
            fixedDofs[3 * s.Node + 1] |= s.Axial;
            fixedDofs[3 * s.Node + 2] |= s.Rotation;
        }

        for (var n = 0; n < nodes.Count; n++)
        {
            if (nodes[n].R == 0)
            {
                fixedDofs[3 * n] = fixedDofs[3 * n + 2] = true; // eixo de simetria
            }
        }

        var free = Enumerable.Range(0, size).Where(d => !fixedDofs[d]).ToArray();
        var reduced = new double[free.Length, free.Length];
        var rhs = new double[free.Length];
        for (var i = 0; i < free.Length; i++)
        {
            rhs[i] = f[free[i]];
            for (var j = 0; j < free.Length; j++)
            {
                reduced[i, j] = k[free[i], free[j]];
            }
        }

        var solved = free.Length > 0 ? DenseLu.Solve(reduced, rhs) : [];
        var u = new double[size];
        for (var i = 0; i < free.Length; i++)
        {
            u[free[i]] = solved[i];
        }

        var displacements = Enumerable.Range(0, nodes.Count).Select(n => new AxisymmetricDisplacement(u[3 * n], u[3 * n + 1], u[3 * n + 2])).ToList();
        var forces = segments.Select(seg =>
        {
            var local = Map(seg).Select(d => u[d]).ToArray();
            return (Resultants(nodes[seg.Start], nodes[seg.End], seg, local, 0), Resultants(nodes[seg.Start], nodes[seg.End], seg, local, 1));
        }).ToList();

        var reactions = new Dictionary<int, AxisymmetricRingLoad>();
        foreach (var n in supports.Select(s => s.Node).Concat(Enumerable.Range(0, nodes.Count).Where(i => nodes[i].R == 0)).Distinct())
        {
            var r = new double[3];
            for (var c = 0; c < 3; c++)
            {
                var d = 3 * n + c;
                if (!fixedDofs[d])
                {
                    continue;
                }

                for (var j = 0; j < size; j++)
                {
                    r[c] += k[d, j] * u[j];
                }

                r[c] -= f[d];
            }

            // Por metro de circunferência; no eixo (anel de raio zero) fica a força total.
            var ring = nodes[n].R > 0 ? 2 * Math.PI * nodes[n].R : 1;
            reactions[n] = new AxisymmetricRingLoad(n, r[0] / ring, r[1] / ring, r[2] / ring);
        }

        return new AxisymmetricResult(displacements, forces, reactions);
    }

    private static int[] Map(AxisymmetricSegment seg) =>
        [3 * seg.Start, 3 * seg.Start + 1, 3 * seg.Start + 2, 3 * seg.End, 3 * seg.End + 1, 3 * seg.End + 2];

    /// <summary>Rigidez e forças nodais do trecho, nos graus globais (radial, axial, giro) das duas pontas.</summary>
    private static (double[,] K, double[] F) Element(AxisymmetricNode a, AxisymmetricNode b, AxisymmetricSegment seg)
    {
        var (length, c, s) = Geometry(a, b);
        var d = Elasticity(seg);
        var k = new double[6, 6];
        var f = new double[6];
        foreach (var (x, w) in Gauss)
        {
            var r = a.R + c * length * x;
            var bm = Strains(x, length, c, s, r);
            var factor = 2 * Math.PI * r * length * w;
            for (var i = 0; i < 6; i++)
            {
                for (var j = 0; j < 6; j++)
                {
                    var v = 0.0;
                    for (var p = 0; p < 4; p++)
                    {
                        for (var q = 0; q < 4; q++)
                        {
                            v += bm[p, i] * d[p, q] * bm[q, j];
                        }
                    }

                    k[i, j] += factor * v;
                }
            }

            if (seg.Pressure is { } pressure)
            {
                var p = pressure(r, a.Z + s * length * x);
                var h = Hermite(x, length);
                f[1] += factor * p * h[0];
                f[2] += factor * p * h[1];
                f[4] += factor * p * h[2];
                f[5] += factor * p * h[3];
            }
        }

        // Local (u no meridiano, w na normal, β) = T·global (radial, axial, β), T simétrica e ortogonal.
        var t = new double[6, 6];
        for (var n = 0; n < 2; n++)
        {
            t[3 * n, 3 * n] = c;
            t[3 * n, 3 * n + 1] = s;
            t[3 * n + 1, 3 * n] = s;
            t[3 * n + 1, 3 * n + 1] = -c;
            t[3 * n + 2, 3 * n + 2] = 1;
        }

        var kg = new double[6, 6];
        var fg = new double[6];
        for (var i = 0; i < 6; i++)
        {
            for (var j = 0; j < 6; j++)
            {
                fg[i] += t[j, i] * f[j];
                var v = 0.0;
                for (var p = 0; p < 6; p++)
                {
                    for (var q = 0; q < 6; q++)
                    {
                        v += t[p, i] * k[p, q] * t[q, j];
                    }
                }

                kg[i, j] = v;
            }
        }

        return (kg, fg);
    }

    private static AxisymmetricForces Resultants(AxisymmetricNode a, AxisymmetricNode b, AxisymmetricSegment seg, double[] global, double x)
    {
        var (length, c, s) = Geometry(a, b);
        var local = new double[6];
        for (var n = 0; n < 2; n++)
        {
            local[3 * n] = c * global[3 * n] + s * global[3 * n + 1];
            local[3 * n + 1] = s * global[3 * n] - c * global[3 * n + 1];
            local[3 * n + 2] = global[3 * n + 2];
        }

        // No eixo o anel tem raio zero: o limite, um pouco para dentro do trecho.
        var r = a.R + c * length * x;
        if (r <= 0)
        {
            x = x == 0 ? 1e-7 : 1 - 1e-7;
            r = a.R + c * length * x;
        }

        var bm = Strains(x, length, c, s, r);
        var strain = new double[4];
        for (var p = 0; p < 4; p++)
        {
            for (var i = 0; i < 6; i++)
            {
                strain[p] += bm[p, i] * local[i];
            }
        }

        var d = Elasticity(seg);
        var stress = new double[4];
        for (var p = 0; p < 4; p++)
        {
            for (var q = 0; q < 4; q++)
            {
                stress[p] += d[p, q] * strain[q];
            }
        }

        return new AxisymmetricForces(stress[0], stress[1], stress[2], stress[3]);
    }

    private static (double Length, double C, double S) Geometry(AxisymmetricNode a, AxisymmetricNode b)
    {
        var (dr, dz) = (b.R - a.R, b.Z - a.Z);
        var length = Math.Sqrt(dr * dr + dz * dz);
        if (!(length > 0))
        {
            throw new ArgumentException("Trecho de comprimento nulo no meridiano.");
        }

        return (length, dr / length, dz / length);
    }

    /// <summary>Membrana E·t/(1 − ν²) e flexão E·t³/(12·(1 − ν²)), cada uma com [1 ν; ν 1].</summary>
    private static double[,] Elasticity(AxisymmetricSegment seg)
    {
        var membrane = seg.E * seg.Thickness / (1 - seg.Poisson * seg.Poisson);
        var bending = membrane * seg.Thickness * seg.Thickness / 12;
        return new double[,]
        {
            { membrane, seg.Poisson * membrane, 0, 0 },
            { seg.Poisson * membrane, membrane, 0, 0 },
            { 0, 0, bending, seg.Poisson * bending },
            { 0, 0, seg.Poisson * bending, bending },
        };
    }

    /// <summary>Funções de Hermite de w em ξ, com as de giro já em d/ds (multiplicadas por L).</summary>
    private static double[] Hermite(double x, double length) =>
        [1 - 3 * x * x + 2 * x * x * x, length * (x - 2 * x * x + x * x * x), 3 * x * x - 2 * x * x * x, length * (-x * x + x * x * x)];

    /// <summary>
    /// Deformações (ε_s, ε_θ, κ_s, κ_θ) pelos graus locais (u1, w1, β1, u2, w2, β2): ε_s = du/ds, ε_θ = (u·C + w·S)/r,
    /// κ_s = −d²w/ds², κ_θ = −(C/r)·dw/ds, com C = dr/ds e S = dz/ds.
    /// </summary>
    private static double[,] Strains(double x, double length, double c, double s, double r)
    {
        var h = Hermite(x, length);
        double[] d1 = [(-6 * x + 6 * x * x) / length, 1 - 4 * x + 3 * x * x, (6 * x - 6 * x * x) / length, -2 * x + 3 * x * x];
        double[] d2 = [(-6 + 12 * x) / (length * length), (-4 + 6 * x) / length, (6 - 12 * x) / (length * length), (-2 + 6 * x) / length];
        var b = new double[4, 6];
        b[0, 0] = -1 / length;
        b[0, 3] = 1 / length;
        b[1, 0] = (1 - x) * c / r;
        b[1, 3] = x * c / r;
        int[] w = [1, 2, 4, 5];
        for (var i = 0; i < 4; i++)
        {
            b[1, w[i]] = s * h[i] / r;
            b[2, w[i]] = -d2[i];
            b[3, w[i]] = -c * d1[i] / r;
        }

        return b;
    }
}
