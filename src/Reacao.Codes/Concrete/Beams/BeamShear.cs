namespace Reacao.Codes.Concrete.Beams;

/// <summary>Resultado da força cortante pelo modelo I. Forças em kN; armadura transversal em m²/m.</summary>
/// <param name="VRd2">Resistência das diagonais comprimidas.</param>
/// <param name="Vc">Parcela complementar do concreto.</param>
/// <param name="AswPerS">Armadura transversal adotada por metro (já com a mínima).</param>
/// <param name="AswPerSMin">Armadura transversal mínima por metro (17.4.1.1.1).</param>
/// <param name="CrushingOk">VSd ≤ VRd2; falso pede seção maior ou concreto melhor.</param>
public sealed record BeamShearResult(double VRd2, double Vc, double AswPerS, double AswPerSMin, bool CrushingOk)
{
    /// <summary>Armadura transversal calculada por metro, sem a mínima: zero quando VSd ≤ Vc.</summary>
    public double Required { get; init; }

    /// <summary>
    /// Estribo de cortante com torção por metro, soma dos ramos: o calculado mais A90 em cada ramo (17.7.2.3), não menor que a
    /// mínima, que vale uma vez para o estribo inteiro (17.5.1.2, ρsw = Asw/(bw·s)).
    /// </summary>
    public double Hoops(int legs, double a90PerS) => Math.Max(Required + legs * a90PerS, AswPerSMin);
}

/// <summary>
/// Força cortante em viga de concreto armado pelos modelos de cálculo I e II da ABNT NBR 6118:2023 (17.4.2.2): bielas a 45°,
/// Vc = Vc0 na flexão simples, estribos com fywd limitado a 435 MPa e taxa mínima 0,2·fct,m/fywk (17.4.1.1.1).
/// Unidades kN e m. Modelo II e decalagem aℓ também.
/// Seção toda tracionada (<see cref="FullTension"/>): Vc = 0. shortcut: na flexo-compressão Vc fica em Vc0, sem o acréscimo que a
/// norma permite (a favor da segurança); somar quando os estribos dos pilares pesarem.
/// </summary>
public static class BeamShear
{
    /// <param name="bw">Menor largura da alma ao longo de d.</param>
    /// <param name="d">Altura útil.</param>
    /// <param name="vsd">Força cortante de cálculo (valor absoluto, kN).</param>
    /// <param name="fywk">Escoamento do estribo, kN/m² (CA-50: 500 000; CA-60: 600 000).</param>
    /// <param name="alphaDeg">Inclinação do estribo, 45° a 90°.</param>
    public static BeamShearResult ModelI(double bw, double d, double vsd, ConcreteDesignParameters concrete,
        double fywk = 500_000, double alphaDeg = 90, DesignSituation situation = DesignSituation.Normal) =>
        ModelII(bw, d, vsd, concrete, 45, fywk, alphaDeg, situation, constantVc: true);

    /// <summary>
    /// Modelo de cálculo II (17.4.2.3): bielas a θ entre 30° e 45°; Vc1 = Vc0 até VSd = Vc0, zero em VSd = VRd2 e
    /// interpolado entre os dois. Com θ = 45° e Vc constante é o modelo I.
    /// </summary>
    public static BeamShearResult ModelII(double bw, double d, double vsd, ConcreteDesignParameters concrete,
        double thetaDeg, double fywk = 500_000, double alphaDeg = 90, DesignSituation situation = DesignSituation.Normal) =>
        ModelII(bw, d, vsd, concrete, thetaDeg, fywk, alphaDeg, situation, constantVc: false);

    /// <summary>Modelo do critério da viga: o II com a biela em <paramref name="strutAngle"/> graus, ou o I quando nulo.</summary>
    /// <param name="pulled">Maior cortante nas seções todas tracionadas, onde Vc = 0 (17.4.2.2 b); a armadura cobre os dois casos.</param>
    public static BeamShearResult Design(double bw, double d, double vsd, ConcreteDesignParameters concrete, double? strutAngle, double pulled = 0)
    {
        var r = strutAngle is { } theta ? ModelII(bw, d, vsd, concrete, theta) : ModelI(bw, d, vsd, concrete);
        // A treliça sozinha, com fywd do CA-50.
        var cot = 1 / Math.Tan((strutAngle ?? 45) * Math.PI / 180);
        var required = Math.Max(r.Required, pulled / (0.9 * d * 435_000 * cot));
        return r with { Required = required, AswPerS = Math.Max(required, r.AswPerSMin) };
    }

    /// <summary>
    /// Pilar circular com estribo circular ou em hélice, modelo I: bw = D e d = 0,8·D (ACI 318; Wight e MacGregor, 6ª ed., seção
    /// 6-3; a NBR não trata a seção), com dois ramos. Os ramos cruzam a fissura inclinados, e a força média deles na direção da
    /// cortante é π/4 (Ang, Priestley e Paulay, 1989, ACI Structural Journal): o braço da treliça não passa de π/4 do diâmetro do estribo.
    /// </summary>
    /// <param name="hoop">Diâmetro do estribo, pelo eixo.</param>
    /// <param name="pulled">Maior cortante nas seções todas tracionadas, onde Vc = 0 (17.4.2.2 b).</param>
    public static BeamShearResult Circular(double diameter, double hoop, double vsd, ConcreteDesignParameters concrete, double pulled = 0)
    {
        if (!(hoop > 0 && hoop < diameter)) throw new ArgumentException("Exige o estribo dentro da seção.");
        var r = Design(diameter, 0.8 * diameter, vsd, concrete, null, pulled);
        var required = r.Required * Math.Max(1, 0.9 * 0.8 * diameter / (Math.PI / 4 * hoop));
        return r with { Required = required, AswPerS = Math.Max(required, r.AswPerSMin) };
    }

    /// <summary>
    /// Peça tracionada com a linha neutra fora da seção (17.4.2.2 b): tração que passa entre as armaduras das duas faces, em
    /// seção que fissura (tensão na borda, no estádio I, acima de fctd). Sem fissura Vc continua valendo: uma tração de
    /// poucos kN onde o momento se anula não muda os estribos.
    /// </summary>
    /// <param name="n">Normal, tração positiva.</param>
    /// <param name="lever">Do meio da altura ao centro das barras da face, h/2 menos a distância delas à borda.</param>
    public static bool FullTension(double n, double m, double b, double h, double lever, ConcreteDesignParameters concrete) =>
        n > 0 && Math.Abs(m) < n * lever && n / (b * h) + 6 * Math.Abs(m) / (b * h * h) > 0.7 * concrete.Fctm / concrete.GammaC;

    /// <summary>
    /// Decalagem do diagrama de força no banzo tracionado, aℓ (17.4.2.2 c no modelo I, 17.4.2.3 c no modelo II):
    /// entre 0,5·d (0,2·d com estribos a 45°) e d; igual a d quando VSd,máx ≤ Vc.
    /// </summary>
    /// <param name="vc">Vc do modelo: Vc0 no modelo I, Vc1 no modelo II.</param>
    /// <param name="thetaDeg">45 para o modelo I.</param>
    public static double Shift(double d, double vsdMax, double vc, double alphaDeg = 90, double thetaDeg = 45, bool modelI = true)
    {
        vsdMax = Math.Abs(vsdMax);
        if (vsdMax <= vc) return d;
        var cotA = 1 / Math.Tan(alphaDeg * Math.PI / 180);
        var cotT = 1 / Math.Tan(thetaDeg * Math.PI / 180);
        var a = modelI
            ? d * (vsdMax / (2 * (vsdMax - vc)) * (1 + cotA) - cotA)
            : 0.5 * d * (vsdMax / (vsdMax - vc) * (cotT + cotA) - cotA);
        return Math.Clamp(a, (alphaDeg <= 45 + 1e-9 ? 0.2 : 0.5) * d, d);
    }

    private static BeamShearResult ModelII(double bw, double d, double vsd, ConcreteDesignParameters concrete,
        double thetaDeg, double fywk, double alphaDeg, DesignSituation situation, bool constantVc)
    {
        if (!(bw > 0 && d > 0)) throw new ArgumentException("bw e d devem ser maiores que zero.");
        if (!(alphaDeg >= 45 && alphaDeg <= 90)) throw new ArgumentOutOfRangeException(nameof(alphaDeg), "O estribo vai de 45° a 90° (17.4.2.2).");
        if (!(thetaDeg >= 30 && thetaDeg <= 45)) throw new ArgumentOutOfRangeException(nameof(thetaDeg), "A biela vai de 30° a 45° (17.4.2.3).");
        vsd = Math.Abs(vsd);
        var fck = concrete.FckMPa;
        var alpha = alphaDeg * Math.PI / 180;
        var theta = thetaDeg * Math.PI / 180;
        var cotSum = 1 / Math.Tan(alpha) + 1 / Math.Tan(theta);

        var vRd2 = 0.54 * (1 - fck / 250) * concrete.Fcd * bw * d * Math.Pow(Math.Sin(theta), 2) * cotSum;
        var fctm = concrete.Fctm;
        var vc0 = 0.6 * (0.7 * fctm / concrete.GammaC) * bw * d;
        var vc = constantVc || vsd <= vc0 ? vc0 : vsd >= vRd2 ? 0 : vc0 * (vRd2 - vsd) / (vRd2 - vc0);
        var fywd = Math.Min(Nbr6118.Fyd(fywk, situation), 435_000);
        var required = Math.Max(vsd - vc, 0) / (0.9 * d * fywd * cotSum * Math.Sin(alpha));
        var min = 0.2 * fctm / fywk * bw * Math.Sin(alpha);
        return new BeamShearResult(vRd2, vc, Math.Max(required, min), min, vsd <= vRd2) { Required = required };
    }
}
