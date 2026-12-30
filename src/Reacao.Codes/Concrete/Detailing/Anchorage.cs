using Reacao.Catalogs.Materials;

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
/// Sem fyk, o aço sai da bitola (<see cref="ReinforcingSteels.Of"/>): CA-60, com η1 = 1,00, no φ 5; CA-50 nas demais.
/// </summary>
public static class Anchorage
{
    /// <param name="goodBond">Boa aderência (9.3.1): η2 = 1,0; má: 0,7.</param>
    public static double Fbd(double diameter, ConcreteDesignParameters concrete, double? fyk = null, bool goodBond = true)
    {
        var phiMm = diameter * 1000;
        var eta3 = phiMm < 32 ? 1.0 : (132 - phiMm) / 100;
        var fctd = 0.7 * concrete.Fctm / concrete.GammaC;
        return Beams.BeamCracking.Eta1(fyk ?? ReinforcingSteels.Of(diameter).Fyk) * (goodBond ? 1.0 : 0.7) * eta3 * fctd;
    }

    /// <summary>ℓb = (φ/4)·(fyd/fbd) ≥ 25φ (9.4.2.4).</summary>
    public static double Basic(double diameter, ConcreteDesignParameters concrete, double? fyk = null, bool goodBond = true,
        DesignSituation situation = DesignSituation.Normal) =>
        Math.Max(diameter / 4 * Nbr6118.Fyd(fyk ?? ReinforcingSteels.Of(diameter).Fyk, situation) / Fbd(diameter, concrete, fyk, goodBond), 25 * diameter);

    /// <summary>
    /// α médio de <paramref name="bars"/> barras com gancho (9.4.2.5): 0,7 só com cobrimento de 3φ ou mais no plano normal ao do
    /// gancho; as <paramref name="corners"/> encostadas na lateral, a <paramref name="sideCover"/> dela, ficam com 1,0 abaixo disso.
    /// </summary>
    public static double HookAlpha(double diameter, double sideCover, int bars, int corners) =>
        sideCover >= 3 * diameter - 1e-9 ? 0.7 : bars / (Math.Min(corners, bars) + Math.Max(bars - corners, 0) / 0.7);

    /// <summary>ℓb,nec = α·ℓb·As,calc/As,ef ≥ máx(0,3·ℓb; 10φ; 100 mm) (9.4.2.5).</summary>
    /// <param name="hookAlpha">α do gancho (<see cref="HookAlpha"/>).</param>
    public static double Necessary(double diameter, ConcreteDesignParameters concrete, double asRequired, double asProvided,
        AnchorageEnd end = AnchorageEnd.Straight, double? fyk = null, bool goodBond = true, double hookAlpha = 0.7)
    {
        if (!(asProvided > 0 && asRequired >= 0)) throw new ArgumentException("Exige As,ef > 0 e As,calc ≥ 0.");
        var lb = Basic(diameter, concrete, fyk, goodBond);
        var alpha = end switch
        {
            AnchorageEnd.Hook => hookAlpha,
            AnchorageEnd.WeldedTransverse => 0.7,
            AnchorageEnd.HookAndWeldedTransverse => 0.5,
            _ => 1.0,
        };
        return Math.Max(alpha * lb * asRequired / asProvided, Math.Max(Math.Max(0.3 * lb, 10 * diameter), 0.100));
    }
}
