namespace Reacao.Codes.Concrete.Beams;

/// <summary>Domínio de deformação no ELU (NBR 6118:2023, Figura 17.1).</summary>
public enum StrainDomain { Two, Three, Four }

/// <summary>Resultado do dimensionamento à flexão simples. Áreas em m², profundidades em m.</summary>
/// <param name="As">Armadura de tração adotada (já com a mínima).</param>
/// <param name="AsCompression">Armadura de compressão (zero com armadura simples).</param>
/// <param name="AsRequired">Armadura de tração pelo cálculo, antes da mínima.</param>
/// <param name="AsMin">Armadura mínima de tração (17.3.5.2.1).</param>
/// <param name="X">Profundidade da linha neutra.</param>
/// <param name="XLimit">Limite de dutilidade de x (14.6.4.3).</param>
/// <param name="Domain">Domínio de deformação com o x adotado.</param>
/// <param name="ExceedsMaximum">As + As' passa de 4 % de Ac (17.3.5.2.4): a seção precisa crescer.</param>
public sealed record BeamFlexureResult(double As, double AsCompression, double AsRequired, double AsMin, double X, double XLimit,
    StrainDomain Domain, bool ExceedsMaximum)
{
    public bool DoubleReinforced => AsCompression > 0;
}

/// <summary>
/// Flexão simples de viga retangular de concreto armado pela ABNT NBR 6118:2023 (etapa C2), com o retângulo
/// equivalente de tensões (17.2.2 e), os limites de dutilidade de x/d (14.6.4.3, sem redistribuição), armadura dupla
/// quando x passa do limite (17.2.3), armadura mínima pelo momento mínimo com a taxa absoluta de 0,15 % (17.3.5.2.1) e
/// o máximo de 4 % de Ac (17.3.5.2.4). Unidades kN e m; Es = 210 GPa (8.3.5).
/// shortcut: sem trilha de cálculo (ADR 0019) nem seção T; entram com a fachada de dimensionamento.
/// </summary>
public static class RectangularBeamFlexure
{
    private const double Es = 210e6;

    /// <param name="bw">Largura da alma.</param>
    /// <param name="h">Altura total.</param>
    /// <param name="d">Altura útil.</param>
    /// <param name="dCompression">Distância d' do centro da armadura de compressão à borda comprimida.</param>
    /// <param name="md">Momento de cálculo (valor absoluto, kN·m).</param>
    /// <param name="concrete">Parâmetros do concreto (fck e γc).</param>
    /// <param name="fyk">Resistência característica do aço, kN/m² (CA-50: 500 000).</param>
    public static BeamFlexureResult Design(double bw, double h, double d, double dCompression, double md,
        ConcreteDesignParameters concrete, double fyk = 500_000, DesignSituation situation = DesignSituation.Normal)
    {
        if (!(bw > 0 && h > 0 && d > 0 && d < h && dCompression > 0 && dCompression < d))
            throw new ArgumentException("Dimensões inválidas: exige bw, h > 0 e 0 < d' < d < h.");
        md = Math.Abs(md);
        var fyd = Nbr6118.Fyd(fyk, situation);
        var xLimit = (concrete.FckMPa <= 50 ? 0.45 : 0.35) * d;

        var (asReq, asComp, x) = Solve(bw, d, dCompression, md, concrete, fyd, xLimit);
        var asMin = MinimumSteel(bw, h, d, concrete, fyd);
        var As = Math.Max(asReq, asMin);
        return new BeamFlexureResult(As, asComp, asReq, asMin, x, xLimit, DomainOf(x, d, concrete, fyd), As + asComp > 0.04 * bw * h);
    }

    /// <summary>
    /// <see cref="Design"/> para laje, muro e escada, que não detalham armadura de compressão: recusa o momento que passa
    /// do limite de x/d (14.6.4.3), em vez de devolver só a tração como se bastasse.
    /// </summary>
    /// <exception cref="ArgumentException">O momento pede armadura de compressão.</exception>
    public static BeamFlexureResult DesignSingly(double bw, double h, double d, double md, ConcreteDesignParameters concrete, double fyk = 500_000)
    {
        var limit = (concrete.FckMPa <= 50 ? 0.45 : 0.35) * d;
        var (_, compression, _) = Solve(bw, d, Math.Min(h - d, 0.5 * limit), Math.Abs(md), concrete, Nbr6118.Fyd(fyk), limit);
        return compression > 0
            ? throw new ArgumentException($"O momento de {Math.Abs(md).ToString("0.0", System.Globalization.CultureInfo.GetCultureInfo("pt-BR"))} kN·m pede armadura de compressão (14.6.4.3) com h = {Math.Round(h * 100, 1).ToString(System.Globalization.CultureInfo.GetCultureInfo("pt-BR"))} cm: aumente a espessura.")
            : Design(bw, h, d, h - d, md, concrete, fyk);
    }

    /// <summary>Domínio pela deformação do aço tracionado com o concreto em εcu (Figura 17.1).</summary>
    internal static StrainDomain DomainOf(double x, double d, ConcreteDesignParameters concrete, double fyd)
    {
        var eps = concrete.EpsCu * (d - x) / x;
        return x <= 0 || eps >= 0.010 ? StrainDomain.Two : eps >= fyd / Es ? StrainDomain.Three : StrainDomain.Four;
    }

    /// <summary>
    /// Armadura mínima de tração: a do momento mínimo 0,8·W0·fctk,sup, com fctk,sup = 1,3·fct,m (8.2.5), e nunca menos
    /// que 0,15 % de Ac.
    /// </summary>
    public static double MinimumSteel(double bw, double h, double d, ConcreteDesignParameters concrete, double fyd)
    {
        var mdMin = 0.8 * bw * h * h / 6 * 1.3 * concrete.Fctm;
        var lambdaX = LambdaX(bw, d, mdMin, concrete.RectangleStress());
        return Math.Max(mdMin / (fyd * (d - lambdaX / 2)), 0.0015 * bw * h);
    }

    private static (double As, double AsCompression, double X) Solve(double bw, double d, double d2, double md,
        ConcreteDesignParameters c, double fyd, double xLimit)
    {
        var sigma = c.RectangleStress();
        var lambda = c.Lambda;
        var disc = d * d - 2 * md / (sigma * bw);
        if (disc >= 0)
        {
            var lambdaX = d - Math.Sqrt(disc);
            var x = lambdaX / lambda;
            if (x <= xLimit)
                return (md / (fyd * (d - lambdaX / 2)), 0, x);
        }

        // Armadura dupla: concreto até o limite de x, o resto do momento num binário de aço (17.2.3).
        var yLim = lambda * xLimit;
        var m1 = sigma * bw * yLim * (d - yLim / 2);
        var dm = md - m1;
        var sigmaComp = Math.Min(Es * c.EpsCu * (xLimit - d2) / xLimit, fyd);
        if (!(sigmaComp > 0))
            throw new ArgumentException("d' maior que a linha neutra limite: a armadura de compressão não trabalha.");
        var asComp = dm / (sigmaComp * (d - d2));
        return (m1 / (fyd * (d - yLim / 2)) + dm / (fyd * (d - d2)), asComp, xLimit);
    }

    private static double LambdaX(double bw, double d, double md, double sigma) =>
        d - Math.Sqrt(d * d - 2 * md / (sigma * bw));
}
