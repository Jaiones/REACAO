namespace Reacao.Codes.Concrete.Beams;

/// <summary>Torção pura em seção retangular cheia. Momentos em kN·m, comprimentos em m, áreas em m² e m²/m.</summary>
/// <param name="He">Espessura da parede equivalente.</param>
/// <param name="Ae">Área limitada pela linha média da parede equivalente.</param>
/// <param name="Ue">Perímetro de Ae.</param>
/// <param name="TRd2">Resistência das diagonais comprimidas.</param>
/// <param name="A90PerS">Estribo de torção por metro, área de um ramo, sem a mínima, que vale para a soma dos ramos (<see cref="BeamShearResult.Hoops"/>).</param>
/// <param name="Asl">Armadura longitudinal de torção total, distribuída no perímetro ue (já com a mínima).</param>
/// <param name="CrushingOk">TSd ≤ TRd2.</param>
public sealed record BeamTorsionResult(double He, double Ae, double Ue, double TRd2, double A90PerS, double Asl, bool CrushingOk);

/// <summary>
/// Torção uniforme em viga retangular cheia pela ABNT NBR 6118:2023 (17.5.1): seção vazada equivalente (17.5.1.4.1),
/// TRd2 (17.5.1.5), estribos e barras longitudinais (17.5.1.6), taxas mínimas (17.5.1.2) e a interação com a força
/// cortante (17.7.2.2). Unidades kN e m; a seção circular cheia sai de <see cref="Circular"/>. Seções T e L como composição de retângulos (17.5.1.4.2). shortcut: seções vazadas (17.5.1.4.3) ainda não.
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

        return Tube(he, ae, ue, tsd, concrete, theta, fywk, fyk, situation);
    }

    /// <summary>Seção circular cheia: a mesma vazada equivalente de 17.5.1.4.1, com A/u = D/4 e a linha média num círculo; bielas a 45°.</summary>
    /// <param name="c1">Distância do eixo das barras longitudinais à face.</param>
    public static BeamTorsionResult Circular(double diameter, double c1, double tsd, ConcreteDesignParameters concrete)
    {
        if (!(c1 > 0 && 2 * c1 < diameter)) throw new ArgumentException("Exige c1 positivo e 2·c1 < D.");
        var he = Math.Min(diameter / 4, diameter - 2 * c1);
        var middle = diameter - (diameter / 4 >= 2 * c1 ? he : 2 * c1);
        return Tube(he, Math.PI * middle * middle / 4, Math.PI * middle, Math.Abs(tsd), concrete, Math.PI / 4, 500_000, 500_000, DesignSituation.Normal);
    }

    private static BeamTorsionResult Tube(double he, double ae, double ue, double tsd, ConcreteDesignParameters concrete, double theta,
        double fywk, double fyk, DesignSituation situation)
    {
        var fck = concrete.FckMPa;
        var tRd2 = 0.5 * (1 - fck / 250) * concrete.Fcd * ae * he * Math.Sin(2 * theta);
        var fywd = Math.Min(Nbr6118.Fyd(fywk, situation), 435_000);
        var fyd = Math.Min(Nbr6118.Fyd(fyk, situation), 435_000);
        var a90 = tsd / (fywd * 2 * ae / Math.Tan(theta));
        var asl = tsd * ue / (2 * ae * fyd * Math.Tan(theta));

        // 17.5.1.2: ρsl = Asl/(he·ue) e ρsw = Asw/(bw·s) ≥ 0,2·fct,m/fywk (fywk ≤ 500 MPa).
        // A do estribo entra na soma com a cortante (BeamShearResult.Hoops): Asw é o estribo inteiro, e não um ramo.
        var fctm = concrete.Fctm;
        var rhoMin = 0.2 * fctm / Math.Min(fywk, 500_000);
        return new BeamTorsionResult(he, ae, ue, tRd2, a90, Math.Max(asl, rhoMin * he * ue), tsd <= tRd2);
    }

    /// <summary>
    /// Torção abaixo da qual ela não muda a resistência à cortante e à flexão, kN·m: um quarto da que fissura a seção cheia
    /// (ACI 318-19, 22.7.1.1 e 22.7.4.1: φ·0,083·√f'c·Acp²/pcp, com φ = 0,75).
    /// </summary>
    public static double Threshold(double bw, double h, ConcreteDesignParameters concrete) =>
        0.75 * 83 * Math.Sqrt(concrete.FckMPa) * bw * h * bw * h / (2 * (bw + h));

    /// <summary>
    /// Seção composta de retângulos (17.5.1.4.2): TSd repartido pela rigidez, TSdi = TSd·ai³·bi/Σa³·b, com ai o lado menor
    /// e bi o maior; cada retângulo é dimensionado isolado por <see cref="Design"/>.
    /// </summary>
    public static double[] Share(double tsd, params (double Width, double Height)[] rectangles)
    {
        if (rectangles.Length == 0 || rectangles.Any(r => !(r.Width > 0 && r.Height > 0)))
            throw new ArgumentException("Exige ao menos um retângulo com lados positivos.");
        var k = rectangles.Select(r => Math.Pow(Math.Min(r.Width, r.Height), 3) * Math.Max(r.Width, r.Height)).ToArray();
        var sum = k.Sum();
        return k.Select(ki => tsd * ki / sum).ToArray();
    }

    /// <summary>
    /// Retângulos de uma viga T para <see cref="Share"/>: a alma bw × h e as duas abas (bf − bw)/2 × hf. Para L, passe a
    /// aba única direto a Share.
    /// </summary>
    public static (double Width, double Height)[] TeeRectangles(double bf, double hf, double bw, double h)
    {
        if (!(bf >= bw && bw > 0 && hf > 0 && hf < h)) throw new ArgumentException("Exige bf ≥ bw > 0 e 0 < hf < h.");
        var wing = (bf - bw) / 2;
        return wing > 0 ? [(bw, h), (wing, hf), (wing, hf)] : [(bw, h)];
    }

    /// <summary>Compressão diagonal com cortante e torção juntas: VSd/VRd2 + TSd/TRd2 ≤ 1 (17.7.2.2), com o mesmo θ.</summary>
    public static double StrutUtilization(double vsd, double vRd2, double tsd, double tRd2) =>
        Math.Abs(vsd) / vRd2 + Math.Abs(tsd) / tRd2;
}
