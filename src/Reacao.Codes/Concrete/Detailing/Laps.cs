namespace Reacao.Codes.Concrete.Detailing;

/// <summary>
/// Emendas por traspasse de barras isoladas pela ABNT NBR 6118:2023 (9.5.2): proporção máxima de barras tracionadas
/// emendadas na mesma seção (Tabela 9.3), comprimento de traspasse tracionado ℓ0t = α0t·ℓb,nec ≥ ℓ0t,mín com α0t da
/// Tabela 9.4 (9.5.2.2) e comprimido ℓ0c = ℓb,nec ≥ ℓ0c,mín (9.5.2.3). Comprimentos em m.
/// </summary>
public static class Laps
{
    /// <summary>
    /// α0t da Tabela 9.4 pela porcentagem de barras emendadas na mesma seção, pela coluna igual ou imediatamente acima
    /// (sem interpolar): ≤ 20 % 1,2; 25 % 1,4; 33 % 1,6; 50 % 1,8; acima 2,0.
    /// </summary>
    public static double Alpha0t(double percentSpliced) => percentSpliced switch
    {
        <= 20 => 1.2,
        <= 25 => 1.4,
        <= 33 => 1.6,
        <= 50 => 1.8,
        _ => 2.0,
    };

    /// <summary>
    /// Proporção máxima de barras tracionadas emendadas na mesma seção (Tabela 9.3), %: alta aderência 100 % em uma
    /// camada e 50 % em mais; lisas 50 % (φ &lt; 16 mm) e 25 % (φ ≥ 16 mm) com carga estática, 25 % com dinâmica.
    /// </summary>
    public static double MaxSplicedPercent(bool ribbed, bool singleLayer = true, double diameter = 0.010, bool dynamic = false) =>
        ribbed ? (singleLayer ? 100 : 50) : dynamic || diameter >= 0.016 ? 25 : 50;

    /// <summary>
    /// ℓ0t = α0t·ℓb,nec ≥ máx(0,3·α0t·ℓb; 15φ; 200 mm), mais a distância livre entre as barras quando passar de 4φ
    /// (9.5.2.2.2).
    /// </summary>
    public static double Tension(double diameter, ConcreteDesignParameters concrete, double percentSpliced, double asRequired,
        double asProvided, double clearDistance = 0, double fyk = 500_000, bool goodBond = true)
    {
        var a = Alpha0t(percentSpliced);
        var lb = Anchorage.Basic(diameter, concrete, fyk, goodBond);
        var lbNec = Anchorage.Necessary(diameter, concrete, asRequired, asProvided, AnchorageEnd.Straight, fyk, goodBond);
        var l0 = Math.Max(a * lbNec, Math.Max(Math.Max(0.3 * a * lb, 15 * diameter), 0.200));
        return clearDistance > 4 * diameter ? l0 + clearDistance : l0;
    }

    /// <summary>ℓ0c = ℓb,nec ≥ máx(0,6·ℓb; 15φ; 200 mm) (9.5.2.3).</summary>
    public static double Compression(double diameter, ConcreteDesignParameters concrete, double asRequired, double asProvided,
        double fyk = 500_000, bool goodBond = true)
    {
        var lb = Anchorage.Basic(diameter, concrete, fyk, goodBond);
        var lbNec = Anchorage.Necessary(diameter, concrete, asRequired, asProvided, AnchorageEnd.Straight, fyk, goodBond);
        return Math.Max(lbNec, Math.Max(Math.Max(0.6 * lb, 15 * diameter), 0.200));
    }
}
