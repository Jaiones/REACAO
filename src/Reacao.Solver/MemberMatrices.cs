using System.Runtime.InteropServices;
using Reacao.Core.Model;
using Reacao.Core.Validation;

namespace Reacao.Solver;

/// <summary>
/// Rigidezes da barra usadas pelo elemento: EA, EIy, EIz, GJ, GAy e GAz (zero em GAy/GAz = sem deformação por
/// cortante). Na barra de seção variável, as rigidezes mudam ao longo do eixo (ver <see cref="At"/>).
/// </summary>
internal sealed class MemberStiffness
{
    private readonly double[] _start;

    // Barra de seção variável: posições e rigidezes das seções dadas, do início ao fim (nulo = prismática).
    private readonly double[]? _x;
    private readonly double[][]? _r;
    private readonly int _exponent;

    public MemberStiffness(double length, double[] start, double[]? end = null, int inertiaExponent = 1)
        : this(length, start, end is null ? null : new[] { (0.0, start), (length, end) }, inertiaExponent)
    {
    }

    /// <summary>Barra com as rigidezes dadas em várias seções (a primeira em 0 e a última em L).</summary>
    public MemberStiffness(double length, double[] start, IReadOnlyList<(double X, double[] Rigidities)>? stations, int inertiaExponent)
    {
        L = length;
        _start = start;
        _x = stations?.Select(s => s.X).ToArray();
        _r = stations?.Select(s => s.Rigidities).ToArray();
        _exponent = inertiaExponent;
    }

    public double L { get; }

    /// <summary>
    /// Barra prismática com o empenamento impedido numa ponta ou nas duas: λL (λ = √(GJ/ECw)) e as pontas impedidas. O
    /// torque no vão se divide entre as pontas pela solução de Vlasov (<see cref="MemberMatrices.WarpingShare"/>).
    /// </summary>
    public (double LambdaL, WarpingRestraint Restraint)? Warping { get; init; }

    public bool IsPrismatic => _x is null;

    /// <summary>Posições das seções intermediárias, onde a lei de variação muda: a integração para nelas.</summary>
    public IEnumerable<double> Breaks => _x is null ? [] : _x[1..^1];

    public double EA => _start[0];

    public double EIy => _start[1];

    public double EIz => _start[2];

    public double GJ => _start[3];

    public double GAy => _start[4];

    public double GAz => _start[5];

    /// <summary>
    /// E·Iyz (produto de inércia nos eixos locais) da barra prismática de cantoneira ou Z; zero nas demais. Não zero, a
    /// rigidez à flexão é montada nos eixos principais e girada para os locais (<see cref="MemberMatrices.LocalStiffness"/>).
    /// </summary>
    public double EIyz { get; init; }

    /// <summary>A mesma barra sem o produto de inércia (flexão desacoplada nos eixos locais).</summary>
    public MemberStiffness Uncoupled() => EIyz == 0 ? this : new(L, _start) { Warping = Warping };

    /// <summary>A mesma seção (prismática) com outro comprimento.</summary>
    public MemberStiffness ForLength(double length) => new(length, _start);

    /// <summary>
    /// Rigidezes [EA, EIy, EIz, GJ, GAy, GAz] na seção x. Entre duas seções dadas, EA, GJ e GA variam linearmente;
    /// em EI, a raiz de ordem n varia linearmente: I(t) = [I1^(1/n)·(1 − t) + I2^(1/n)·t]^n, com t a fração do trecho.
    /// </summary>
    public double[] At(double x)
    {
        if (_x is null || _r is null)
        {
            return _start;
        }

        var i = 0;
        while (i < _x.Length - 2 && x > _x[i + 1])
        {
            i++;
        }

        double[] a = _r[i], b = _r[i + 1];
        var t = (x - _x[i]) / (_x[i + 1] - _x[i]);
        double Linear(int k) => a[k] + (b[k] - a[k]) * t;
        double Root(int k) => Math.Pow(
            Math.Pow(a[k], 1.0 / _exponent) * (1 - t) + Math.Pow(b[k], 1.0 / _exponent) * t, _exponent);
        return new[] { Linear(0), Root(1), Root(2), Linear(3), Linear(4), Linear(5) };
    }
}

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

    // Gauss-Legendre de 5 pontos, para integrandos não polinomiais (seção variável).
    private static readonly double[] Gauss5Points =
    {
        -0.906179845938664, -0.538469310105683, 0.0, 0.538469310105683, 0.906179845938664,
    };

    private static readonly double[] Gauss5Weights =
    {
        0.236926885056189, 0.478628670499366, 0.568888888888889, 0.478628670499366, 0.236926885056189,
    };

    public static MemberStiffness Stiffness(Member m)
    {
        var e = m.Material.ElasticModulus;
        var g = m.Material.ShearModulus;
        var l = m.Length;
        var frame = m.Behavior == MemberBehavior.Frame;

        // Sem torção: treliça, ou torção liberada numa ponta (o momento de torção é constante ao longo da barra,
        // então liberar uma ponta zera a rigidez à torção inteira).
        var torsionFree = !frame || m.ConnectionAtStart.Mx == 0 || m.ConnectionAtEnd.Mx == 0;

        double[] Rigidities(Section s, double torsionFactor)
        {
            // Planos de flexão totalmente liberados são condensados depois: a inércia não influencia o resultado,
            // e um valor positivo evita a divisão por zero na condensação.
            var iy = s.InertiaY > 0 ? s.InertiaY : 1.0;
            var iz = s.InertiaZ > 0 ? s.InertiaZ : 1.0;
            var f = m.Modifiers ?? new StiffnessModifiers();
            return new[]
            {
                f.Axial * e * s.Area,
                f.BendingY * e * iy,
                f.BendingZ * e * iz,
                torsionFree ? 0.0 : f.Torsion * g * s.TorsionConstant * torsionFactor,
                frame && g > 0 ? f.ShearY * g * s.ShearAreaY : 0.0,
                frame && g > 0 ? f.ShearZ * g * s.ShearAreaZ : 0.0,
            };
        }

        // Terça: a telha trava a mesa e a barra flete no eixo da alma, como nos eixos locais.
        var skew = frame && m.Section.ProductOfInertia != 0 && m.Design?.Role != MemberRole.Purlin && m.Section.InertiaY > 0 && m.Section.InertiaZ > 0;
        var fb = m.Modifiers ?? new StiffnessModifiers();
        return m.IsPrismatic
            ? new MemberStiffness(l, Rigidities(m.Section, WarpingFactor(m, l)))
            {
                Warping = torsionFree || WarpingFactor(m, l) == 1.0 ? null
                    : (l * Math.Sqrt(g * m.Section.TorsionConstant / (e * m.Section.WarpingConstant)), m.WarpingRestraint),
                EIyz = skew ? Math.Sqrt(fb.BendingY * fb.BendingZ) * e * m.Section.ProductOfInertia : 0,
            }
            : new MemberStiffness(
                l, Rigidities(m.Section, 1.0),
                m.SectionProfile().Select(st => (st.Position, Rigidities(st.Section, 1.0))).ToList(), (int)m.InertiaVariation);
    }

    /// <summary>
    /// Fator que multiplica G·J/L quando o empenamento está impedido nas extremidades (torção não uniforme de Vlasov,
    /// torque constante na barra). Com λ = √(GJ/ECw):
    /// duas pontas impedidas: 1 / (1 − tanh(λL/2)/(λL/2)); uma ponta: 1 / (1 − tanh(λL)/(λL)).
    /// </summary>
    internal static double WarpingFactor(Member m, double length) => Member.WarpingFactor(m, length);

    /// <summary>Matriz de rigidez local 12×12, sem liberações.</summary>
    public static double[,] LocalStiffness(MemberStiffness p)
    {
        if (!p.IsPrismatic)
        {
            return VariableSectionStiffness(p);
        }

        if (p.EIyz != 0)
        {
            return Principal(p);
        }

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
    /// Flexão nos eixos principais: com y' = y·cos α + z·sen α e z' = −y·sen α + z·cos α, tg 2α = 2·Iyz/(Iz − Iy) zera
    /// Iy'z' (flexão assimétrica: Boresi e Schmidt, Advanced Mechanics of Materials, 6ª ed., 7.1). A matriz desacoplada
    /// nos eixos principais volta aos locais por K = Rᵀ·K'·R, com R girando translações e giros de cada nó em torno de x.
    /// As áreas de cisalhamento ficam nos eixos locais (a cortante da cantoneira e do Z pesa pouco na flecha).
    /// </summary>
    private static double[,] Principal(MemberStiffness p)
    {
        var (eiy, eiz, eiyz) = (p.EIy, p.EIz, p.EIyz);
        var alpha = 0.5 * Math.Atan2(2 * eiyz, eiz - eiy);
        var (c, s) = (Math.Cos(alpha), Math.Sin(alpha));
        var principal = new[]
        {
            p.EA,
            eiy * c * c + eiz * s * s - 2 * eiyz * s * c,
            eiz * c * c + eiy * s * s + 2 * eiyz * s * c,
            p.GJ, p.GAy, p.GAz,
        };
        var kp = LocalStiffness(new MemberStiffness(p.L, principal) { Warping = p.Warping });

        // R: linhas do vetor nos eixos principais a partir do vetor local (blocos u, v, w e θx, θy, θz de cada nó).
        var r = new double[Size, Size];
        for (var b = 0; b < Size; b += 3)
        {
            r[b, b] = 1;
            (r[b + 1, b + 1], r[b + 1, b + 2]) = (c, s);
            (r[b + 2, b + 1], r[b + 2, b + 2]) = (-s, c);
        }

        var k = new double[Size, Size];
        for (var i = 0; i < Size; i++)
            for (var j = 0; j < Size; j++)
            {
                var sum = 0.0;
                for (var a = 0; a < Size; a++)
                {
                    if (r[a, i] == 0)
                        continue;
                    for (var d = 0; d < Size; d++)
                        sum += r[a, i] * kp[a, d] * r[d, j];
                }

                k[i, j] = sum;
            }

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

        // Viga biengastada prismática de Euler-Bernoulli: ∫M dx = ∫M·x dx = 0 em cada plano, com ou sem produto de
        // inércia; então os esforços de engastamento são os da flexão desacoplada, fechados com a matriz dela.
        if (p.EIyz != 0)
        {
            p = p.Uncoupled();
            k = LocalStiffness(p);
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

        // Esforços na seção x do balanço (ação da parte à direita sobre a parte à esquerda), vetor local. O mesmo vetor
        // serve a todas as seções: o vento repartido pelos panos dá centenas delas por barra.
        var s = new double[6];
        void Section(double x)
        {
            Array.Clear(s);
            loads.Before(x, s);
            s[0] = -(r0[0] + s[0]);
            s[1] = -(r0[1] + s[1]);
            s[2] = -(r0[2] + s[2]);
            s[3] = -(r0[3] + s[3]);
            s[4] = -(r0[4] + x * r0[2] + s[4]);
            s[5] = -(r0[5] - x * r0[1] + s[5]);
        }

        var cuts = loads.Breakpoints.Concat(p.Breaks).Append(0.0).Append(l)
            .Where(x => x >= 0 && x <= l)
            .Distinct()
            .OrderBy(x => x)
            .ToArray();

        var tip = new double[6];
        for (var c = 0; c < cuts.Length - 1; c++)
        {
            Integrate(cuts[c], cuts[c + 1], p.IsPrismatic, (x, w) =>
            {
                Section(x);
                var r = p.At(x);
                var arm = l - x;

                // Esforços virtuais de cada carga unitária na ponta: Fy gera mz = (L − x); Fz gera my = −(L − x).
                tip[0] += w * s[0] / r[0];
                tip[1] += w * s[5] * arm / r[2];
                tip[2] += w * -s[4] * arm / r[1];
                tip[4] += w * s[4] / r[1];
                tip[5] += w * s[5] / r[2];
                if (r[3] > 0)
                {
                    tip[3] += w * s[3] / r[3];
                }

                if (r[4] > 0)
                {
                    tip[1] += w * s[1] / r[4];
                }

                if (r[5] > 0)
                {
                    tip[2] += w * s[2] / r[5];
                }
            });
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

        // Empenamento impedido: o fator de Vlasov da rigidez vale para torque constante; o torque no vão se divide entre as
        // pontas pela torção não uniforme, e não pela distância, como na de Saint-Venant.
        if (p.Warping is { } w && loads.Torsion(a => 1.0) is var applied && applied != 0)
        {
            var start = loads.Torsion(a => WarpingShare(w.LambdaL, w.Restraint, a / l));
            f[3] = -start;
            f[9] = -(applied - start);
        }

        return f;
    }

    /// <summary>
    /// Parte de um torque aplicado a α·L que vai à ponta inicial da barra com o giro de torção preso nas duas pontas e o
    /// empenamento impedido onde <paramref name="restraint"/> diz (torção não uniforme de Vlasov: E·Cw·φ⁗ − G·J·φ″ = m).
    /// Em cada lado do torque, φ = A + B·ξ + C·e^(−kξ) + D·e^(k(ξ−1)), com ξ = x/L e k = λL; o torque interno é G·J·B/L, então
    /// a parte da ponta inicial é B do lado esquerdo, com o salto B₁ − B₂ = 1. Sem restrição, 1 − α (Saint-Venant).
    /// </summary>
    internal static double WarpingShare(double lambdaL, WarpingRestraint restraint, double alpha)
    {
        if (restraint == WarpingRestraint.None)
            return 1 - alpha;
        // k pequeno deixa as exponenciais iguais a A + Bξ (sistema singular); abaixo de 0,05 a parte muda menos de 0,1 %.
        var k = Math.Max(lambdaL, 0.05);
        double E1(double x) => Math.Exp(-k * x);
        double E2(double x) => Math.Exp(k * (x - 1));
        var m = new double[8, 9];
        void Row(int r, params (int Col, double V)[] terms)
        {
            foreach (var (c, v) in terms)
                m[r, c] += v;
        }

        // Incógnitas: A1 B1 C1 D1 (0 ≤ ξ ≤ α) e A2 B2 C2 D2 (α ≤ ξ ≤ 1).
        Row(0, (0, 1), (2, E1(0)), (3, E2(0)));
        if (restraint is WarpingRestraint.Start or WarpingRestraint.Both)
            Row(1, (1, 1), (2, -k * E1(0)), (3, k * E2(0)));
        else
            Row(1, (2, k * k * E1(0)), (3, k * k * E2(0)));
        Row(2, (4, 1), (5, 1), (6, E1(1)), (7, E2(1)));
        if (restraint is WarpingRestraint.End or WarpingRestraint.Both)
            Row(3, (5, 1), (6, -k * E1(1)), (7, k * E2(1)));
        else
            Row(3, (6, k * k * E1(1)), (7, k * k * E2(1)));
        var (e1, e2) = (E1(alpha), E2(alpha));
        Row(4, (0, 1), (1, alpha), (2, e1), (3, e2), (4, -1), (5, -alpha), (6, -e1), (7, -e2));
        Row(5, (1, 1), (2, -k * e1), (3, k * e2), (5, -1), (6, k * e1), (7, -k * e2));
        Row(6, (2, k * k * e1), (3, k * k * e2), (6, -k * k * e1), (7, -k * k * e2));
        Row(7, (1, 1), (5, -1));
        m[7, 8] = 1;
        for (var c = 0; c < 8; c++)
        {
            var pivot = Enumerable.Range(c, 8 - c).MaxBy(r => Math.Abs(m[r, c]));
            for (var j = 0; j < 9; j++)
                (m[c, j], m[pivot, j]) = (m[pivot, j], m[c, j]);
            for (var r = 0; r < 8; r++)
            {
                if (r == c || m[r, c] == 0)
                    continue;
                var f = m[r, c] / m[c, c];
                for (var j = c; j < 9; j++)
                    m[r, j] -= f * m[c, j];
            }
        }

        return m[1, 8] / m[1, 1];
    }

    /// <summary>
    /// Matriz de rigidez geométrica local 12×12 para o esforço normal N (tração positiva), com as funções de forma
    /// cúbicas da flexão: N/(30L)·[[36, 3L, −36, 3L], [3L, 4L², −3L, −L²], [−36, −3L, 36, −3L], [3L, −L², −3L, 4L²]]
    /// em cada plano (Cook, Malkus e Plesha, Concepts and Applications of Finite Element Analysis, 3ª ed., seção 14.2,
    /// eq. 14.2-9).
    /// Tração enrijece; compressão reduz a rigidez à flexão.
    /// </summary>
    public static double[,] GeometricStiffness(double length, double axialForce)
    {
        var k = new double[Size, Size];
        FillBendingPattern(k, axialForce / (30 * length), length, 36, 3, 4, -1, 1, 5, 7, 11, 1);
        FillBendingPattern(k, axialForce / (30 * length), length, 36, 3, 4, -1, 2, 4, 8, 10, -1);
        return k;
    }

    /// <summary>
    /// Flambagem: parcelas da rigidez geométrica que a do esforço normal (<see cref="GeometricStiffness"/>) não tem — cortante,
    /// momentos fletores, torção e o termo de Wagner N·r0²·φ′² —, com r0² = (Iy + Iz)/A (<paramref name="polarRadius2"/>).
    /// É a parte de 2ª ordem do trabalho dos esforços internos nas deformações da barra, com as rotações dos nós como
    /// vetor de rotação (momentos de nó semitangenciais): assim barras em ângulo no mesmo nó se somam sem correção de
    /// nó. v e w cúbicos, φ linear, integração com 4 pontos de Gauss (exata). Referências: McGuire, Gallagher e Ziemian,
    /// Matrix Structural Analysis, 2ª ed., seções 9.3 a 9.5 e apêndice A; Yang e Kuo, Theory and Analysis of Nonlinear Framed
    /// Structures, 1994. Despreza a assimetria da seção (βy, βz) e a distância do centro de torção ao centroide.
    /// </summary>
    public static double[,] MomentGeometric(double length, double axialForce, double polarRadius2, Func<double, InternalForces> forces)
    {
        var k = new double[Size, Size];
        var l = length;
        foreach (var (point, weight) in new[]
        {
            (-0.8611363115940526, 0.3478548451374538), (-0.3399810435848563, 0.6521451548625461),
            (0.3399810435848563, 0.6521451548625461), (0.8611363115940526, 0.3478548451374538),
        })
        {
            var t = (1 + point) / 2;
            var q = forces(t * l);
            var dx = weight * l / 2;
            // Cúbicas (deslocamento e giro de cada ponta): 1ª e 2ª derivadas.
            double[] d1 = { 6 * t * (t - 1) / l, 1 - 4 * t + 3 * t * t, 6 * t * (1 - t) / l, 3 * t * t - 2 * t };
            double[] d2 = { (12 * t - 6) / (l * l), (6 * t - 4) / l, (6 - 12 * t) / (l * l), (6 * t - 2) / l };
            double[] V(double[] d) => Row((1, d[0]), (5, d[1]), (7, d[2]), (11, d[3]));
            double[] W(double[] d) => Row((2, d[0]), (4, -d[1]), (8, d[2]), (10, -d[3])); // θy = −w′
            double[] phi = Row((3, 1 - t), (9, t)), twist = Row((3, -1 / l), (9, 1 / l));

            AddProduct(twist, twist, axialForce * polarRadius2 / 2);
            AddProduct(phi, W(d1), -q.Vy / 2);
            AddProduct(phi, V(d1), q.Vz / 2);
            AddProduct(V(d1), W(d2), -q.T / 2);
            AddProduct(W(d1), V(d2), q.T / 2);
            AddProduct(V(d1), twist, q.My / 2);
            AddProduct(phi, V(d2), -q.My / 2);
            AddProduct(W(d1), twist, -q.Mz / 2);
            AddProduct(phi, W(d2), q.Mz / 2);

            // Parcela c·a·b da energia dobrada (dᵀ·K·d): metade em cada lado da diagonal, nos dois sentidos.
            void AddProduct(double[] a, double[] b, double c)
            {
                for (var i = 0; i < Size; i++)
                {
                    for (var j = 0; j < Size; j++)
                    {
                        k[i, j] += c * dx * (a[i] * b[j] + b[i] * a[j]);
                    }
                }
            }
        }

        return k;

        static double[] Row(params (int Dof, double Value)[] terms)
        {
            var r = new double[Size];
            foreach (var (dof, value) in terms)
            {
                r[dof] = value;
            }

            return r;
        }
    }

    /// <summary>
    /// Flambagem lateral com empenamento sem graus de liberdade a mais: a rigidez E·Cw de um trecho de barras colineares
    /// seguidas, sobre os giros φ dos nós dele. Em cada barra φ é a cúbica de Hermite; a taxa φ′, contínua entre barras e livre
    /// nas pontas do trecho (empenamento livre, a favor da segurança), sai por condensação. Devolve só o que passa da
    /// rigidez de Saint-Venant G·J/L já montada.
    /// </summary>
    public static double[,] WarpingStiffness(IReadOnlyList<(double L, double GJ, double ECw)> spans)
    {
        var n = spans.Count + 1;
        var k = new double[2 * n, 2 * n]; // φ de cada nó e depois φ′
        for (var e = 0; e < spans.Count; e++)
        {
            var (l, gj, ecw) = spans[e];
            int[] map = { e, n + e, e + 1, n + e + 1 };
            double b = ecw / (l * l * l), s = gj / (30 * l);
            double[,] h =
            {
                { 12 * b + 36 * s, (6 * b + 3 * s) * l, -12 * b - 36 * s, (6 * b + 3 * s) * l },
                { (6 * b + 3 * s) * l, (4 * b + 4 * s) * l * l, (-6 * b - 3 * s) * l, (2 * b - s) * l * l },
                { -12 * b - 36 * s, (-6 * b - 3 * s) * l, 12 * b + 36 * s, (-6 * b - 3 * s) * l },
                { (6 * b + 3 * s) * l, (2 * b - s) * l * l, (-6 * b - 3 * s) * l, (4 * b + 4 * s) * l * l },
            };
            for (var i = 0; i < 4; i++)
            {
                for (var j = 0; j < 4; j++)
                {
                    k[map[i], map[j]] += h[i, j] - ((i | j) % 2 == 0 ? (i == j ? gj / l : -gj / l) : 0);
                }
            }
        }

        for (var p = 2 * n - 1; p >= n; p--)
        {
            for (var i = 0; i < p; i++)
            {
                var factor = k[i, p] / k[p, p];
                for (var j = 0; j < p && factor != 0; j++)
                {
                    k[i, j] -= factor * k[p, j];
                }
            }
        }

        var r = new double[n, n];
        for (var i = 0; i < n; i++)
        {
            for (var j = 0; j < n; j++)
            {
                r[i, j] = k[i, j];
            }
        }

        return r;
    }

    /// <summary>
    /// Matriz de massa consistente local 12×12 (Cook, Malkus e Plesha, 3ª ed., seção 13.3, eqs. 13.3-1 e 13.3-2; Logan,
    /// 4ª ed., eqs. 16.2.23 e 16.6.5): flexão ρAL/420·[[156, 22L, 54, −13L], …],
    /// axial e torção ρ·(A ou Ip)·L/6·[[2, 1], [1, 2]], com Ip = Iy + Iz.
    /// Com deformação por cortante (φ = 12EI/(G·Av·L²) &gt; 0 em <paramref name="phiY"/> ou <paramref name="phiZ"/>), a
    /// flexão usa as funções de forma da viga de Timoshenko, as mesmas da rigidez; com <paramref name="rotaryY"/> e
    /// <paramref name="rotaryZ"/> (ρ·Iy e ρ·Iz) soma a inércia de rotação da seção, calculada com a rotação da seção e
    /// não com a inclinação da elástica (Przemieniecki, Theory of Matrix Structural Analysis, 1968, seção 11.6;
    /// Friedman e Kosmatka, Computers &amp; Structures 47, 1993 — citados de memória). Com φ = 0 a inércia de rotação
    /// é ρI/(30L)·[[36, 3L, −36, 3L], [3L, 4L², −3L, −L²], …]. Conferida contra a solução fechada da viga de
    /// Timoshenko biapoiada (teste 01-0017 da GRAITEC).
    /// </summary>
    public static double[,] ConsistentMass(
        double length, double massPerLength, double polarMassPerLength,
        double rotaryY = 0, double rotaryZ = 0, double phiY = 0, double phiZ = 0)
    {
        var m = new double[Size, Size];
        AddBendingMass(m, length, massPerLength, rotaryZ, phiZ, 1, 5, 7, 11, 1);
        AddBendingMass(m, length, massPerLength, rotaryY, phiY, 2, 4, 8, 10, -1);
        m[0, 0] = m[6, 6] = massPerLength * length / 3;
        m[0, 6] = m[6, 0] = massPerLength * length / 6;
        m[3, 3] = m[9, 9] = polarMassPerLength * length / 3;
        m[3, 9] = m[9, 3] = polarMassPerLength * length / 6;
        return m;
    }

    /// <summary>Massa de flexão num plano (translação e, se houver, inércia de rotação) nos graus (t1, r1, t2, r2).</summary>
    private static void AddBendingMass(double[,] m, double l, double massPerLength, double rotary, double phi, int t1, int r1, int t2, int r2, double sign)
    {
        double p = phi, p2 = phi * phi, d = (1 + p) * (1 + p);
        // Translação: ρAL/(1+φ)²·[…]
        double a11 = 13.0 / 35 + 7 * p / 10 + p2 / 3,
            a12 = (11.0 / 210 + 11 * p / 120 + p2 / 24) * l,
            a13 = 9.0 / 70 + 3 * p / 10 + p2 / 6,
            a14 = (13.0 / 420 + 3 * p / 40 + p2 / 24) * l,
            a22 = (1.0 / 105 + p / 60 + p2 / 120) * l * l,
            a24 = (1.0 / 140 + p / 60 + p2 / 120) * l * l;
        double[,] t =
        {
            { a11, a12, a13, -a14 },
            { a12, a22, a14, -a24 },
            { a13, a14, a11, -a12 },
            { -a14, -a24, -a12, a22 },
        };
        // Inércia de rotação: ρI/((1+φ)²·L)·[…]
        double b11 = 6.0 / 5,
            b12 = (1.0 / 10 - p / 2) * l,
            b22 = (2.0 / 15 + p / 6 + p2 / 3) * l * l,
            b24 = (-1.0 / 30 - p / 6 + p2 / 6) * l * l;
        double[,] r =
        {
            { b11, b12, -b11, b12 },
            { b12, b22, -b12, b24 },
            { -b11, -b12, b11, -b12 },
            { b12, b24, -b12, b22 },
        };
        int[] dofs = { t1, r1, t2, r2 };
        double[] signs = { 1, sign, 1, sign };
        double ct = massPerLength * l / d, cr = rotary > 0 ? rotary / (d * l) : 0;
        for (var i = 0; i < 4; i++)
        {
            for (var j = 0; j < 4; j++)
            {
                m[dofs[i], dofs[j]] += (ct * t[i, j] + cr * r[i, j]) * signs[i] * signs[j];
            }
        }
    }

    /// <summary>
    /// Matriz de massa concentrada local 12×12: metade da massa da barra em cada extremidade, nas três translações,
    /// sem inércia de rotação (Cook, Malkus e Plesha, 3ª ed., eqs. 13.3-1 e 13.3-3 com α = 0; Logan, 4ª ed., eqs. 16.2.12
    /// e 16.6.1). É a formulação usual dos programas comerciais.
    /// </summary>
    public static double[,] LumpedMass(double length, double massPerLength)
    {
        var m = new double[Size, Size];
        var half = massPerLength * length / 2;
        foreach (var d in new[] { 0, 1, 2, 6, 7, 8 })
        {
            m[d, d] = half;
        }

        return m;
    }

    /// <summary>
    /// Preenche o padrão 4×4 de flexão c·[[a, bL, ∓a', b'L], [bL, dL², −b'L, eL²], …] nos graus (t1, r1, t2, r2).
    /// No plano x–z a rotação é θy = −w′, o que troca o sinal dos termos mistos (sign = −1).
    /// </summary>
    private static void FillBendingPattern(
        double[,] k, double c, double l, double a, double b, double d, double e,
        int t1, int r1, int t2, int r2, double sign, double? crossTranslation = null, double? crossMixed = null)
    {
        // Rigidez geométrica: bloco cruzado = −a e −b; massa: +54 e ±13.
        var at = crossTranslation ?? -a;
        var bm = crossMixed ?? b;
        var crossSign = crossTranslation is null ? 1.0 : -1.0;
        double[,] p =
        {
            { a, b * l, at, crossSign * bm * l },
            { b * l, d * l * l, -crossSign * bm * l, e * l * l },
            { at, -crossSign * bm * l, a, -b * l },
            { crossSign * bm * l, e * l * l, -b * l, d * l * l },
        };
        int[] dofs = { t1, r1, t2, r2 };
        double[] signs = { 1, sign, 1, sign };
        for (var i = 0; i < 4; i++)
        {
            for (var j = 0; j < 4; j++)
            {
                k[dofs[i], dofs[j]] += c * p[i, j] * signs[i] * signs[j];
            }
        }
    }

    /// <summary>
    /// Integração de Gauss-Legendre em [a, b]. Na barra prismática os integrandos são polinômios de grau ≤ 5 e três
    /// pontos são exatos. Na barra de seção variável o integrando é racional: usa-se a regra de 5 pontos em 16
    /// subintervalos, o que dá erro desprezível para as variações usuais de seção.
    /// </summary>
    private static void Integrate(double a, double b, bool prismatic, Action<double, double> accumulate)
    {
        if (b <= a)
        {
            return;
        }

        var points = prismatic ? GaussPoints : Gauss5Points;
        var weights = prismatic ? GaussWeights : Gauss5Weights;
        var parts = prismatic ? 1 : 16;
        var step = (b - a) / parts;
        for (var i = 0; i < parts; i++)
        {
            var mid = a + (i + 0.5) * step;
            var half = step / 2;
            for (var gp = 0; gp < points.Length; gp++)
            {
                accumulate(mid + half * points[gp], half * weights[gp]);
            }
        }
    }

    /// <summary>
    /// Rigidez da barra de seção variável pelo método da flexibilidade (Princípio das Forças Virtuais, Martha, cap. 4):
    /// a barra é engastada em I e a flexibilidade 6×6 da ponta J é integrada com as rigidezes de cada seção.
    /// A rigidez da ponta é a inversa; as demais partições saem do equilíbrio da barra.
    /// </summary>
    private static double[,] VariableSectionStiffness(MemberStiffness p)
    {
        var l = p.L;
        var flex = new double[6, 6];
        var cuts = p.Breaks.Prepend(0.0).Append(l).ToArray();
        for (var c = 0; c + 1 < cuts.Length; c++)
        {
            Integrate(cuts[c], cuts[c + 1], prismatic: false, Accumulate);
        }

        void Accumulate(double x, double w)
        {
            var r = p.At(x);
            var arm = l - x;
            flex[0, 0] += w / r[0];
            // Plano x–y: Fy gera Mz = (L − x); Mz gera Mz = 1.
            flex[1, 1] += w * arm * arm / r[2];
            flex[1, 5] += w * arm / r[2];
            flex[5, 5] += w / r[2];
            // Plano x–z: Fz gera My = −(L − x); My gera My = 1.
            flex[2, 2] += w * arm * arm / r[1];
            flex[2, 4] += -w * arm / r[1];
            flex[4, 4] += w / r[1];
            if (r[3] > 0)
            {
                flex[3, 3] += w / r[3];
            }

            if (r[4] > 0)
            {
                flex[1, 1] += w / r[4];
            }

            if (r[5] > 0)
            {
                flex[2, 2] += w / r[5];
            }
        }

        flex[5, 1] = flex[1, 5];
        flex[4, 2] = flex[2, 4];

        // Inversa por blocos: axial, torção, plano x–y (1, 5) e plano x–z (2, 4).
        var kjj = new double[6, 6];
        kjj[0, 0] = 1 / flex[0, 0];
        kjj[3, 3] = flex[3, 3] > 0 ? 1 / flex[3, 3] : 0.0;
        void Invert2(int a, int b)
        {
            var det = flex[a, a] * flex[b, b] - flex[a, b] * flex[a, b];
            kjj[a, a] = flex[b, b] / det;
            kjj[b, b] = flex[a, a] / det;
            kjj[a, b] = kjj[b, a] = -flex[a, b] / det;
        }

        Invert2(1, 5);
        Invert2(2, 4);

        // Equilíbrio: f_I = −Q·f_J, com Q levando as forças da ponta ao engaste (My −= L·Fz; Mz += L·Fy).
        var q = new double[6, 6];
        for (var i = 0; i < 6; i++)
        {
            q[i, i] = 1.0;
        }

        q[4, 2] = -l;
        q[5, 1] = l;

        var k = new double[Size, Size];
        for (var i = 0; i < 6; i++)
        {
            for (var j = 0; j < 6; j++)
            {
                var qk = 0.0;   // (Q·K_JJ)[i, j]
                for (var c = 0; c < 6; c++)
                {
                    qk += q[i, c] * kjj[c, j];
                }

                k[6 + i, 6 + j] = kjj[i, j];
                k[i, 6 + j] = -qk;
                k[6 + j, i] = -qk;
            }
        }

        for (var i = 0; i < 6; i++)
        {
            for (var j = 0; j < 6; j++)
            {
                var v = 0.0;    // (Q·K_JJ·Qᵀ)[i, j]
                for (var c = 0; c < 6; c++)
                {
                    v += -k[i, 6 + c] * q[j, c];
                }

                k[i, j] = v;
            }
        }

        return k;
    }

    /// <summary>
    /// Razão entre a rigidez de uma ligação semirrígida e a rigidez da própria barra no mesmo grau de liberdade
    /// (termo da diagonal, 4·E·I/L na flexão) acima da qual a ligação é tratada como rígida.
    /// </summary>
    internal const double RigidSpringRatio = 1e8;

    /// <summary>
    /// Graus das pontas com mola finita (liberação ou semirrígida), que a condensação elimina, e o engastamento com o torque
    /// passado ao fim quando a torção está solta só no início. <paramref name="diagonal"/> é a diagonal da rigidez da barra.
    /// </summary>
    private static List<(int Dof, double Stiffness)> Springs(
        Member m, double gj, Func<int, double> diagonal, ref double[] f, (EndConnection Start, EndConnection End)? replace)
    {
        var truss = m.Behavior == MemberBehavior.Truss;
        var ends = new[]
        {
            (replace?.Start ?? m.ConnectionAtStart).Stiffnesses,
            (replace?.End ?? m.ConnectionAtEnd).Stiffnesses,
        };
        // Com a torção solta numa ponta a barra fica sem G·J (Stiffness), e o engastamento sai todo no início: solta no
        // início, o torque aplicado vai para o fim.
        if (gj <= 0 && f[3] != 0 && ends[0][3] == 0 && ends[1][3] > 0)
        {
            f = (double[])f.Clone();
            f[9] += f[3];
            f[3] = 0;
        }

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

                // Mola muito mais rígida que a própria barra nesse grau: fica como ligação rígida. Condensada, ela soma e
                // depois subtrai números muitas ordens de grandeza maiores que a rigidez da barra e perde algarismos
                // (erro da ordem de ε·k/k_barra); tratada como rígida, o erro é k_barra/k. Os dois se igualam em
                // k/k_barra = 1/√ε ≈ 10⁸, onde ambos valem ~10⁻⁸.
                var own = diagonal(6 * end + c);
                if (!double.IsPositiveInfinity(stiffness) && !(own > 0 && stiffness > RigidSpringRatio * own))
                {
                    sprung.Add((6 * end + c, stiffness));
                }
            }
        }

        return sprung;
    }

    /// <summary>
    /// Só as forças nos nós de <see cref="ApplyConnections"/> com a rigidez K + n·K_g, para os deslocamentos d dos nós (eixos
    /// locais), e os deslocamentos do lado da barra (R·d + r0): resolve os graus internos para esse d em vez de condensar a matriz. Os mesmos números a menos do arredondamento,
    /// sem montar nem guardar matrizes 12 × 12 (o P-Delta chama isto a cada passo em cada barra com ligação).
    /// </summary>
    internal static (double[] Forces, double[] Side) ConnectedForces(Member m, double gj, double[,] k, double[,] kg, double n, double[] f, double[] d)
    {
        double K(int i, int j) => k[i, j] + n * kg[i, j];
        var sprung = Springs(m, gj, i => K(i, i), ref f, null);
        var side = (double[])d.Clone(); // deslocamentos do lado da barra
        if (sprung.Count > 0)
        {
            var ni = sprung.Count;
            var inner = new bool[Size];
            foreach (var (dof, _) in sprung)
            {
                inner[dof] = true;
            }

            var a = new double[ni, ni];
            var rhs = new double[ni, 1];
            var scale = 0.0;
            for (var p = 0; p < ni; p++)
            {
                var (dof, stiffness) = sprung[p];
                for (var q = 0; q < ni; q++)
                {
                    a[p, q] = K(dof, sprung[q].Dof);
                }

                a[p, p] += stiffness;
                var r = f[dof] - stiffness * d[dof];
                for (var j = 0; j < Size; j++)
                {
                    if (!inner[j])
                    {
                        r += K(dof, j) * d[j];
                    }
                }

                rhs[p, 0] = -r;
                scale = Math.Max(scale, Math.Abs(a[p, p]));
            }

            if (!SolveInPlace(a, rhs, 1e-12 * scale))
            {
                // Mecanismo interno: ApplyConnections lança o erro de sempre.
                _ = ApplyConnections(m, gj, Plus(k, kg, n), f);
                throw new InvalidOperationException("Condensação singular sem erro de mecanismo.");
            }

            for (var p = 0; p < ni; p++)
            {
                side[sprung[p].Dof] = rhs[p, 0];
            }
        }

        var forces = new double[Size];
        for (var i = 0; i < Size; i++)
        {
            var v = f[i];
            for (var j = 0; j < Size; j++)
            {
                v += K(i, j) * side[j];
            }

            forces[i] = v;
        }

        // Grau com mola: a força no nó é a da mola, que equilibra a barra no grau interno.
        foreach (var (dof, stiffness) in sprung)
        {
            forces[dof] = stiffness * (d[dof] - side[dof]);
        }

        return (forces, side);

        static double[,] Plus(double[,] k, double[,] kg, double n)
        {
            var sum = (double[,])k.Clone();
            for (var i = 0; i < Size; i++)
            {
                for (var j = 0; j < Size; j++)
                {
                    sum[i, j] += n * kg[i, j];
                }
            }

            return sum;
        }
    }

    /// <summary>
    /// Aplica as ligações das extremidades (liberações e ligações semirrígidas). Cada grau de liberdade com
    /// rigidez finita ganha um grau interno ligado ao nó por uma mola de comprimento nulo; os graus internos
    /// são eliminados por condensação estática. Rigidez zero recai na rótula clássica; rigidez acima de
    /// <see cref="RigidSpringRatio"/> vezes a da barra no mesmo grau recai na ligação rígida.
    /// </summary>
    /// <returns>
    /// A rigidez e o engastamento perfeito referidos aos nós, e a recuperação dos deslocamentos das extremidades
    /// da barra (lado da barra em cada ligação): d_barra = R·d_nó + r0. Sem ligações, R é nulo (identidade).
    /// </returns>
    public static (double[,] K, double[] F, double[,]? R, double[]? R0) ApplyConnections(
        Member m, double gj, double[,] k, double[] f, (EndConnection Start, EndConnection End)? replace = null)
    {
        var sprung = Springs(m, gj, i => k[i, i], ref f, replace);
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
                    $"As liberações da barra {m.Id} deixam a própria barra solta (mecanismo interno). Reveja as ligações das extremidades.")
                {
                    Diagnostic = Core.Diagnostics.Diagnostic.Create(
                        "BARRA_MECANISMO_INTERNO",
                        $"As liberações da barra {m.Id} deixam a própria barra solta (mecanismo interno). Reveja as ligações das extremidades.",
                        Core.Diagnostics.EntityRef.Member(m.Id)),
                },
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

    /// <summary>
    /// Parcela geométrica dos trechos rígidos para esforço normal unitário, nos graus globais dos nós; nula sem trecho
    /// rígido ao longo da barra. O trecho de comprimento e gira com o nó e leva a força da barra para fora do eixo dele: o
    /// momento N·e·θ no nó, que a transformação <see cref="NodeToLocal"/> (linear em θ) não dá. Só entra o trecho que
    /// encurta a barra; o que a prolonga seria favorável na compressão.
    /// </summary>
    public static double[,]? LinkGeometric(Member m)
    {
        var axes = m.LocalAxes();
        double Along(Vector3 o) => o.X * axes[0, 0] + o.Y * axes[0, 1] + o.Z * axes[0, 2];
        double start = Math.Max(0, Along(m.OffsetAtStart)), end = Math.Max(0, -Along(m.OffsetAtEnd));
        if (start == 0 && end == 0)
        {
            return null;
        }

        var k = new double[Size, Size];
        for (var i = 0; i < 3; i++)
        {
            for (var j = 0; j < 3; j++)
            {
                var across = (i == j ? 1 : 0) - axes[0, i] * axes[0, j];
                k[3 + i, 3 + j] = start * across;
                k[9 + i, 9 + j] = end * across;
            }
        }

        return k;
    }

    /// <summary>
    /// Flambagem: parcela geométrica dos trechos rígidos com toda a força da ponta da barra (normal e cortantes), nos
    /// graus globais dos nós. O nó gira ω e a ponta anda ½·ω×(ω×e) a mais, com a força F: ½·(F·eᵀ + e·Fᵀ) − (F·e)·I. É o que dá o efeito
    /// da altura da carga e do apoio fora do eixo. Como em <see cref="LinkGeometric(Member)"/>, não entra o trecho que prolonga a barra.
    /// </summary>
    public static double[,]? LinkGeometric(Member m, MemberEndForces ends)
    {
        if (m.OffsetAtStart == default && m.OffsetAtEnd == default)
        {
            return null;
        }

        var axes = m.LocalAxes();
        var k = new double[Size, Size];
        Add(3, m.OffsetAtStart, 1, ends.FxI, ends.FyI, ends.FzI);
        Add(9, m.OffsetAtEnd, -1, ends.FxJ, ends.FyJ, ends.FzJ);
        return k;

        void Add(int at, Vector3 offset, int inward, double fx, double fy, double fz)
        {
            double[] e = { offset.X, offset.Y, offset.Z }, f = new double[3];
            var along = Enumerable.Range(0, 3).Sum(i => e[i] * axes[0, i]);
            for (var i = 0; i < 3; i++)
            {
                f[i] = axes[0, i] * fx + axes[1, i] * fy + axes[2, i] * fz;
                e[i] -= along * inward < 0 ? along * axes[0, i] : 0;
            }

            var dot = f[0] * e[0] + f[1] * e[1] + f[2] * e[2];
            for (var i = 0; i < 3; i++)
            {
                for (var j = 0; j < 3; j++)
                {
                    k[at + i, at + j] = (f[i] * e[j] + e[i] * f[j]) / 2 - (i == j ? dot : 0);
                }
            }
        }
    }

    /// <summary>Bᵀ·K·B.</summary>
    public static double[,] ToGlobal(double[,] b, double[,] k)
    {
        // As duas matrizes têm muitos zeros (b é quase diagonal por blocos): só os termos não nulos entram.
        var tmp = new double[Size, Size];
        for (var i = 0; i < Size; i++)
        {
            for (var p = 0; p < Size; p++)
            {
                AddScaled(tmp, i, k[i, p], b, p);
            }
        }

        var g = new double[Size, Size];
        for (var p = 0; p < Size; p++)
        {
            for (var i = 0; i < Size; i++)
            {
                AddScaled(g, i, b[p, i], tmp, p);
            }
        }

        return g;
    }

    /// <summary>Linha i do destino += fator · linha p da origem.</summary>
    private static void AddScaled(double[,] target, int i, double factor, double[,] source, int p)
    {
        if (factor == 0)
        {
            return;
        }

        var from = MemoryMarshal.CreateReadOnlySpan(ref source[p, 0], Size);
        var to = MemoryMarshal.CreateSpan(ref target[i, 0], Size);
        for (var j = 0; j < Size; j++)
        {
            to[j] += factor * from[j];
        }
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
