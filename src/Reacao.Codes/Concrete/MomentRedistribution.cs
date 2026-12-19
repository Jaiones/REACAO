namespace Reacao.Codes.Concrete;

/// <summary>
/// Redistribuição de momentos e dutilidade pela ABNT NBR 6118:2023: limites de x/d e de δ em vigas e lajes (14.6.4.3)
/// e em placas (14.7.3.2), e as condições da análise plástica de placas por charneiras (14.7.4).
/// </summary>
public static class MomentRedistribution
{
    /// <summary>
    /// Maior x/d na seção cujo momento foi reduzido de M para δ·M: (δ − 0,44)/1,25 até C50 e (δ − 0,56)/1,25 acima.
    /// Sem redistribuição (δ = 1), os limites de dutilidade 0,45 e 0,35.
    /// </summary>
    public static double MaxNeutralAxisRatio(ConcreteDesignParameters concrete, double delta = 1)
    {
        var high = concrete.FckMPa > 50;
        if (delta >= 1) return high ? 0.35 : 0.45;
        if (delta < MinimumDelta()) throw new ArgumentOutOfRangeException(nameof(delta), delta, "δ abaixo de 0,75.");
        return (delta - (high ? 0.56 : 0.44)) / 1.25;
    }

    /// <summary>δ mínimo: 0,90 em estruturas de nós móveis e 0,75 nos demais casos, inclusive placas (14.6.4.3 e 14.7.3.2).</summary>
    public static double MinimumDelta(bool swayFrame = false) => swayFrame ? 0.90 : 0.75;

    /// <summary>Menor δ que a seção com x/d admite, sem passar do mínimo: δ = 1,25·x/d + 0,44 (ou 0,56 acima de C50).</summary>
    public static double SmallestDelta(ConcreteDesignParameters concrete, double xOverD, bool swayFrame = false) =>
        Math.Min(Math.Max(1.25 * xOverD + (concrete.FckMPa > 50 ? 0.56 : 0.44), MinimumDelta(swayFrame)), 1);

    /// <summary>x/d máximo para a análise plástica de placas sem verificar a rotação: 0,25 até C50 e 0,15 acima (14.7.4).</summary>
    public static double PlasticMaxNeutralAxisRatio(ConcreteDesignParameters concrete) => concrete.FckMPa > 50 ? 0.15 : 0.25;

    /// <summary>Razão mínima de 1,5 entre momento de borda (com continuidade e apoio indeslocável) e momento no vão em lajes retangulares pela análise plástica (14.7.4).</summary>
    public const double PlasticEdgeToSpanRatio = 1.5;
}
