namespace Reacao.Codes.Concrete.Slabs;

/// <summary>Armadura passiva que falta numa seção de laje protendida no ELU, kN e m.</summary>
/// <param name="SigmaPd">Tensão de cálculo no cabo, kN/m².</param>
/// <param name="As">Armadura passiva tracionada pedida, m² (zero quando os cabos bastam).</param>
/// <param name="XOverD">x/d da linha neutra, pela altura útil da armadura passiva.</param>
/// <param name="Error">Motivo de a seção não fechar (biela esmagada ou x/d acima do limite de 14.6.4.3); nulo quando fecha.</param>
public sealed record PrestressedFlexure(double SigmaPd, double As, double XOverD, string? Error)
{
    public bool Ok => Error is null;
}

/// <summary>
/// Flexão no ELU de seção retangular de laje com cabos (ABNT NBR 6118:2023, 17.2.2 e 17.2.4.1). O momento de cálculo
/// já traz o hiperestático com γp e não traz o isostático, que vira a força Ap·σpd do cabo na seção resistente.
/// </summary>
public static class PrestressedSlabFlexure
{
    private const double MPa = 1000, GammaS = 1.15;

    /// <summary>
    /// Acréscimo de tensão no cabo não aderente na ruptura (17.2.2 c), kN/m²: 70 + fck/(100·ρp) até 420 MPa com vão/dp ≤ 35,
    /// 70 + fck/(300·ρp) até 210 MPa acima; ρp = Ap/(b·dp).
    /// </summary>
    public static double UnbondedIncrease(double fckMPa, double ap, double b, double dp, double spanOverDp)
    {
        var rho = ap / (b * dp);
        return MPa * (spanOverDp <= 35 ? Math.Min(70 + fckMPa / (100 * rho), 420) : Math.Min(70 + fckMPa / (300 * rho), 210));
    }

    /// <summary>
    /// Tensão de cálculo no cabo, kN/m²: não aderente, (σp∞ + Δσp)/γs (17.2.2 c, dividido pelo γs); aderente, fpyd,
    /// supondo o cabo escoado, o que o limite de x/d garante para os aços usuais. Sempre até fpyk/γs.
    /// </summary>
    public static double SigmaPd(bool bonded, double sigmaPInf, double increase, double fpyk) =>
        (bonded ? fpyk : Math.Min(sigmaPInf + increase, fpyk)) / GammaS;

    /// <summary>
    /// Armadura passiva para Md com o bloco retangular (17.2.2): C = Ap·σpd + As·fyd e, com y = λ·x,
    /// σc·b·y·(d − y/2) = Md − Ap·σpd·(dp − d). Cabo do lado comprimido entra com Ap = 0.
    /// </summary>
    public static PrestressedFlexure Design(double md, double b, double d, double dp, double ap, double sigmaPd,
        ConcreteDesignParameters concrete, double fyk = 500_000)
    {
        var fyd = fyk / GammaS;
        var sc = concrete.RectangleStress();
        var tp = ap * sigmaPd;
        var limit = concrete.FckMPa <= 50 ? 0.45 : 0.35;
        // Só os cabos: y pelo equilíbrio, e se o momento resistente basta não precisa de passiva.
        var yp = tp / (sc * b);
        if (tp * (dp - yp / 2) >= md)
            return new(sigmaPd, 0, yp / concrete.Lambda / d, yp / concrete.Lambda > limit * Math.Max(d, dp) ? "x/d acima do limite (14.6.4.3)" : null);
        var m = md - tp * (dp - d);
        var disc = d * d - 2 * m / (sc * b);
        if (disc < 0)
            return new(sigmaPd, double.NaN, double.NaN, "Biela comprimida esmagada: aumentar a espessura.");
        var y = d - Math.Sqrt(disc);
        var xd = y / concrete.Lambda / d;
        return new(sigmaPd, Math.Max(0, (sc * b * y - tp) / fyd), xd, xd > limit ? "x/d acima do limite (14.6.4.3)" : null);
    }
}

/// <summary>
/// Abertura de fissuras da protensão parcial (ELS-W, Tabela 13.4: wk ≤ 0,2 mm na frequente) com a armadura passiva: o
/// cabo não aderente entra como força externa, então a seção retangular trabalha à flexo-compressão no estádio II, αe = 15
/// (17.3.3.2), e σs vai ao <see cref="Beams.BeamCracking.Width"/>.
/// </summary>
public static class PrestressedSlabCracking
{
    private const double AlphaE = 15;

    /// <summary>Limite de wk da protensão parcial, m (Tabela 13.4).</summary>
    public const double PartialLimit = 0.2e-3;

    /// <summary>
    /// σs da armadura passiva no estádio II com força normal, kN/m²: N (compressão negativa) no meio da altura e M ≥ 0
    /// tracionando a face da armadura. Linha neutra x pelo equilíbrio de N e de M em torno do meio da altura, com
    /// σs = αe·σc·(d − x)/x. Zero quando a armadura fica comprimida ou a seção bruta não tem tração.
    /// </summary>
    public static double SteelStress(double b, double h, double d, double As, double n, double m)
    {
        if (!(b > 0 && h > 0 && d > 0 && d < h && As > 0))
            throw new ArgumentException("Exige b, h e As maiores que zero e d < h.");
        if (n / (b * h) + 6 * m / (b * h * h) <= 0)
            return 0;
        // Com σc = 1: Fc = b·x/2 (compressão), Fs = αe·As·(d − x)/x (tração).
        double Fc(double x) => b * x / 2;
        double Fs(double x) => AlphaE * As * (d - x) / x;
        double F(double x) => m * (Fs(x) - Fc(x)) - n * (Fc(x) * (h / 2 - x / 3) + Fs(x) * (d - h / 2));
        if (F(d) > 0)
            return 0;
        double lo = 1e-9 * d, hi = d;
        for (var i = 0; i < 200 && hi - lo > 1e-12; i++)
        {
            var mid = (lo + hi) / 2;
            if (F(mid) > 0)
                lo = mid;
            else
                hi = mid;
        }

        var xn = (lo + hi) / 2;
        // σc pelo momento (vale também com N = 0).
        var sigmaC = m / (Fc(xn) * (h / 2 - xn / 3) + Fs(xn) * (d - h / 2));
        return AlphaE * sigmaC * (d - xn) / xn;
    }
}
