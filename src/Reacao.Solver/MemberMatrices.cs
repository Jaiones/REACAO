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

    public bool IsPrismatic => _x is null;

    /// <summary>Posições das seções intermediárias, onde a lei de variação muda: a integração para nelas.</summary>
    public IEnumerable<double> Breaks => _x is null ? [] : _x[1..^1];

    public double EA => _start[0];

    public double EIy => _start[1];

    public double EIz => _start[2];

    public double GJ => _start[3];

    public double GAy => _start[4];

    public double GAz => _start[5];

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

        return m.IsPrismatic
            ? new MemberStiffness(l, Rigidities(m.Section, WarpingFactor(m, l)))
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

        return f;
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
                var own = k[6 * end + c, 6 * end + c];
                if (!double.IsPositiveInfinity(stiffness) && !(own > 0 && stiffness > RigidSpringRatio * own))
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
