namespace Reacao.Codes.Concrete.Foundations;

/// <summary>
/// Sapata isolada com pilar centrado pela ABNT NBR 6118:2023 (22.6): classificação rígida ou flexível (22.6.1),
/// tensões no solo com distribuição plana (sapata rígida), tirantes do modelo de bielas em cada direção (22.6.3 com
/// 22.3) e compressão diagonal junto ao pilar pelo τRd2 de 19.5.3.1 (22.6.2.2 b). Unidades kN e m.
/// Descolamento: <see cref="SoilPressureUniaxial"/> e <see cref="SoilPressureBiaxial"/>.
/// shortcut: sapata flexível (punção pela 19.5 e flexão de placa) fica com <see cref="Slabs.Punching"/> e com a análise
/// em casca; sapatas associadas e de divisa em <see cref="AssociatedFootings"/>.
/// </summary>
public static class SpreadFooting
{
    /// <summary>
    /// Fração mínima da base comprimida com as cargas características: 2/3 (ABNT NBR 6122:2019, 7.6.2, como citado por
    /// D. M. L. de Oliveira, trabalho de conclusão da especialização, UFMG, 2025, capítulo 6).
    /// </summary>
    public const double MinimumContact = 2.0 / 3;

    /// <summary>Rígida quando h ≥ (a − ap)/3 nas duas direções (22.6.1).</summary>
    public static bool IsRigid(double a, double b, double ap, double bp, double h) => h >= (a - ap) / 3 - 1e-9 && h >= (b - bp) / 3 - 1e-9; // folga de arredondamento: h = (a − ap)/3 exato é rígida

    /// <summary>
    /// Tensões no solo nos quatro cantos com distribuição plana, σ = N/A·(1 ± 6·ex/a ± 6·ey/b), ex = My/N na direção
    /// de a e ey = Mx/N na de b. Null quando a resultante sai do núcleo central (|ex|/a + |ey|/b &gt; 1/6): há
    /// descolamento e a distribuição plana completa não vale.
    /// </summary>
    public static (double Max, double Min)? SoilPressure(double n, double ma, double mb, double a, double b)
    {
        if (!(n > 0 && a > 0 && b > 0)) throw new ArgumentException("Exige N, a e b maiores que zero.");
        var (ea, eb) = (Math.Abs(ma) / n, Math.Abs(mb) / n);
        if (ea / a + eb / b > 1.0 / 6 + 1e-12) return null;
        var mean = n / (a * b);
        return (mean * (1 + 6 * ea / a + 6 * eb / b), mean * (1 - 6 * ea / a - 6 * eb / b));
    }

    /// <summary>
    /// Flexão numa direção com descolamento (e = M/N &gt; a/6): diagrama triangular no trecho comprimido, de comprimento
    /// 3·(a/2 − e), com σmáx = 2·N/(3·b·(a/2 − e)). Dentro do núcleo, o diagrama trapezoidal de
    /// <see cref="SoilPressure"/> com a sapata toda em contato. Null se e ≥ a/2 (resultante fora da base).
    /// O contato mínimo é <see cref="MinimumContact"/>.
    /// </summary>
    public static (double Max, double ContactLength)? SoilPressureUniaxial(double n, double m, double a, double b)
    {
        if (!(n > 0 && a > 0 && b > 0)) throw new ArgumentException("Exige N, a e b maiores que zero.");
        var e = Math.Abs(m) / n;
        if (e >= a / 2) return null;
        if (e <= a / 6) return (n / (a * b) * (1 + 6 * e / a), a);
        return (2 * n / (3 * b * (a / 2 - e)), 3 * (a / 2 - e));
    }

    /// <summary>
    /// Flexão oblíqua com descolamento: pressão plana σ = σ0 + gx·x + gy·y só onde é positiva, com resultante N no ponto
    /// (ea, eb) = (Ma/N, Mb/N) a partir do centro. Na base de lados 1 só ea/a e eb/b contam. Contato em triângulo ou
    /// de borda a borda tem solução fechada; com um canto só descolado, Newton com as integrais exatas no polígono (minimiza
    /// a energia convexa ∫½·max(0, σ)² − p·(1, ea/a, eb/b)). Devolve a maior pressão, num canto, e a fração da base em
    /// contato; null se a resultante cai fora da base. Os momentos de <see cref="SoilPressure"/>: Ma no plano de a.
    /// </summary>
    public static (double Max, double ContactRatio)? SoilPressureBiaxial(double n, double ma, double mb, double a, double b)
    {
        if (!(n > 0 && a > 0 && b > 0)) throw new ArgumentException("Exige N, a e b maiores que zero.");
        var (ex, ey) = (Math.Abs(ma) / n / a, Math.Abs(mb) / n / b);
        if (ex >= 0.5 || ey >= 0.5) return null;
        if (SoilPressure(n, ma, mb, a, b) is { } whole) return (whole.Max, 1); // toda a base em contato: solução fechada
        // Contato num triângulo no canto: pirâmide de catetos 4·(1/2 − ex) e 4·(1/2 − ey), com N no centroide dela.
        var (legX, legY) = (4 * (0.5 - ex), 4 * (0.5 - ey));
        if (legX <= 1 && legY <= 1) return (n / (a * b) * 6 / (legX * legY), legX * legY / 2);
        if ((Strip(ex, ey) ?? Strip(ey, ex)) is { } strip) return (n / (a * b) * strip.Max, strip.Contact);
        // Só um canto descolado: mais de meia base em contato, partida da solução linear.
        double[] target = [1, ex, ey];
        double[] p = [1, 12 * ex, 12 * ey];
        var (h, contact) = ContactMoments(p);
        for (var iteration = 0; ; iteration++)
        {
            var hp = Times(h, p);
            double[] g = [hp[0] - target[0], hp[1] - target[1], hp[2] - target[2]];
            var residual = g.Max(Math.Abs);
            var result = (n / (a * b) * (p[0] + p[1] / 2 + p[2] / 2), contact);
            if (residual < 1e-10)
                return result;

            var step = Solve3(h, g);
            var energy = 0.5 * Dot(p, hp) - Dot(p, target);
            var moved = false;
            for (var t = 1.0; t > 1e-9 && !moved; t /= 2)
            {
                double[] trial = [p[0] - t * step[0], p[1] - t * step[1], p[2] - t * step[2]];
                var (ht, ct) = ContactMoments(trial);
                var after = Times(ht, trial);
                // Perto do mínimo a energia já não distingue os pontos; o equilíbrio ainda.
                if (0.5 * Dot(trial, after) - Dot(trial, target) < energy || (t == 1 && residual < 1e-3
                    && Math.Max(Math.Abs(after[0] - target[0]), Math.Max(Math.Abs(after[1] - target[1]), Math.Abs(after[2] - target[2]))) < residual / 2))
                    (p, h, contact, moved) = (trial, ht, ct, true);
            }

            // Sem descida possível, o ponto é o mínimo na precisão da máquina.
            if (!moved || iteration == 200)
                return residual < 1e-6 ? result : throw new InvalidOperationException("A pressão no solo não convergiu.");
        }
    }

    /// <summary>
    /// Contato de uma borda à outra em y: em cada faixa a pressão é um triângulo de largura w = α·(1 + r·y) a partir da
    /// borda x = 1/2. Com N = 1, as integrais de w², w²·y e w³ dão r pela excentricidade ey e α por ex. Nula quando a linha
    /// neutra corta outra borda.
    /// </summary>
    private static (double Max, double Contact)? Strip(double ex, double ey)
    {
        if (ey > 0.25) return null;
        var r = 12 * ey / (1 + Math.Sqrt(1 - 12 * ey * ey)); // menor raiz de ey·r² − 2·r + 12·ey = 0; r ≤ 2
        var alpha = 3 * (0.5 - ex) * (1 + r * r / 12) / (1 + r * r / 4);
        var widest = alpha * (1 + r / 2);
        return widest <= 1 ? (2 * widest / (alpha * alpha * (1 + r * r / 12)), alpha) : null;
    }

    /// <summary>
    /// ∫ v·vᵀ na parte da base de lados 1 com σ = p·v positiva, v = (1, x, y), e a área dela: o quadrado cortado pela
    /// linha neutra, em leque de triângulos (num triângulo, ∫f·g = A/12·(Σfᵢgᵢ + Σfᵢ·Σgᵢ), exato para funções lineares).
    /// </summary>
    private static (double[,] H, double Area) ContactMoments(double[] p)
    {
        (double X, double Y)[] corners = [(-0.5, -0.5), (0.5, -0.5), (0.5, 0.5), (-0.5, 0.5)];
        double Sigma((double X, double Y) c) => p[0] + p[1] * c.X + p[2] * c.Y;
        var inside = new List<double[]>();
        for (var i = 0; i < 4; i++)
        {
            var (c, d) = (corners[i], corners[(i + 1) % 4]);
            var (sc, sd) = (Sigma(c), Sigma(d));
            if (sc > 0)
                inside.Add([1, c.X, c.Y]);
            if (sc > 0 != sd > 0)
                inside.Add([1, c.X + sc / (sc - sd) * (d.X - c.X), c.Y + sc / (sc - sd) * (d.Y - c.Y)]);
        }

        var h = new double[3, 3];
        var area = 0.0;
        for (var k = 1; k < inside.Count - 1; k++)
        {
            var (u, v, w) = (inside[0], inside[k], inside[k + 1]);
            var triangle = Math.Abs((v[1] - u[1]) * (w[2] - u[2]) - (w[1] - u[1]) * (v[2] - u[2])) / 2;
            area += triangle;
            for (var r = 0; r < 3; r++)
                for (var c = 0; c < 3; c++)
                    h[r, c] += triangle / 12 * (u[r] * u[c] + v[r] * v[c] + w[r] * w[c] + (u[r] + v[r] + w[r]) * (u[c] + v[c] + w[c]));
        }

        return (h, area);
    }

    private static double Dot(double[] u, double[] v) => u[0] * v[0] + u[1] * v[1] + u[2] * v[2];

    private static double[] Times(double[,] m, double[] v) =>
        [m[0, 0] * v[0] + m[0, 1] * v[1] + m[0, 2] * v[2], m[1, 0] * v[0] + m[1, 1] * v[1] + m[1, 2] * v[2], m[2, 0] * v[0] + m[2, 1] * v[1] + m[2, 2] * v[2]];

    private static double[] Solve3(double[,] m, double[] r)
    {
        var det = Det(m[0, 0], m[0, 1], m[0, 2], m[1, 0], m[1, 1], m[1, 2], m[2, 0], m[2, 1], m[2, 2]);
        if (Math.Abs(det) < 1e-300) throw new InvalidOperationException("Contato degenerado.");
        var x = new double[3];
        for (var k = 0; k < 3; k++)
        {
            var c = (double[,])m.Clone();
            for (var i = 0; i < 3; i++) c[i, k] = r[i];
            x[k] = Det(c[0, 0], c[0, 1], c[0, 2], c[1, 0], c[1, 1], c[1, 2], c[2, 0], c[2, 1], c[2, 2]) / det;
        }

        return x;
    }

    private static double Det(double a, double b, double c, double d, double e, double f, double g, double h, double i) =>
        a * (e * i - f * h) - b * (d * i - f * g) + c * (d * h - e * g);

    /// <summary>
    /// Tirante de sapata rígida na direção de a, pelo modelo de bielas com carga centrada: T = Nd·(a − ap)/(8·d),
    /// bielas do quarto do pilar (ap/4) ao quarto da sapata (a/4). Com tg θ &gt; 2 usa tg θ = 2 (22.3.1), a favor da
    /// segurança; null com tg θ &lt; 0,57, biela abatida demais para o modelo.
    /// </summary>
    public static double? Tie(double nd, double a, double ap, double d)
    {
        if (!(a > ap && ap > 0 && d > 0)) throw new ArgumentException("Exige a > ap > 0 e d > 0.");
        var arm = (a - ap) / 4;
        if (d / arm < 0.57) return null;
        return Math.Abs(nd) * (a - ap) / (8 * Math.Min(d, 2 * arm));
    }

    /// <summary>
    /// Compressão diagonal junto ao pilar (22.6.2.2 b e 19.5.3.1): τSd = FSd,red/(u0·d) ≤ τRd2 = 0,27·αv·fcd, com FSd
    /// reduzido da reação do solo sob o pilar (Nd·ap·bp/(a·b)).
    /// </summary>
    public static (double TauSd, double TauRd2) ColumnFaceShear(double nd, double a, double b, double ap, double bp, double d,
        ConcreteDesignParameters concrete)
    {
        var fsd = Math.Abs(nd) * (1 - ap * bp / (a * b));
        return (fsd / (2 * (ap + bp) * d), Slabs.Punching.TauRd2(concrete));
    }
}
