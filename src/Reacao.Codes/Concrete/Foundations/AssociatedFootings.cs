namespace Reacao.Codes.Concrete.Foundations;

/// <summary>Sapata de divisa com viga alavanca: dimensões e esforços (kN, m).</summary>
/// <param name="Width">Largura b da sapata, perpendicular à viga alavanca.</param>
/// <param name="Eccentricity">e, do eixo do pilar de divisa ao centro da sapata.</param>
/// <param name="EdgeReaction">R1 = N1·ℓ/(ℓ − e), reação do solo na sapata de divisa.</param>
/// <param name="Relief">ΔN = R1 − N1, que a viga alavanca tira do pilar interno (e a cortante da viga).</param>
/// <param name="BeamMoment">Maior momento da viga alavanca, N1·e, no centro da sapata (tração em cima).</param>
public sealed record EdgeFootingResult(double Width, double Eccentricity, double EdgeReaction, double Relief, double BeamMoment);

/// <summary>Sapata associada de dois pilares com pressão uniforme, como viga invertida (kN, m).</summary>
/// <param name="Start">Início da sapata no eixo que liga os pilares.</param>
/// <param name="Width">Largura B para a pressão admissível.</param>
/// <param name="LineLoad">Pressão do solo por metro de sapata, q = (N1 + N2)/L.</param>
/// <param name="MaxPositive">Maior momento com tração embaixo (balanços), kN·m.</param>
/// <param name="MaxNegative">Maior momento com tração em cima (entre os pilares), kN·m, negativo.</param>
/// <param name="MaxShear">Maior cortante, kN.</param>
public sealed record CombinedFootingResult(double Start, double Width, double LineLoad, double MaxPositive, double MaxNegative, double MaxShear);

/// <summary>
/// Sapatas que não ficam centradas no pilar (22.6, com o equilíbrio usual da viga alavanca e da viga invertida):
/// sapata de divisa com viga alavanca e sapata associada de dois pilares com o centro na resultante. A armadura sai
/// das funções de viga e de sapata rígida.
/// </summary>
public static class AssociatedFootings
{
    /// <summary>
    /// Sapata de divisa: o pilar de divisa (carga <paramref name="n1"/>) fica fora do centro da sapata e a viga alavanca,
    /// apoiada no pilar interno a <paramref name="span"/> do eixo do de divisa, equilibra a excentricidade.
    /// </summary>
    /// <param name="length">Dimensão a da sapata ao longo da viga, escolhida por quem projeta.</param>
    /// <param name="columnSide">Lado do pilar de divisa ao longo da viga.</param>
    /// <param name="gap">Folga entre a face do pilar e a divisa (pode ser zero).</param>
    /// <param name="soilPressure">Tensão admissível do solo, kN/m².</param>
    public static EdgeFootingResult Edge(double n1, double span, double length, double columnSide, double gap, double soilPressure)
    {
        if (!(n1 > 0 && span > 0 && columnSide > 0 && gap >= 0 && soilPressure > 0 && length >= columnSide + gap))
            throw new ArgumentException("Exige N1, ℓ, lado do pilar e σadm maiores que zero e a ≥ lado + folga.");
        var e = length / 2 - gap - columnSide / 2;
        if (e >= span) throw new ArgumentException("A excentricidade passa do vão da viga alavanca.");
        var r1 = n1 * span / (span - e);
        return new EdgeFootingResult(r1 / (soilPressure * length), e, r1, r1 - n1, n1 * e);
    }

    /// <summary>
    /// Sapata associada: pilares nas posições <paramref name="x1"/> e <paramref name="x2"/> do eixo, sapata de comprimento
    /// <paramref name="length"/> centrada na resultante para a pressão ficar uniforme; momentos e cortantes da sapata
    /// como viga com a pressão para cima e os pilares como cargas concentradas.
    /// </summary>
    public static CombinedFootingResult Combined(double n1, double x1, double n2, double x2, double length, double soilPressure)
    {
        if (!(n1 > 0 && n2 > 0 && x2 > x1 && length > x2 - x1 && soilPressure > 0))
            throw new ArgumentException("Exige N1 e N2 maiores que zero, x2 > x1, L maior que a distância entre pilares e σadm > 0.");
        var n = n1 + n2;
        var start = (n1 * x1 + n2 * x2) / n - length / 2;
        if (start > x1 || start + length < x2) throw new ArgumentException("Com esse comprimento a sapata não alcança os dois pilares.");
        var q = n / length;
        double Moment(double x) => q * (x - start) * (x - start) / 2 - (x > x1 ? n1 * (x - x1) : 0) - (x > x2 ? n2 * (x - x2) : 0);
        // Cortante logo antes (sem a carga do ponto) e logo depois de x.
        double Before(double x) => q * (x - start) - (x > x1 ? n1 : 0) - (x > x2 ? n2 : 0);
        double After(double x) => q * (x - start) - (x >= x1 ? n1 : 0) - (x >= x2 ? n2 : 0);
        // Extremos: nos pilares e onde a cortante zera entre eles.
        var zero = start + n1 / q;
        var points = new[] { x1, x2, Math.Clamp(zero, x1, x2) };
        var moments = points.Select(Moment).ToArray();
        var shears = new[] { Before(x1), After(x1), Before(x2), After(x2) }.Select(Math.Abs);
        return new CombinedFootingResult(start, n / (soilPressure * length), q, Math.Max(moments.Max(), 0), Math.Min(moments.Min(), 0), shears.Max());
    }

    /// <summary>
    /// Sapata associada no ELU como viga invertida ao longo do eixo dos pilares: pressão linear do solo com a resultante
    /// de N1, N2 e dos momentos dos pilares nesse plano (triangular com descolamento quando e &gt; L/6), momentos e
    /// cortantes pela integração da pressão menos as cargas e os momentos dos pilares (kN, m; s a partir do centro).
    /// </summary>
    /// <param name="m1">Momento do pilar 1 no plano do eixo, com o sinal que soma N·s no momento da base.</param>
    /// <param name="weight">Peso da sapata e do aterro, uniforme no comprimento: com a base toda em contato não muda os esforços; com
    /// descolamento ou pilar tracionado, é ele que segura a parte sem solo embaixo.</param>
    public static (double MaxPositive, double MaxNegative, double MaxShear) CombinedUltimate(double n1, double m1, double s1, double n2, double m2,
        double s2, double length, double weight = 0)
    {
        var n = n1 + n2 + weight;
        if (!(n > 0 && length > 0)) throw new ArgumentException("Exige N1 + N2 + W > 0 e L > 0.");
        var e = (n1 * s1 + n2 * s2 + m1 + m2) / n;
        if (Math.Abs(e) >= length / 2) throw new ArgumentException("A resultante sai da sapata.");
        // Pressão por metro em x de −L/2 a L/2.
        Func<double, double> p = Math.Abs(e) <= length / 6
            ? x => n / length * (1 + 12 * e * x / (length * length))
            : x =>
            {
                var c = 3 * (length / 2 - Math.Abs(e));      // trecho em contato, a partir da borda do lado de e
                var t = e > 0 ? length / 2 - x : x + length / 2;
                return t <= c ? 2 * n / c * (1 - t / c) : 0;
            };
        const int steps = 4000;
        // Os pilares entram como pontos da divisão: o momento do balanço não perde o último trecho.
        var stations = Enumerable.Range(0, steps + 1).Select(i => length * ((double)i / steps - 0.5)).Concat(new[] { s1, s2 }.Where(x => Math.Abs(x) < length / 2)).Order().ToArray();
        double v = 0, m = 0, vMax = 0, mPos = 0, mNeg = 0;
        var loads = new[] { (S: s1, N: n1, M: m1), (S: s2, N: n2, M: m2) };
        for (var i = 0; i < stations.Length - 1; i++)
        {
            var (x0, x1) = (stations[i], stations[i + 1]);
            var dx = x1 - x0;
            foreach (var l in loads.Where(l => l.S >= x0 && l.S < x1))
            {
                vMax = Math.Max(vMax, Math.Abs(v));
                v -= l.N;
                m += l.M;
                vMax = Math.Max(vMax, Math.Abs(v));
                (mPos, mNeg) = (Math.Max(mPos, m), Math.Min(mNeg, m));
            }
            var q = (p(x0) + p(x1)) / 2 - weight / length;
            m += v * dx + q * dx * dx / 2;
            v += q * dx;
            vMax = Math.Max(vMax, Math.Abs(v));
            mPos = Math.Max(mPos, m);
            mNeg = Math.Min(mNeg, m);
        }

        return (mPos, mNeg, vMax);
    }

    /// <summary>
    /// Esforços da viga alavanca com a reação R1 distribuída no comprimento da sapata e a carga do pilar na
    /// largura dele (Bastos, "Sapatas de fundação", UNESP, 2023, 1.10.1): cortante na face de dentro do pilar, onde é maior,
    /// cortante da sapata ao pilar interno (ΔN) e o maior momento, com tração em cima, onde a cortante se anula.
    /// </summary>
    /// <param name="m">Momento do pilar no plano da viga, em valor absoluto: soma no momento e tira reação de baixo do pilar.</param>
    /// <returns>Cortantes e momento (kN, kN·m) e a distância X da borda na divisa à seção do momento máximo.</returns>
    public static (double EdgeShear, double SpanShear, double Moment, double X) LeverForces(double n1, double m, double span, double length, double columnSide, double gap)
    {
        var axis = gap + columnSide / 2;
        var e = length / 2 - axis;
        if (!(n1 > 0 && m >= 0 && columnSide > 0 && gap >= 0 && length >= gap + columnSide && e < span))
            throw new ArgumentException("Exige N1 maior que zero, a ≥ lado + folga e a excentricidade menor que o vão da viga alavanca.");
        var (most, least) = ((n1 * span + m) / (span - e), (n1 * span - m) / (span - e));
        var x = Math.Clamp(n1 * length / most, gap + columnSide, length);
        return (Math.Max(n1 - least / length * (gap + columnSide), most - n1), most - n1, n1 * (x - axis) - most / length * x * x / 2 + m, x);
    }

    /// <summary>
    /// Pórtico que a viga alavanca forma com o pilar de divisa engastado nela: ela gira no pé do pilar com N1 no balanço e, e o lance
    /// (outra ponta engastada: k = 4EI/h) segura parte do giro. Viga apoiada no centro da sapata e no pilar interno, pelo método das forças:
    /// Mc = N1·e·(e/2 + (ℓ − e)/3)/(EIv/k + e + (ℓ − e)/3) no pé do pilar e o empuxo H = 1,5·Mc/h na base.
    /// shortcut: seções brutas, sem o solo segurando o giro da sapata; com a viga no modelo de análise esta conta sai.
    /// </summary>
    public static (double Moment, double Thrust) LeverFrame(double n1, double e, double span, double leverStiffness, double columnStiffness, double height)
    {
        if (!(n1 > 0 && e > 0 && e < span && leverStiffness > 0 && columnStiffness > 0 && height > 0))
            return default;
        var reach = (span - e) / 3;
        var moment = n1 * e * (e / 2 + reach) / (leverStiffness * height / (4 * columnStiffness) + e + reach);
        return (moment, 1.5 * moment / height);
    }

    /// <summary>
    /// Flexão de serviço da viga alavanca, com os carregamentos de <see cref="LeverForces"/>: o maior momento (kN·m) e, para EI = 1 constante,
    /// os deslocamentos (kN·m³) em relação à reta entre o centro da sapata e o eixo do pilar interno, para baixo no eixo do
    /// pilar de divisa (Tip) e o maior para cima entre os dois pontos (Rise).
    /// </summary>
    public static (double Moment, double Tip, double Rise) LeverBending(double n1, double m, double span, double length, double columnSide, double gap)
    {
        var moment = LeverForces(n1, m, span, length, columnSide, gap).Moment;
        var (axis, inner) = (gap + columnSide / 2, gap + columnSide / 2 + span);
        var center = length / 2;
        var q = (n1 * span + m) / (span - (center - axis)) / length;
        // Momento em x a partir da divisa, tração em cima positiva.
        double Moment(double x)
        {
            var on = Math.Clamp(x - gap, 0, columnSide);
            var soil = Math.Min(x, length);
            return n1 * on / columnSide * (x - gap - on / 2) + (x >= axis ? m : 0) - q * soil * (x - soil / 2);
        }

        // Deslocamento para baixo v com v'' = M, partindo de v = v' = 0 no centro da sapata.
        const int steps = 2000;
        List<double> Integrate(double to)
        {
            var dx = (to - center) / steps;
            var (v, slope, path) = (0.0, 0.0, new List<double>(steps + 1) { 0 });
            for (var i = 0; i < steps; i++)
            {
                var bend = Moment(center + (i + 0.5) * dx);
                v += slope * dx + bend * dx * dx / 2;
                slope += bend * dx;
                path.Add(v);
            }

            return path;
        }

        var right = Integrate(inner);
        // O giro no centro é o que leva o pilar interno de volta à reta.
        var turn = right[^1] / (inner - center);
        var rise = right.Select((v, i) => turn * (inner - center) * i / steps - v).Max();
        return (moment, Integrate(axis)[^1] + turn * (center - axis), rise);
    }
}
