namespace Reacao.Codes.Concrete.Beams;

/// <summary>Resultado da força cortante pelo modelo I. Forças em kN; armadura transversal em m²/m.</summary>
/// <param name="VRd2">Resistência das diagonais comprimidas.</param>
/// <param name="Vc">Parcela complementar do concreto.</param>
/// <param name="AswPerS">Armadura transversal adotada por metro (já com a mínima).</param>
/// <param name="AswPerSMin">Armadura transversal mínima por metro (17.4.1.1.1).</param>
/// <param name="CrushingOk">VSd ≤ VRd2; falso pede seção maior ou concreto melhor.</param>
public sealed record BeamShearResult(double VRd2, double Vc, double AswPerS, double AswPerSMin, bool CrushingOk);

/// <summary>
/// Força cortante em viga de concreto armado pelo modelo de cálculo I da ABNT NBR 6118:2023 (17.4.2.2): bielas a 45°,
/// Vc = Vc0 na flexão simples, estribos com fywd limitado a 435 MPa e taxa mínima 0,2·fct,m/fywk (17.4.1.1.1).
/// Unidades kN e m. shortcut: só flexão simples (sem flexo-tração nem flexo-compressão) e modelo I; o modelo II entra
/// quando a fachada de dimensionamento pedir.
/// </summary>
public static class BeamShear
{
    /// <param name="bw">Menor largura da alma ao longo de d.</param>
    /// <param name="d">Altura útil.</param>
    /// <param name="vsd">Força cortante de cálculo (valor absoluto, kN).</param>
    /// <param name="fywk">Escoamento do estribo, kN/m² (CA-50: 500 000; CA-60: 600 000).</param>
    /// <param name="alphaDeg">Inclinação do estribo, 45° a 90°.</param>
    public static BeamShearResult ModelI(double bw, double d, double vsd, ConcreteDesignParameters concrete,
        double fywk = 500_000, double alphaDeg = 90, DesignSituation situation = DesignSituation.Normal)
    {
        if (!(bw > 0 && d > 0)) throw new ArgumentException("bw e d devem ser maiores que zero.");
        if (!(alphaDeg >= 45 && alphaDeg <= 90)) throw new ArgumentOutOfRangeException(nameof(alphaDeg), "O estribo vai de 45° a 90° (17.4.2.2).");
        vsd = Math.Abs(vsd);
        var fck = concrete.FckMPa;
        var alpha = alphaDeg * Math.PI / 180;

        var vRd2 = 0.27 * (1 - fck / 250) * concrete.Fcd * bw * d;
        var fctm = 1000 * (fck <= 50 ? 0.3 * Math.Pow(fck, 2.0 / 3) : 2.12 * Math.Log(1 + 0.1 * (fck + 8)));
        var vc = 0.6 * (0.7 * fctm / concrete.GammaC) * bw * d;
        var fywd = Math.Min(Nbr6118.Fyd(fywk, situation), 435_000);
        var required = Math.Max(vsd - vc, 0) / (0.9 * d * fywd * (Math.Sin(alpha) + Math.Cos(alpha)));
        var min = 0.2 * fctm / fywk * bw * Math.Sin(alpha);
        return new BeamShearResult(vRd2, vc, Math.Max(required, min), min, vsd <= vRd2);
    }
}
