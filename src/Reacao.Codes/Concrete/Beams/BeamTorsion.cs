namespace Reacao.Codes.Concrete.Beams;

/// <summary>Torção pura em seção retangular cheia. Momentos em kN·m, comprimentos em m, áreas em m² e m²/m.</summary>
/// <param name="He">Espessura da parede equivalente.</param>
/// <param name="Ae">Área limitada pela linha média da parede equivalente.</param>
/// <param name="Ue">Perímetro de Ae.</param>
/// <param name="TRd2">Resistência das diagonais comprimidas.</param>
/// <param name="A90PerS">Estribo de torção por metro, área de um ramo (já com a mínima).</param>
/// <param name="Asl">Armadura longitudinal de torção total, distribuída no perímetro ue (já com a mínima).</param>
/// <param name="CrushingOk">TSd ≤ TRd2.</param>
public sealed record BeamTorsionResult(double He, double Ae, double Ue, double TRd2, double A90PerS, double Asl, bool CrushingOk);

/// <summary>
/// Torção uniforme em viga retangular cheia pela ABNT NBR 6118:2023 (17.5.1): seção vazada equivalente (17.5.1.4.1),
/// TRd2 (17.5.1.5), estribos e barras longitudinais (17.5.1.6), taxas mínimas (17.5.1.2) e a interação com a força
/// cortante (17.7.2.2). Unidades kN e m. shortcut: só seção retangular cheia; T, L e vazadas entram com a seção T.
/// </summary>
public static class BeamTorsion
{
    /// <param name="c1">Distância do eixo da barra longitudinal do canto à face lateral.</param>
    /// <param name="tsd">Momento de torção de cálculo (valor absoluto).</param>
    /// <param name="thetaDeg">Inclinação das bielas, 30° a 45°; com o modelo I da cortante, 45° (17.7.2.1).</param>
    public static BeamTorsionResult Design(double bw, double h, double c1, double tsd, ConcreteDesignParameters concrete,
        double thetaDeg = 45, double fywk = 500_000, double fyk = 500_000, DesignSituation situation = DesignSituation.Normal)
    {
        if (!(bw > 0 && h > 0 && c1 > 0 && 2 * c1 < bw)) throw new ArgumentException("Exige bw, h e c1 positivos e 2·c1 < bw.");
        if (!(thetaDeg >= 30 && thetaDeg <= 45)) throw new ArgumentOutOfRangeException(nameof(thetaDeg), "A biela vai de 30° a 45° (17.5.1.1).");
        tsd = Math.Abs(tsd);
        var theta = thetaDeg * Math.PI / 180;
        var fck = concrete.FckMPa;

        // 17.5.1.4.1: he = A/u; se A/u < 2·c1, he = A/u ≤ bw − 2·c1 e Ae pelos eixos das barras do canto.
        var aOverU = bw * h / (2 * (bw + h));
        double he, ae, ue;
        if (aOverU >= 2 * c1)
        {
            he = aOverU;
            ae = (bw - he) * (h - he);
            ue = 2 * (bw - he + h - he);
        }
        else
        {
            he = Math.Min(aOverU, bw - 2 * c1);
            ae = (bw - 2 * c1) * (h - 2 * c1);
            ue = 2 * (bw - 2 * c1 + h - 2 * c1);
        }

        var tRd2 = 0.5 * (1 - fck / 250) * concrete.Fcd * ae * he * Math.Sin(2 * theta);
        var fywd = Math.Min(Nbr6118.Fyd(fywk, situation), 435_000);
        var fyd = Math.Min(Nbr6118.Fyd(fyk, situation), 435_000);
        var a90 = tsd / (fywd * 2 * ae / Math.Tan(theta));
        var asl = tsd * ue / (2 * ae * fyd * Math.Tan(theta));

        // 17.5.1.2: ρsl = Asl/(he·ue) e ρsw = Asw/(bw·s) ≥ 0,2·fct,m/fywk (fywk ≤ 500 MPa); Asw aqui é um ramo.
        var fctm = 1000 * (fck <= 50 ? 0.3 * Math.Pow(fck, 2.0 / 3) : 2.12 * Math.Log(1 + 0.1 * (fck + 8)));
        var rhoMin = 0.2 * fctm / Math.Min(fywk, 500_000);
        return new BeamTorsionResult(he, ae, ue, tRd2, Math.Max(a90, rhoMin * bw), Math.Max(asl, rhoMin * he * ue), tsd <= tRd2);
    }

    /// <summary>Compressão diagonal com cortante e torção juntas: VSd/VRd2 + TSd/TRd2 ≤ 1 (17.7.2.2), com o mesmo θ.</summary>
    public static double StrutUtilization(double vsd, double vRd2, double tsd, double tRd2) =>
        Math.Abs(vsd) / vRd2 + Math.Abs(tsd) / tRd2;
}
