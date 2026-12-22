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
    /// <summary>Rígida quando h ≥ (a − ap)/3 nas duas direções (22.6.1).</summary>
    public static bool IsRigid(double a, double b, double ap, double bp, double h) => h >= (a - ap) / 3 && h >= (b - bp) / 3;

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
    /// Contato mínimo (por exemplo 2/3 da base) é critério de projeto geotécnico e fica com quem chama.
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
    /// (ea, eb) = (Ma/N, Mb/N) a partir do centro. Resolvido por Newton numa malha de <paramref name="cells"/> × cells
    /// (minimiza a energia convexa ∫½·max(0, σ)² − p·(N, N·ea, N·eb)). Devolve a maior pressão, num canto, e a fração
    /// da base em contato; null se a resultante cai fora da base. Os momentos de <see cref="SoilPressure"/>: Ma no plano
    /// de a.
    /// </summary>
    public static (double Max, double ContactRatio)? SoilPressureBiaxial(double n, double ma, double mb, double a, double b,
        int cells = 200)
    {
        if (!(n > 0 && a > 0 && b > 0 && cells >= 10)) throw new ArgumentException("Exige N, a e b maiores que zero.");
        var (ea, eb) = (Math.Abs(ma) / n, Math.Abs(mb) / n);
        if (ea >= a / 2 || eb >= b / 2) return null;
        if (SoilPressure(n, ma, mb, a, b) is { } whole) return (whole.Max, 1); // toda a base em contato: solução fechada
        var (dx, dy) = (a / cells, b / cells);
        var dA = dx * dy;
        var target = new[] { n, n * ea, n * eb };
        // Partida: a solução linear da sapata toda em contato.
        var p = new[] { n / (a * b), 12 * n * ea / (b * a * a * a), 12 * n * eb / (a * b * b * b) };

        double Energy(double[] q)
        {
            var e = 0.0;
            for (var i = 0; i < cells; i++)
            for (var j = 0; j < cells; j++)
            {
                var sigma = q[0] + q[1] * (-a / 2 + (i + 0.5) * dx) + q[2] * (-b / 2 + (j + 0.5) * dy);
                if (sigma > 0) e += 0.5 * sigma * sigma * dA;
            }

            return e - q[0] * target[0] - q[1] * target[1] - q[2] * target[2];
        }

        for (var iteration = 0; iteration < 100; iteration++)
        {
            var g = new double[3];
            var h = new double[3, 3];
            var contact = 0;
            for (var i = 0; i < cells; i++)
            for (var j = 0; j < cells; j++)
            {
                ReadOnlySpan<double> v = [1, -a / 2 + (i + 0.5) * dx, -b / 2 + (j + 0.5) * dy];
                var sigma = p[0] + p[1] * v[1] + p[2] * v[2];
                if (sigma <= 0) continue;
                contact++;
                for (var r = 0; r < 3; r++)
                {
                    g[r] += sigma * v[r] * dA;
                    for (var c = 0; c < 3; c++) h[r, c] += v[r] * v[c] * dA;
                }
            }

            for (var r = 0; r < 3; r++) g[r] -= target[r];
            // Resíduo relativo: força e momentos equilibrados a 1e-8 (a malha discreta não desce muito além disso).
            var residual = Math.Max(Math.Abs(g[0]) / n, Math.Max(Math.Abs(g[1]) / (n * a), Math.Abs(g[2]) / (n * b)));
            var result = (p[0] + p[1] * a / 2 + p[2] * b / 2, (double)contact / (cells * cells));
            if (residual < 1e-8)
                return result;

            var step = Solve3(h, g);
            var e0 = Energy(p);
            var moved = false;
            for (var t = 1.0; t > 1e-6 && !moved; t /= 2)
            {
                double[] trial = [p[0] - t * step[0], p[1] - t * step[1], p[2] - t * step[2]];
                if (Energy(trial) < e0) { p = trial; moved = true; }
            }

            // Sem descida possível, o ponto é o mínimo na precisão da malha: aceita se o equilíbrio fecha a 0,1 %.
            if (!moved)
                return residual < 1e-3 ? result : throw new InvalidOperationException("A pressão no solo não convergiu.");
        }

        throw new InvalidOperationException("A pressão no solo não convergiu.");
    }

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
