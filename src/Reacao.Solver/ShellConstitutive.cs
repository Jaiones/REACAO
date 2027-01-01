using Reacao.Core.Model;

namespace Reacao.Solver;

/// <summary>
/// Relação constitutiva de um elemento de casca nos seus eixos locais: rigidezes reduzidas do estado plano de tensões
/// Q (3 × 3, com distorção de engenharia), módulos de cortante transversal G (2 × 2) e dilatações térmicas
/// [αx, αy, αxy]. Material isotrópico (E, ν) ou ortotrópico com as direções principais giradas de um ângulo em torno
/// da normal (Timoshenko e Woinowsky-Krieger, Theory of Plates and Shells, 2ª ed., art. 85; transformação de eixos
/// em Jones, Mechanics of Composite Materials, 2ª ed., seção 2.6).
/// </summary>
internal sealed class ShellConstitutive
{
    private ShellConstitutive(double[,] q, double[,] g, double[] alpha)
    {
        Q = q;
        G = g;
        Alpha = alpha;
    }

    public double[,] Q { get; }
    public double[,] G { get; }
    public double[] Alpha { get; }

    /// <summary>Verdadeiro quando há alguma dilatação térmica.</summary>
    public bool HasThermalExpansion => Alpha[0] != 0 || Alpha[1] != 0 || Alpha[2] != 0;

    // Ângulo (radianos) da direção dos fatores de torção e de nervurada, do eixo x local em torno de z; 0 nos eixos do elemento (e
    // a 90°, em que as duas direções da nervurada trocam de lugar sem mudar a rigidez).
    private double _ribAngle;

    public static ShellConstitutive For(ShellElement shell)
    {
        var result = Of(shell);
        if (shell.Modifiers is { Direction: { } direction } && shell.LocalAxes() is var (x, y, _, _))
        {
            var angle = Math.Atan2(Vector3.Dot(direction, y), Vector3.Dot(direction, x));
            result._ribAngle = shell.Orthotropy is null && Math.Abs(Math.Sin(2 * angle)) < 1e-6 ? 0 : angle;
        }

        return result;
    }

    private static ShellConstitutive Of(ShellElement shell)
    {
        var alpha = shell.Material.ThermalExpansion;
        if (shell.Orthotropy is not { } o)
        {
            var e = shell.Material.ElasticModulus;
            var nu = shell.PoissonRatio;
            var g = shell.Material.ShearModulus;
            var c = e / (1 - nu * nu);
            return new ShellConstitutive(
                new[,] { { c, c * nu, 0 }, { c * nu, c, 0 }, { 0, 0, c * (1 - nu) / 2 } },
                new[,] { { g, 0 }, { 0, g } },
                new[] { alpha, alpha, 0.0 });
        }

        var denominator = 1 - o.Nu12 * o.Nu12 * o.E2 / o.E1;
        double q11 = o.E1 / denominator, q12 = o.Nu12 * o.E2 / denominator, q22 = o.E2 / denominator, q66 = o.G12;
        var a1 = o.ThermalExpansion1 ?? alpha;
        var a2 = o.ThermalExpansion2 ?? alpha;
        var angle = shell.MaterialAngle();
        if (angle == 0)
        {
            return new ShellConstitutive(
                new[,] { { q11, q12, 0 }, { q12, q22, 0 }, { 0, 0, q66 } },
                new[,] { { o.G13, 0 }, { 0, o.G23 } },
                new[] { a1, a2, 0.0 });
        }

        var cs = Math.Cos(angle);
        var sn = Math.Sin(angle);
        double c2 = cs * cs, s2 = sn * sn, c4 = c2 * c2, s4 = s2 * s2;
        var b11 = q11 * c4 + 2 * (q12 + 2 * q66) * s2 * c2 + q22 * s4;
        var b12 = (q11 + q22 - 4 * q66) * s2 * c2 + q12 * (s4 + c4);
        var b22 = q11 * s4 + 2 * (q12 + 2 * q66) * s2 * c2 + q22 * c4;
        var b16 = (q11 - q12 - 2 * q66) * sn * cs * c2 + (q12 - q22 + 2 * q66) * sn * s2 * cs;
        var b26 = (q11 - q12 - 2 * q66) * sn * s2 * cs + (q12 - q22 + 2 * q66) * sn * cs * c2;
        var b66 = (q11 + q22 - 2 * q12 - 2 * q66) * s2 * c2 + q66 * (s4 + c4);
        return new ShellConstitutive(
            new[,] { { b11, b12, b16 }, { b12, b22, b26 }, { b16, b26, b66 } },
            new[,]
            {
                { o.G13 * c2 + o.G23 * s2, (o.G13 - o.G23) * sn * cs },
                { (o.G13 - o.G23) * sn * cs, o.G13 * s2 + o.G23 * c2 },
            },
            new[] { a1 * c2 + a2 * s2, a1 * s2 + a2 * c2, 2 * (a1 - a2) * sn * cs });
    }

    /// <summary>Q·v para um vetor de três componentes.</summary>
    public double[] Stress(double[] strain) => Multiply(Q, strain);

    private static double[] Multiply(double[,] q, double[] strain) => new[]
    {
        q[0, 0] * strain[0] + q[0, 1] * strain[1] + q[0, 2] * strain[2],
        q[1, 0] * strain[0] + q[1, 1] * strain[1] + q[1, 2] * strain[2],
        q[2, 0] * strain[0] + q[2, 1] * strain[1] + q[2, 2] * strain[2],
    };

    /// <summary>Rigidez de flexão: Q·t³/12·<paramref name="bending"/>, com os fatores de torção e de nervurada de <paramref name="modifiers"/>.</summary>
    public double[,] Bending(double bending, ShellModifiers modifiers) => Scale(BendingQ(modifiers), bending);

    // A última matriz com fatores, pedida a cada ponto de Gauss em cada combinação (nervurada girada: cópia e dois giros).
    // Registro (não tupla): trocar a referência é atômico entre as combinações que rodam em paralelo.
    private sealed record Kept(ShellModifiers Modifiers, double[,] Q);

    private Kept? _bending;

    private double[,] BendingQ(ShellModifiers modifiers)
    {
        if (modifiers.Twist == 1 && !modifiers.Ribbed)
            return Q;
        if (_bending is { } kept && ReferenceEquals(kept.Modifiers, modifiers))
            return kept.Q;
        var q = WithModifiers(modifiers);
        _bending = new Kept(modifiers, q);
        return q;
    }

    private double[,] WithModifiers(ShellModifiers modifiers)
    {
        // Os fatores valem nos eixos das nervuras (ou das barras), e não nos do elemento: gira, aplica e volta.
        var d = _ribAngle == 0 ? (double[,])Q.Clone() : Rotated(Q, -_ribAngle);
        if (modifiers.Ribbed)
        {
            // Sem o termo cruzado, cada direção fica com o E dela (Q11 − Q12²/Q22).
            var (q11, q12, q22) = (d[0, 0], d[0, 1], d[1, 1]);
            (d[0, 0], d[1, 1]) = (q11 - q12 * q12 / q22, q22 - q12 * q12 / q11);
            d[0, 1] = d[1, 0] = 0;
        }

        d[2, 2] *= modifiers.Twist;
        return _ribAngle == 0 ? d : Rotated(d, _ribAngle);
    }

    // Rigidez 3 × 3 vista de eixos em que a direção 1 dela está a angle (Jones, seção 2.6): Tᵀ·Q·T, com T de deformações de engenharia.
    private static double[,] Rotated(double[,] q, double angle)
    {
        var (c, s) = (Math.Cos(angle), Math.Sin(angle));
        var t = new[,] { { c * c, s * s, s * c }, { s * s, c * c, -s * c }, { -2 * s * c, 2 * s * c, c * c - s * s } };
        var r = new double[3, 3];
        for (var i = 0; i < 3; i++)
            for (var j = 0; j < 3; j++)
                for (var k = 0; k < 3; k++)
                    for (var l = 0; l < 3; l++)
                        r[i, j] += t[k, i] * q[k, l] * t[l, j];
        return r;
    }

    /// <summary>Momentos por unidade de curvatura com a mesma matriz de <see cref="Bending"/>.</summary>
    public double[] Moment(double[] curvature, ShellModifiers modifiers) => Multiply(BendingQ(modifiers), curvature);

    public static double[,] Scale(double[,] m, double factor)
    {
        var r = (double[,])m.Clone();
        for (var i = 0; i < r.GetLength(0); i++)
        {
            for (var j = 0; j < r.GetLength(1); j++)
            {
                r[i, j] *= factor;
            }
        }

        return r;
    }
}
