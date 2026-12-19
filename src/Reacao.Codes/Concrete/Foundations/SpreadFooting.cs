namespace Reacao.Codes.Concrete.Foundations;

/// <summary>
/// Sapata isolada com pilar centrado pela ABNT NBR 6118:2023 (22.6): classificação rígida ou flexível (22.6.1),
/// tensões no solo com distribuição plana (sapata rígida), tirantes do modelo de bielas em cada direção (22.6.3 com
/// 22.3) e compressão diagonal junto ao pilar pelo τRd2 de 19.5.3.1 (22.6.2.2 b). Unidades kN e m.
/// shortcut: sapata flexível (punção pela 19.5 e flexão de placa) fica com <see cref="Slabs.Punching"/> e com a análise
/// em casca; sapatas associadas e de divisa não.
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
