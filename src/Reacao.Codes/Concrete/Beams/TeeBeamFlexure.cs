namespace Reacao.Codes.Concrete.Beams;

/// <summary>
/// Flexão simples de viga T de concreto armado com a mesa comprimida (ABNT NBR 6118:2023, 17.2.1 e 17.2.2). Se o
/// retângulo de tensões cabe na mesa (λ·x ≤ hf), é a viga retangular de largura bf; senão, as abas (bf − bw)·hf levam
/// αc·ηc·fcd e a alma resolve o resto como retangular, com armadura dupla se passar do limite de x. Armadura mínima
/// pelo momento mínimo com o W0 da seção T e 0,15 % da área (17.3.5.2.1). Unidades kN e m.
/// A largura colaborante bf (14.6.2.2) vem de quem chama. Com momento negativo (mesa tracionada) use a retangular bw.
/// </summary>
public static class TeeBeamFlexure
{
    public static BeamFlexureResult Design(double bf, double hf, double bw, double h, double d, double dCompression, double md,
        ConcreteDesignParameters concrete, double fyk = 500_000, DesignSituation situation = DesignSituation.Normal)
    {
        if (!(bf >= bw && bw > 0 && hf > 0 && hf < h))
            throw new ArgumentException("Exige bf ≥ bw > 0 e 0 < hf < h.");
        md = Math.Abs(md);
        var fyd = Nbr6118.Fyd(fyk, situation);
        var area = bw * h + (bf - bw) * hf;
        var (asReq, asComp, x, xLimit) = Solve(bf, hf, bw, h, d, dCompression, md, concrete, fyk, situation, fyd);
        var asMin = MinimumSteel(bf, hf, bw, h, d, dCompression, concrete, fyk, situation, fyd, area);
        var As = Math.Max(asReq, asMin);
        return new BeamFlexureResult(As, asComp, asReq, asMin, x, xLimit,
            RectangularBeamFlexure.DomainOf(x, d, concrete, fyd), As + asComp > 0.04 * area);
    }

    private static (double As, double AsComp, double X, double XLimit) Solve(double bf, double hf, double bw, double h, double d,
        double d2, double md, ConcreteDesignParameters c, double fyk, DesignSituation situation, double fyd)
    {
        var sigma = c.RectangleStress();
        var disc = d * d - 2 * md / (sigma * bf);
        if (disc >= 0 && d - Math.Sqrt(disc) <= hf)
        {
            var r = RectangularBeamFlexure.Design(bf, h, d, d2, md, c, fyk, situation);
            return (r.AsRequired, r.AsCompression, r.X, r.XLimit);
        }

        var flangeForce = sigma * (bf - bw) * hf;
        var web = RectangularBeamFlexure.Design(bw, h, d, d2, md - flangeForce * (d - hf / 2), c, fyk, situation);
        return (flangeForce / fyd + web.AsRequired, web.AsCompression, web.X, web.XLimit);
    }

    /// <summary>Momento mínimo 0,8·W0·fctk,sup com W0 da seção T bruta na fibra de baixo (tracionada), e 0,15 % da área.</summary>
    private static double MinimumSteel(double bf, double hf, double bw, double h, double d, double d2, ConcreteDesignParameters c,
        double fyk, DesignSituation situation, double fyd, double area)
    {
        var yTop = (bf * hf * hf / 2 + bw * (h - hf) * (hf + (h - hf) / 2)) / area;
        var inertia = bf * Math.Pow(hf, 3) / 12 + bf * hf * Math.Pow(yTop - hf / 2, 2)
            + bw * Math.Pow(h - hf, 3) / 12 + bw * (h - hf) * Math.Pow(hf + (h - hf) / 2 - yTop, 2);
        var fck = c.FckMPa;
        var fctm = 1000 * (fck <= 50 ? 0.3 * Math.Pow(fck, 2.0 / 3) : 2.12 * Math.Log(1 + 0.1 * (fck + 8)));
        var mdMin = 0.8 * inertia / (h - yTop) * 1.3 * fctm;
        return Math.Max(Solve(bf, hf, bw, h, d, d2, mdMin, c, fyk, situation, fyd).As, 0.0015 * area);
    }
}
