using Reacao.Core.Model;
using Reacao.Core.Validation;

namespace Reacao.Solver;

/// <summary>Rigidezes da barra usadas pelo elemento. Zero em <c>GAy</c>/<c>GAz</c> significa sem deformação por cortante.</summary>
internal readonly record struct MemberStiffness(
    double L, double EA, double EIy, double EIz, double GJ, double GAy, double GAz);

/// <summary>
/// Matrizes da barra de pórtico espacial no sistema local.
/// Ordem dos graus de liberdade locais: [u, v, w, θx, θy, θz] na extremidade inicial e depois na final.
/// <list type="bullet">
/// <item>Rigidez 12×12: Logan, A First Course in the Finite Element Method, 4ª ed., eq. 5.5.3.</item>
/// <item>Deformação por cortante (Timoshenko): Logan, eq. 4.1.15o, com φ = 12EI/(G·As·L²).</item>
/// <item>Engastamento perfeito: Princípio das Forças Virtuais (Martha, cap. 4), integrado na barra em balanço.</item>
/// <item>Liberações e ligações semirrígidas: condensação estática (Martha, cap. 7; Logan, seção 4.6).</item>
/// </list>
/// Esforços de extremidade positivos no sentido dos eixos locais (mão direita), atuando na barra.
/// </summary>
internal static class MemberMatrices
{
    public const int Size = 12;

    // Pontos e pesos de Gauss-Legendre de 3 pontos em [−1, 1]: exatos até polinômios de grau 5.
    private static readonly double[] GaussPoints = { -Math.Sqrt(0.6), 0.0, Math.Sqrt(0.6) };
    private static readonly double[] GaussWeights = { 5.0 / 9, 8.0 / 9, 5.0 / 9 };

    public static MemberStiffness Stiffness(Member m)
    {
        var e = m.Material.ElasticModulus;
        var g = m.Material.ShearModulus;
        var s = m.Section;
        var l = m.Length;
        var frame = m.Behavior == MemberBehavior.Frame;

        // Planos de flexão totalmente liberados são condensados depois: a inércia não influencia o resultado,
        // e um valor positivo evita a divisão por zero na condensação.
        var iy = s.InertiaY > 0 ? s.InertiaY : 1.0;
        var iz = s.InertiaZ > 0 ? s.InertiaZ : 1.0;

        // Sem torção: treliça, ou torção liberada numa ponta (o momento de torção é constante ao longo da barra,
        // então liberar uma ponta zera a rigidez à torção inteira).
        var torsionFree = !frame || m.ConnectionAtStart.Mx == 0 || m.ConnectionAtEnd.Mx == 0;
        var gj = torsionFree ? 0.0 : g * s.TorsionConstant * WarpingFactor(m, l);

        var gay = frame && g > 0 ? g * s.ShearAreaY : 0.0;
        var gaz = frame && g > 0 ? g * s.ShearAreaZ : 0.0;

        return new MemberStiffness(l, e * s.Area, e * iy, e * iz, gj, gay, gaz);
    }

    /// <summary>
    /// Fator que multiplica G·J/L quando o empenamento está impedido nas extremidades (torção não uniforme de Vlasov,
    /// torque constante na barra). Com λ = √(GJ/ECw):
    /// duas pontas impedidas: 1 / (1 − tanh(λL/2)/(λL/2)); uma ponta: 1 / (1 − tanh(λL)/(λL)).
    /// </summary>
    internal static double WarpingFactor(Member m, double length)
    {
        var cw = m.Section.WarpingConstant;
        var gj = m.Material.ShearModulus * m.Section.TorsionConstant;
        if (m.WarpingRestraint == WarpingRestraint.None || cw <= 0 || gj <= 0)
        {
            return 1.0;
        }

        var lambda = Math.Sqrt(gj / (m.Material.ElasticModulus * cw));
        var a = m.WarpingRestraint == WarpingRestraint.Both ? lambda * length / 2 : lambda * length;

        // 1 − tanh(a)/a perde precisão para a pequeno: usa a série a²/3 − 2a⁴/15 + 17a⁶/315.
        var reduction = a < 1e-2
            ? a * a / 3 - 2 * Math.Pow(a, 4) / 15 + 17 * Math.Pow(a, 6) / 315
            : 1 - Math.Tanh(a) / a;
        return 1 / reduction;
    }

    /// <summary>Matriz de rigidez local 12×12, sem liberações.</summary>
    public static double[,] LocalStiffness(MemberStiffness p)
    {
        var l = p.L;
        var k = new double[Size, Size];

        void Sym(int i, int j, double v)
        {
            k[i, j] = v;
            k[j, i] = v;
        }

        // Axial
        var ea = p.EA / l;
        Sym(0, 0, ea);
        Sym(6, 6, ea);
        Sym(0, 6, -ea);

        // Torção
        var t = p.GJ / l;
        Sym(3, 3, t);
        Sym(9, 9, t);
        Sym(3, 9, -t);

        // Flexão no plano x–y (v, θz): inércia Iz, cortante em y
        var phi = p.GAy > 0 ? 12 * p.EIz / (p.GAy * l * l) : 0.0;
        var a = 12 * p.EIz / ((1 + phi) * l * l * l);
        var b = 6 * p.EIz / ((1 + phi) * l * l);
        var c = (4 + phi) * p.EIz / ((1 + phi) * l);
        var d = (2 - phi) * p.EIz / ((1 + phi) * l);
        Sym(1, 1, a);
        Sym(1, 5, b);
        Sym(1, 7, -a);
        Sym(1, 11, b);
        Sym(5, 5, c);
        Sym(5, 7, -b);
        Sym(5, 11, d);
        Sym(7, 7, a);
        Sym(7, 11, -b);
        Sym(11, 11, c);

        // Flexão no plano x–z (w, θy): inércia Iy, cortante em z.
        // θy positivo gira z para x, daí a troca de sinal dos termos 6EI/L².
        phi = p.GAz > 0 ? 12 * p.EIy / (p.GAz * l * l) : 0.0;
        a = 12 * p.EIy / ((1 + phi) * l * l * l);
        b = 6 * p.EIy / ((1 + phi) * l * l);
        c = (4 + phi) * p.EIy / ((1 + phi) * l);
        d = (2 - phi) * p.EIy / ((1 + phi) * l);
        Sym(2, 2, a);
        Sym(2, 4, -b);
        Sym(2, 8, -a);
        Sym(2, 10, -b);
        Sym(4, 4, c);
        Sym(4, 8, b);
        Sym(4, 10, d);
        Sym(8, 8, a);
        Sym(8, 10, b);
        Sym(10, 10, c);

        return k;
    }

    /// <summary>
    /// Esforços de engastamento perfeito (barra biengastada) no sistema local, para qualquer conjunto de cargas.
    /// <para>
    /// Método: a barra é solta na extremidade final (balanço engastado em I). Os deslocamentos da ponta livre
    /// vêm do Princípio das Forças Virtuais, com as parcelas axial, de cortante, de torção e de flexão,
    /// integradas por Gauss em cada trecho entre mudanças de carga (exato: os integrandos são polinômios de
    /// grau ≤ 5). As forças que anulam esses deslocamentos saem da própria matriz de rigidez da barra.
    /// </para>
    /// </summary>
    public static double[] FixedEndForces(MemberStiffness p, double[,] k, LocalLoadSet loads)
    {
        var f = new double[Size];
        if (loads.IsEmpty)
        {
            return f;
        }

        var l = p.L;

        // Reações do balanço em I: equilibram a resultante das cargas, com momentos em relação a I.
        var total = loads.Before(l, inclusive: true); // momentos em relação à seção em x = L
        var r0 = new[]
        {
            -total[0], -total[1], -total[2],
            -total[3],
            -(total[4] - l * total[2]),
            -(total[5] + l * total[1]),
        };

        // Esforços na seção x do balanço (ação da parte à direita sobre a parte à esquerda), vetor local.
        double[] Section(double x)
        {
            var b = loads.Before(x);
            return new[]
            {
                -(r0[0] + b[0]),
                -(r0[1] + b[1]),
                -(r0[2] + b[2]),
                -(r0[3] + b[3]),
                -(r0[4] + x * r0[2] + b[4]),
                -(r0[5] - x * r0[1] + b[5]),
            };
        }

        var cuts = loads.Breakpoints.Append(0.0).Append(l)
            .Where(x => x >= 0 && x <= l)
            .Distinct()
            .OrderBy(x => x)
            .ToArray();

        var tip = new double[6];
        for (var c = 0; c < cuts.Length - 1; c++)
        {
            var half = (cuts[c + 1] - cuts[c]) / 2;
            if (half <= 0)
            {
                continue;
            }

            var mid = (cuts[c + 1] + cuts[c]) / 2;
            for (var gp = 0; gp < GaussPoints.Length; gp++)
            {
                var x = mid + half * GaussPoints[gp];
                var w = half * GaussWeights[gp];
                var s = Section(x);
                var arm = l - x;

                // Esforços virtuais de cada carga unitária na ponta: Fy gera mz = (L − x); Fz gera my = −(L − x).
                tip[0] += w * s[0] / p.EA;
                tip[1] += w * s[5] * arm / p.EIz;
                tip[2] += w * -s[4] * arm / p.EIy;
                tip[4] += w * s[4] / p.EIy;
                tip[5] += w * s[5] / p.EIz;
                if (p.GJ > 0)
                {
                    tip[3] += w * s[3] / p.GJ;
                }

                if (p.GAy > 0)
                {
                    tip[1] += w * s[1] / p.GAy;
                }

                if (p.GAz > 0)
                {
                    tip[2] += w * s[2] / p.GAz;
                }
            }
        }

        // Deformações impostas (temperatura, falta de ajuste): a barra em balanço se deforma livre, sem esforços.
        // v″ e w″ constantes dão flecha κ·L²/2 e inclinação κ·L na ponta; θz = v′ e θy = −w′.
        tip[0] += loads.Elongation;
        tip[1] += loads.FreeCurvatureXY * l * l / 2;
        tip[5] += loads.FreeCurvatureXY * l;
        tip[2] += loads.FreeCurvatureXZ * l * l / 2;
        tip[4] -= loads.FreeCurvatureXZ * l;

        // Fecha a ponta: forças em J = −K_JJ·d; em I somam-se às reações do balanço: R0 − K_IJ·d.
        for (var i = 0; i < 6; i++)
        {
            var fi = r0[i];
            var fj = 0.0;
            for (var j = 0; j < 6; j++)
            {
                fi -= k[i, 6 + j] * tip[j];
                fj -= k[6 + i, 6 + j] * tip[j];
            }

            f[i] = fi;
            f[6 + i] = fj;
        }

        return f;
    }

    /// <summary>
    /// Aplica as ligações das extremidades (liberações e ligações semirrígidas). Cada grau de liberdade com
    /// rigidez finita ganha um grau interno ligado ao nó por uma mola de comprimento nulo; os graus internos
    /// são eliminados por condensação estática. Rigidez zero recai na rótula clássica.
    /// </summary>
    /// <returns>
    /// A rigidez e o engastamento perfeito referidos aos nós, e a recuperação dos deslocamentos das extremidades
    /// da barra (lado da barra em cada ligação): d_barra = R·d_nó + r0. Sem ligações, R é nulo (identidade).
    /// </returns>
    public static (double[,] K, double[] F, double[,]? R, double[]? R0) ApplyConnections(
        Member m, double gj, double[,] k, double[] f)
    {
        var truss = m.Behavior == MemberBehavior.Truss;
        var ends = new[] { m.ConnectionAtStart.Stiffnesses, m.ConnectionAtEnd.Stiffnesses };
        var sprung = new List<(int Dof, double Stiffness)>();
        for (var end = 0; end < 2; end++)
        {
            for (var c = 0; c < 6; c++)
            {
                var stiffness = ends[end][c];
                if (truss && c >= 4)
                {
                    stiffness = 0.0; // treliça: flexão liberada nas duas pontas
                }

                // Barra sem rigidez à torção: não há o que ligar nem condensar nesse grau de liberdade.
                if (c == 3 && gj <= 0)
                {
                    continue;
                }

                if (!double.IsPositiveInfinity(stiffness))
                {
                    sprung.Add((6 * end + c, stiffness));
                }
            }
        }

        if (sprung.Count == 0)
        {
            return (k, f, null, null);
        }

        var n = Size + sprung.Count;
        var map = Enumerable.Range(0, Size).ToArray();
        for (var j = 0; j < sprung.Count; j++)
        {
            map[sprung[j].Dof] = Size + j;
        }

        var ke = new double[n, n];
        var fe = new double[n];
        for (var i = 0; i < Size; i++)
        {
            fe[map[i]] = f[i];
            for (var j = 0; j < Size; j++)
            {
                ke[map[i], map[j]] = k[i, j];
            }
        }

        for (var j = 0; j < sprung.Count; j++)
        {
            var (dof, stiffness) = sprung[j];
            var inner = Size + j;
            ke[dof, dof] += stiffness;
            ke[inner, inner] += stiffness;
            ke[dof, inner] -= stiffness;
            ke[inner, dof] -= stiffness;
        }

        // Resolve K_ii · X = [K_in | f_i] (i = graus internos, n = graus dos nós).
        var ni = sprung.Count;
        var a = new double[ni, ni];
        var rhs = new double[ni, Size + 1];
        var scale = 0.0;
        for (var p = 0; p < ni; p++)
        {
            for (var q = 0; q < ni; q++)
            {
                a[p, q] = ke[Size + p, Size + q];
            }

            for (var j = 0; j < Size; j++)
            {
                rhs[p, j] = ke[Size + p, j];
            }

            rhs[p, Size] = fe[Size + p];
            scale = Math.Max(scale, Math.Abs(a[p, p]));
        }

        if (!SolveInPlace(a, rhs, 1e-12 * scale))
        {
            throw new InvalidModelException(new[]
            {
                new ModelIssue(IssueSeverity.Error, "LIBERACOES_INSTAVEIS",
                    $"As liberações da barra {m.Id} deixam a própria barra solta (mecanismo interno). Reveja as ligações das extremidades."),
            });
        }

        var kc = new double[Size, Size];
        var fc = new double[Size];
        for (var i = 0; i < Size; i++)
        {
            var fi = fe[i];
            for (var p = 0; p < ni; p++)
            {
                fi -= ke[i, Size + p] * rhs[p, Size];
            }

            fc[i] = fi;
            for (var j = 0; j < Size; j++)
            {
                var kij = ke[i, j];
                for (var p = 0; p < ni; p++)
                {
                    kij -= ke[i, Size + p] * rhs[p, j];
                }

                kc[i, j] = kij;
            }
        }

        // K_ii·x_i + K_in·d_nó + f_i = 0  →  x_i = −X_K·d_nó − X_f
        var recover = new double[Size, Size];
        var recover0 = new double[Size];
        for (var i = 0; i < Size; i++)
        {
            recover[i, i] = 1.0;
        }

        for (var p = 0; p < ni; p++)
        {
            var dof = sprung[p].Dof;
            recover0[dof] = -rhs[p, Size];
            for (var j = 0; j < Size; j++)
            {
                recover[dof, j] = -rhs[p, j];
            }
        }

        return (kc, fc, recover, recover0);
    }

    /// <summary>
    /// Matriz 12×12 que leva os deslocamentos dos nós (globais) aos deslocamentos das extremidades da barra
    /// (locais): B = T·H. T tem quatro blocos 3×3 de cossenos diretores; H é a transformação de corpo rígido
    /// dos trechos rígidos, u_extremidade = u_nó + θ_nó × offset.
    /// </summary>
    public static double[,] NodeToLocal(Member m)
    {
        var axes = m.LocalAxes();
        var h = new double[Size, Size];
        for (var i = 0; i < Size; i++)
        {
            h[i, i] = 1.0;
        }

        void Offset(int at, Vector3 o)
        {
            // θ × o = −[o]× θ
            h[at, at + 4] = o.Z;
            h[at, at + 5] = -o.Y;
            h[at + 1, at + 3] = -o.Z;
            h[at + 1, at + 5] = o.X;
            h[at + 2, at + 3] = o.Y;
            h[at + 2, at + 4] = -o.X;
        }

        Offset(0, m.OffsetAtStart);
        Offset(6, m.OffsetAtEnd);

        var b = new double[Size, Size];
        for (var block = 0; block < 4; block++)
        {
            for (var i = 0; i < 3; i++)
            {
                for (var j = 0; j < Size; j++)
                {
                    var s = 0.0;
                    for (var c = 0; c < 3; c++)
                    {
                        s += axes[i, c] * h[3 * block + c, j];
                    }

                    b[3 * block + i, j] = s;
                }
            }
        }

        return b;
    }

    /// <summary>Bᵀ·K·B.</summary>
    public static double[,] ToGlobal(double[,] b, double[,] k)
    {
        var tmp = new double[Size, Size];
        for (var i = 0; i < Size; i++)
        {
            for (var j = 0; j < Size; j++)
            {
                var s = 0.0;
                for (var p = 0; p < Size; p++)
                {
                    s += k[i, p] * b[p, j];
                }

                tmp[i, j] = s;
            }
        }

        var g = new double[Size, Size];
        for (var i = 0; i < Size; i++)
        {
            for (var j = 0; j < Size; j++)
            {
                var s = 0.0;
                for (var p = 0; p < Size; p++)
                {
                    s += b[p, i] * tmp[p, j];
                }

                g[i, j] = s;
            }
        }

        return g;
    }

    public static double[] Multiply(double[,] a, double[] x)
    {
        var y = new double[Size];
        for (var i = 0; i < Size; i++)
        {
            var s = 0.0;
            for (var j = 0; j < Size; j++)
            {
                s += a[i, j] * x[j];
            }

            y[i] = s;
        }

        return y;
    }

    public static double[] TransposeMultiply(double[,] a, double[] x)
    {
        var y = new double[Size];
        for (var i = 0; i < Size; i++)
        {
            var s = 0.0;
            for (var j = 0; j < Size; j++)
            {
                s += a[j, i] * x[j];
            }

            y[i] = s;
        }

        return y;
    }

    /// <summary>Eliminação de Gauss com pivoteamento parcial. Devolve falso se a matriz é singular.</summary>
    private static bool SolveInPlace(double[,] a, double[,] rhs, double tolerance)
    {
        var n = a.GetLength(0);
        var cols = rhs.GetLength(1);
        for (var c = 0; c < n; c++)
        {
            var pivot = c;
            for (var i = c + 1; i < n; i++)
            {
                if (Math.Abs(a[i, c]) > Math.Abs(a[pivot, c]))
                {
                    pivot = i;
                }
            }

            if (Math.Abs(a[pivot, c]) <= tolerance)
            {
                return false;
            }

            if (pivot != c)
            {
                for (var j = 0; j < n; j++)
                {
                    (a[c, j], a[pivot, j]) = (a[pivot, j], a[c, j]);
                }

                for (var j = 0; j < cols; j++)
                {
                    (rhs[c, j], rhs[pivot, j]) = (rhs[pivot, j], rhs[c, j]);
                }
            }

            var d = a[c, c];
            for (var i = c + 1; i < n; i++)
            {
                var factor = a[i, c] / d;
                if (factor == 0)
                {
                    continue;
                }

                for (var j = c; j < n; j++)
                {
                    a[i, j] -= factor * a[c, j];
                }

                for (var j = 0; j < cols; j++)
                {
                    rhs[i, j] -= factor * rhs[c, j];
                }
            }
        }

        for (var i = n - 1; i >= 0; i--)
        {
            for (var j = 0; j < cols; j++)
            {
                var s = rhs[i, j];
                for (var p = i + 1; p < n; p++)
                {
                    s -= a[i, p] * rhs[p, j];
                }

                rhs[i, j] = s / a[i, i];
            }
        }

        return true;
    }
}
