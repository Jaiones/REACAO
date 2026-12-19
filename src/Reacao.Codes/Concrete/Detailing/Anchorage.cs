namespace Reacao.Codes.Concrete.Detailing;

/// <summary>Extremidade da barra ancorada (9.4.2.5).</summary>
public enum AnchorageEnd
{
    /// <summary>Barra reta, sem gancho: α = 1,0.</summary>
    Straight,

    /// <summary>Barra tracionada com gancho, cobrimento normal ao gancho ≥ 3φ: α = 0,7.</summary>
    Hook,

    /// <summary>Barras transversais soldadas (9.4.2.2): α = 0,7.</summary>
    WeldedTransverse,

    /// <summary>Barras transversais soldadas e gancho com cobrimento ≥ 3φ: α = 0,5.</summary>
    HookAndWeldedTransverse,
}

/// <summary>
/// Ancoragem de armaduras passivas por aderência pela ABNT NBR 6118:2023: fbd = η1·η2·η3·fctd (9.3.2.1, η1 da Tabela 8.2,
/// fctd = 0,7·fct,m/γc), comprimento básico ℓb = (φ/4)·(fyd/fbd) ≥ 25φ (9.4.2.4) e necessário
/// ℓb,nec = α·ℓb·As,calc/As,ef ≥ ℓb,mín = máx(0,3·ℓb; 10φ; 100 mm) (9.4.2.5). Diâmetros e comprimentos em m.
/// shortcut: emendas por traspasse (9.5.2) ainda não.
/// </summary>
public static class Anchorage
{
    /// <param name="goodBond">Boa aderência (9.3.1): η2 = 1,0; má: 0,7.</param>
    public static double Fbd(double diameter, ConcreteDesignParameters concrete, double fyk = 500_000, bool goodBond = true)
    {
        var phiMm = diameter * 1000;
        var eta3 = phiMm < 32 ? 1.0 : (132 - phiMm) / 100;
        var fctd = 0.7 * concrete.Fctm / concrete.GammaC;
        return Beams.BeamCracking.Eta1(fyk) * (goodBond ? 1.0 : 0.7) * eta3 * fctd;
    }

    /// <summary>ℓb = (φ/4)·(fyd/fbd) ≥ 25φ (9.4.2.4).</summary>
    public static double Basic(double diameter, ConcreteDesignParameters concrete, double fyk = 500_000, bool goodBond = true,
        DesignSituation situation = DesignSituation.Normal) =>
        Math.Max(diameter / 4 * Nbr6118.Fyd(fyk, situation) / Fbd(diameter, concrete, fyk, goodBond), 25 * diameter);

    /// <summary>ℓb,nec = α·ℓb·As,calc/As,ef ≥ máx(0,3·ℓb; 10φ; 100 mm) (9.4.2.5).</summary>
    public static double Necessary(double diameter, ConcreteDesignParameters concrete, double asRequired, double asProvided,
        AnchorageEnd end = AnchorageEnd.Straight, double fyk = 500_000, bool goodBond = true)
    {
        if (!(asProvided > 0 && asRequired >= 0)) throw new ArgumentException("Exige As,ef > 0 e As,calc ≥ 0.");
        var lb = Basic(diameter, concrete, fyk, goodBond);
        var alpha = end switch
        {
            AnchorageEnd.Hook or AnchorageEnd.WeldedTransverse => 0.7,
            AnchorageEnd.HookAndWeldedTransverse => 0.5,
            _ => 1.0,
        };
        return Math.Max(alpha * lb * asRequired / asProvided, Math.Max(Math.Max(0.3 * lb, 10 * diameter), 0.100));
    }
}
