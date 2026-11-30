using Reacao.Core.Model;

namespace Reacao.Solver.Frame2D;

/// <summary>
/// Cargas de uma barra já decompostas no sistema local: distribuída uniforme (qx, qy) e concentradas.
/// </summary>
internal sealed class LocalMemberLoads
{
    public double Qx { get; set; }
    public double Qy { get; set; }
    public List<(double Position, double Px, double Py)> PointLoads { get; } = new();

    public bool IsEmpty => Qx == 0 && Qy == 0 && PointLoads.Count == 0;
}

/// <summary>
/// Matrizes da barra de pórtico plano (Euler-Bernoulli), no sistema local.
/// Ordem dos graus de liberdade locais: [u_i, v_i, θ_i, u_j, v_j, θ_j].
/// Convenção de esforços de extremidade ("convenção do método da rigidez", Martha cap. 6):
/// forças positivas no sentido dos eixos locais e momentos anti-horários positivos, atuando na barra.
/// </summary>
internal static class MemberMatrices
{
    public const int StartRotation = 2;
    public const int EndRotation = 5;

    /// <summary>Matriz de rigidez local 6×6, sem liberações.</summary>
    public static double[,] LocalStiffness(Member m)
    {
        var e = m.Material.ElasticModulus;
        var a = m.Section.Area;
        // Barra de treliça: as duas rotações são condensadas depois, então a inércia não influencia o resultado;
        // um valor positivo evita a divisão por zero na condensação.
        var i = m.Section.Inertia > 0 ? m.Section.Inertia : 1.0;
        var l = m.Length;

        var ea = e * a / l;
        var k1 = 12 * e * i / (l * l * l);
        var k2 = 6 * e * i / (l * l);
        var k3 = 4 * e * i / l;
        var k4 = 2 * e * i / l;

        return new double[6, 6]
        {
            { ea, 0, 0, -ea, 0, 0 },
            { 0, k1, k2, 0, -k1, k2 },
            { 0, k2, k3, 0, -k2, k4 },
            { -ea, 0, 0, ea, 0, 0 },
            { 0, -k1, -k2, 0, k1, -k2 },
            { 0, k2, k4, 0, -k2, k3 },
        };
    }

    /// <summary>
    /// Esforços de engastamento perfeito (barra biengastada) no sistema local, para as cargas da barra.
    /// Correspondem às reações que os engastes exercem sobre a barra (Martha cap. 4.4.3).
    /// </summary>
    public static double[] FixedEndForces(double length, LocalMemberLoads loads)
    {
        var f = new double[6];
        var l = length;

        // Distribuída uniforme
        f[0] += -loads.Qx * l / 2;
        f[3] += -loads.Qx * l / 2;
        f[1] += -loads.Qy * l / 2;
        f[4] += -loads.Qy * l / 2;
        f[2] += -loads.Qy * l * l / 12;
        f[5] += loads.Qy * l * l / 12;

        // Concentradas
        foreach (var (a, px, py) in loads.PointLoads)
        {
            var b = l - a;
            f[0] += -px * b / l;
            f[3] += -px * a / l;
            f[1] += -py * b * b * (3 * a + b) / (l * l * l);
            f[4] += -py * a * a * (a + 3 * b) / (l * l * l);
            f[2] += -py * a * b * b / (l * l);
            f[5] += py * a * a * b / (l * l);
        }

        return f;
    }

    /// <summary>
    /// Condensação estática dos graus de liberdade liberados (rótulas): os momentos nas extremidades
    /// liberadas passam a ser nulos e as linhas e colunas correspondentes da rigidez ficam zeradas.
    /// </summary>
    public static (double[,] K, double[] F) Condense(double[,] k, double[] f, IReadOnlyList<int> released)
    {
        if (released.Count == 0)
        {
            return (k, f);
        }

        var kept = Enumerable.Range(0, 6).Except(released).ToArray();
        var r = released.ToArray();
        var nr = r.Length;

        // Inversa de K_rr (1×1 ou 2×2)
        var krr = new double[nr, nr];
        for (var p = 0; p < nr; p++)
        {
            for (var q = 0; q < nr; q++)
            {
                krr[p, q] = k[r[p], r[q]];
            }
        }

        var inv = Invert(krr);

        var kc = new double[6, 6];
        var fc = new double[6];
        foreach (var i in kept)
        {
            var fi = f[i];
            for (var p = 0; p < nr; p++)
            {
                for (var q = 0; q < nr; q++)
                {
                    fi -= k[i, r[p]] * inv[p, q] * f[r[q]];
                }
            }

            fc[i] = fi;

            foreach (var j in kept)
            {
                var kij = k[i, j];
                for (var p = 0; p < nr; p++)
                {
                    for (var q = 0; q < nr; q++)
                    {
                        kij -= k[i, r[p]] * inv[p, q] * k[r[q], j];
                    }
                }

                kc[i, j] = kij;
            }
        }

        return (kc, fc);
    }

    /// <summary>Matriz de rotação T (global → local) de 6×6.</summary>
    public static double[,] Rotation(double c, double s) => new double[6, 6]
    {
        { c, s, 0, 0, 0, 0 },
        { -s, c, 0, 0, 0, 0 },
        { 0, 0, 1, 0, 0, 0 },
        { 0, 0, 0, c, s, 0 },
        { 0, 0, 0, -s, c, 0 },
        { 0, 0, 0, 0, 0, 1 },
    };

    public static double[,] TransposeMultiply(double[,] t, double[,] k)
    {
        // Tᵀ·K·T
        var tmp = new double[6, 6];
        for (var i = 0; i < 6; i++)
        {
            for (var j = 0; j < 6; j++)
            {
                var s = 0.0;
                for (var p = 0; p < 6; p++)
                {
                    s += k[i, p] * t[p, j];
                }

                tmp[i, j] = s;
            }
        }

        var g = new double[6, 6];
        for (var i = 0; i < 6; i++)
        {
            for (var j = 0; j < 6; j++)
            {
                var s = 0.0;
                for (var p = 0; p < 6; p++)
                {
                    s += t[p, i] * tmp[p, j];
                }

                g[i, j] = s;
            }
        }

        return g;
    }

    public static double[] Multiply(double[,] a, double[] x)
    {
        var y = new double[6];
        for (var i = 0; i < 6; i++)
        {
            var s = 0.0;
            for (var j = 0; j < 6; j++)
            {
                s += a[i, j] * x[j];
            }

            y[i] = s;
        }

        return y;
    }

    public static double[] TransposeMultiply(double[,] a, double[] x)
    {
        var y = new double[6];
        for (var i = 0; i < 6; i++)
        {
            var s = 0.0;
            for (var j = 0; j < 6; j++)
            {
                s += a[j, i] * x[j];
            }

            y[i] = s;
        }

        return y;
    }

    private static double[,] Invert(double[,] m)
    {
        var n = m.GetLength(0);
        if (n == 1)
        {
            return new[,] { { 1.0 / m[0, 0] } };
        }

        var det = m[0, 0] * m[1, 1] - m[0, 1] * m[1, 0];
        return new[,]
        {
            { m[1, 1] / det, -m[0, 1] / det },
            { -m[1, 0] / det, m[0, 0] / det },
        };
    }
}
