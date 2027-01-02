using Reacao.Codes.Concrete.Beams;
using Reacao.Codes.Concrete.Foundations;

namespace Reacao.Codes.Concrete.Corbels;

/// <summary>Consolo ou dente Gerber pelo modelo de bielas e tirantes (kN, m, m²).</summary>
/// <param name="Tie">Força no tirante, kN.</param>
/// <param name="Lever">Braço z entre o tirante e o centro do nó comprimido na face do apoio, m.</param>
/// <param name="TanTheta">Inclinação da biela (z/a', com a' até a linha da resultante de Fd e Hd no nível do tirante), que deve ficar entre 0,57 e 2 (22.3.1).</param>
/// <param name="StrutStress">Maior tensão no nó CCT sob o aparelho de apoio: na biela ou no contato, Fd/(b·ℓp), kN/m².</param>
/// <param name="StrutLimit">fcd3 do nó CCT (22.3.2), kN/m².</param>
/// <param name="TieSteel">Armadura do tirante, com a mínima de viga b × h (22.5.1.4.1 e 17.3.5.2).</param>
/// <param name="Stitching">Armadura de costura: 40 % do tirante em estribos horizontais em 2/3·d (22.5.1.4.3).</param>
/// <param name="Suspension">Armadura de suspensão para a carga toda (22.5.1.4.4 e 22.5.2.2 c); zero no consolo com carga direta.</param>
/// <param name="VeryShort">a ≤ 0,5·d: consolo muito curto, pelo atrito-cisalhamento da NBR 9062 (7.3.2.2 c, 7.3.4.2 e 7.3.5.4).</param>
/// <param name="ShearStress">τwd = Fd/(b·d) no plano de ligação do consolo muito curto, kN/m² (0 nos demais).</param>
/// <param name="ShearLimit">τwu da NBR 9062 (7.3.4.2), kN/m² (infinito fora do consolo muito curto).</param>
/// <param name="Horizontal">Hd usada, com γn e o mínimo do tipo de apoio, kN.</param>
public sealed record CorbelResult(double Tie, double Lever, double TanTheta, double StrutStress, double StrutLimit,
    double TieSteel, double Stitching, double Suspension, bool VeryShort, double ShearStress = 0, double ShearLimit = double.PositiveInfinity,
    double Horizontal = 0)
{
    public bool AngleOk => StrutAndTie.StrutAngleOk(TanTheta);

    public bool StrutOk => StrutStress <= StrutLimit && ShearStress <= ShearLimit;
}

/// <summary>Apoio da peça sobre o consolo, para a força horizontal mínima da NBR 9062:2017 (7.3.9).</summary>
public enum CorbelSupport
{
    /// <summary>Junta a seco: Hd = 0,8·Fd.</summary>
    DryJoint,
    /// <summary>Elemento assentado com argamassa: 0,5·Fd.</summary>
    Mortar,
    /// <summary>Aparelho de apoio de elastômero: 0,16·Fd.</summary>
    Elastomer,
    /// <summary>Aparelho revestido de PTFE: 0,08·Fd.</summary>
    Ptfe,
    /// <summary>Chapas metálicas não soldadas: 0,25·Fd.</summary>
    SteelOnSteel,
    /// <summary>Concreto sobre chapa metálica: 0,4·Fd.</summary>
    ConcreteOnSteel,
}

/// <summary>
/// Consolo curto e dente Gerber (ABNT NBR 6118:2023, 22.5) por bielas e tirantes (22.3): a carga Fd a uma distância a da
/// face do apoio desce pela biela até o nó comprimido junto à face, de altura x com a tensão fcd1 do nó CCC
/// (x = T/(b·fcd1)); o braço é z = d − x/2 e o tirante sai do equilíbrio de momentos nesse nó,
/// T·z = Fd·a + Hd·(z + h − d), com a força horizontal Hd no topo. A biela segue a resultante de Fd e Hd, que cruza o
/// nível do tirante em a' = a + (Hd/Fd)·(h − d): tg θ = z/a', a inclinação que equilibra T − Hd. O nó junto ao aparelho de
/// apoio de comprimento ℓp é verificado contra fcd3 (CCT) na biela, de largura ℓp·sen θ + 2·(h − d)·cos θ, e no contato,
/// Fd/(b·ℓp), que governa com a biela íngreme e o aparelho curto.
/// Com a NBR 9062:2017: Hd mínimo pelo tipo de apoio (7.3.9), tirante com ω = ρ·fyk/fck ≥ 0,04 (7.3.5.2), consolo
/// muito curto (a/d ≤ 0,5) pelo atrito-cisalhamento, As,tir = 0,8·Fd/(fyd·μ) + Hd/fyd (7.3.5.4), nunca abaixo do tirante das bielas (El Debs, Concreto pré-moldado, 2000, p. 142), com τwd ≤ τwu
/// (7.3.4.2), e costura de 7.3.6 (0,4 ou 0,5·Asv/d em 2/3·d, mínimo 0,15 % de b por metro), sem ficar abaixo dos 40 %
/// do tirante da NBR 6118. fyd ≤ 435 MPa nas armaduras.
/// Fd e Hd são multiplicadas pelo coeficiente adicional γn, no mínimo 1,2 (NBR 6118, 22.2); a NBR 9062:2017 (7.3.1.1)
/// admite 1,0 a 1,2 no pré-moldado.
/// As barras e as medidas que elas pedem (a2, h1, comprimento) estão em <see cref="CorbelLayout"/>.
/// </summary>
public static class Corbel
{
    /// <summary>Coeficiente adicional γn mínimo de consolos e dentes Gerber (NBR 6118:2023, 22.2).</summary>
    public const double AdditionalFactor = 1.2;

    /// <summary>Hd mínimo pela vertical Fd na falta de cálculo rigoroso (NBR 9062:2017, 7.3.9).</summary>
    public static double MinimumHorizontal(double fd, CorbelSupport support) => fd * support switch
    {
        CorbelSupport.DryJoint => 0.8,
        CorbelSupport.Mortar => 0.5,
        CorbelSupport.Elastomer => 0.16,
        CorbelSupport.Ptfe => 0.08,
        CorbelSupport.SteelOnSteel => 0.25,
        _ => 0.4,
    };

    /// <summary>
    /// Cargas equivalentes do consolo com torção (NBR 9062:2017, 7.3.1.8), para o modelo plano de <see cref="Design"/>. A torção do cálculo
    /// desloca a reação de e = T/Fd do plano médio: no modelo espacial, dois planos de bielas junto às faces, a <paramref name="planes"/>
    /// um do outro, e o mais carregado leva Fd·(1/2 + e/planes); o contato fica na largura b − 2e, até e = b/4;
    /// daí em diante a viga pede chumbadores, e a parte deles na torção está no plano mais carregado. O consolo inteiro é dimensionado pela
    /// maior das duas taxas. A torção acidental do apoio, Fd·ℓ/300 (MC-CEB/90, em El Debs, Concreto pré-moldado, 2000, 3.3), entra pela soma
    /// vetorial das excentricidades, a' = √(a² + (ℓ/300)²) (idem, 4.6.3). A horizontal lateral Hy flete o consolo no plano do topo: soma
    /// 2·Hy·a/planes a Hd.
    /// </summary>
    /// <param name="torsion">Torção de cálculo no nível do apoio, kN·m.</param>
    /// <param name="span">Vão da viga, m.</param>
    public static (double Fd, double Hd, double A, double Eccentricity, double Factor) Twisted(double fd, double hd, double lateral, double torsion,
        double a, double b, double planes, double span)
    {
        if (!(fd > 0 && b > 0 && planes > 0))
            throw new ArgumentException("Exige carga, largura e distância entre os planos maiores que zero.");
        var e = Math.Abs(torsion) / fd;
        var factor = Math.Max(1 + 2 * e / planes, b / (b - 2 * Math.Min(e, b / 4)));
        return (fd * factor, hd + 2 * Math.Abs(lateral) * a / planes, Math.Sqrt(a * a + span * span / 90_000), e, factor);
    }

    /// <param name="fd">Carga vertical de cálculo, kN.</param>
    /// <param name="hd">Força horizontal de cálculo no topo, kN (a NBR 9062 dá os mínimos).</param>
    /// <param name="a">Distância da carga à face do apoio, m.</param>
    /// <param name="b">Largura do consolo, m.</param>
    /// <param name="h">Altura do consolo na face do apoio, m.</param>
    /// <param name="d">Altura útil do tirante, m.</param>
    /// <param name="bearing">Comprimento do aparelho de apoio na direção de a, m.</param>
    /// <param name="indirect">Carga indireta (pede armadura de suspensão, 22.5.1.4.4).</param>
    /// <param name="support">Tipo de apoio: Hd passa a ser no mínimo o de 7.3.9 da NBR 9062.</param>
    /// <param name="friction">μ do atrito-cisalhamento (7.3.5.4): 1,4 monolítico, 1,0 junta rugosa, 0,6 lisa.</param>
    /// <param name="gammaN">Coeficiente adicional γn que multiplica Fd e Hd; 1 se as cargas já o trazem.</param>
    public static CorbelResult Design(double fd, double hd, double a, double b, double h, double d, double bearing,
        ConcreteDesignParameters concrete, bool indirect = false, double fyk = 500_000, CorbelSupport? support = null, double friction = 1.4,
        double gammaN = AdditionalFactor)
    {
        if (a > d)
            throw new ArgumentException("a > d: não é consolo, calcule como viga em balanço (22.5.1.1).");
        return Solve(fd, hd, a, b, h, d, bearing, concrete, indirect, fyk, support, friction, gammaN);
    }

    private static CorbelResult Solve(double fd, double hd, double a, double b, double h, double d, double bearing,
        ConcreteDesignParameters concrete, bool indirect, double fyk, CorbelSupport? support, double friction, double gammaN)
    {
        if (!(gammaN >= 1))
            throw new ArgumentException("γn não pode ser menor que 1.");
        (fd, hd) = (fd * gammaN, hd * gammaN);
        if (support is { } s)
            hd = Math.Max(hd, MinimumHorizontal(fd, s));
        if (!(fd > 0 && hd >= 0 && a > 0 && b > 0 && h > d && d > 0 && bearing > 0))
            throw new ArgumentException("Exige carga, a, b, d e apoio maiores que zero, h > d e Hd não negativa.");
        var fcd1 = StrutAndTie.StrutStrength(StrutNode.Ccc, concrete);
        var fcd3 = StrutAndTie.StrutStrength(StrutNode.Cct, concrete);
        // Ponto fixo de z: converge porque x é pequeno diante de d em consolos que passam.
        var z = 0.9 * d;
        var tie = 0.0;
        for (var i = 0; i < 100; i++)
        {
            tie = (fd * a + hd * (z + h - d)) / z;
            var next = d - tie / (b * fcd1) / 2;
            if (!(next > 0))
                throw new ArgumentException("O nó comprimido não cabe na altura útil: aumente b ou d.");
            if (Math.Abs(next - z) < 1e-12) { z = next; break; }
            z = next;
        }

        tie = (fd * a + hd * (z + h - d)) / z;
        var tan = z / (a + hd / fd * (h - d));
        var theta = Math.Atan(tan);
        var strut = fd / Math.Sin(theta);
        var width = bearing * Math.Sin(theta) + 2 * (h - d) * Math.Cos(theta);
        var fyd = Math.Min(Nbr6118.Fyd(fyk), 435_000);
        var veryShort = a <= 0.5 * d;
        // O equilíbrio da biela vale também no consolo muito curto: com Hd alta e a/d perto de 0,5, é ele que governa.
        var computed = Math.Max(StrutAndTie.TieSteel(tie, fyk), veryShort ? 0.8 * fd / (fyd * friction) + hd / fyd : 0);
        var minimum = Math.Max(RectangularBeamFlexure.MinimumSteel(b, h, d, concrete, fyd), 0.04 * concrete.FckMPa * 1000 / fyk * b * d);
        var steel = Math.Max(computed, minimum);
        var asv = Math.Max(steel - hd / fyd, 0);
        var stitching = Math.Max(0.4 * steel, Math.Max((veryShort ? 0.5 : 0.4) * asv / d, 0.0015 * b) * 2 * d / 3);
        var (tauWd, tauWu) = veryShort
            ? (fd / (b * d), Math.Min(Math.Min(3000 + 0.9 * steel / (b * d) * fyd, 0.27 * (1 - concrete.FckMPa / 250) * concrete.Fcd), 8000))
            : (0, double.PositiveInfinity);
        return new CorbelResult(tie, z, tan, Math.Max(strut / (b * width), fd / (b * bearing)), fcd3, steel, stitching, indirect ? fd / fyd : 0, veryShort, tauWd, tauWu, hd);
    }

    /// <summary>
    /// Dente Gerber (22.5.2): o mesmo modelo, com a biela até a armadura de suspensão dentro da viga (22.5.2.2 a e Figura
    /// 22.6; NBR 9062, Figura 23), e não até a face, e a suspensão de no mínimo Fd (22.5.2.2 c) em estribos concentrados na
    /// ponta da viga (22.5.2.4.2). O tirante entra na viga e se ancora a partir da primeira biela dela (22.5.2.4.3).
    /// O limite a ≤ d vale para o balanço até a face; daí até a suspensão, quem limita é a inclinação da biela (22.3.1).
    /// </summary>
    /// <param name="hanger">Distância da face da viga ao eixo da armadura de suspensão, m.</param>
    /// <param name="support">Tipo de apoio: Hd passa a ser no mínimo o de 7.3.9 da NBR 9062, que vale também no dente (7.4.2).</param>
    public static CorbelResult Gerber(double fd, double hd, double a, double hanger, double b, double h, double d, double bearing,
        ConcreteDesignParameters concrete, double fyk = 500_000, double gammaN = AdditionalFactor, CorbelSupport? support = null)
    {
        if (!(a > 0 && hanger > 0))
            throw new ArgumentException("O dente Gerber pede a distância da carga à face e a da face ao eixo da suspensão, maiores que zero.");
        if (a > d)
            throw new ArgumentException("a > d: não é dente Gerber, calcule como viga em balanço (22.5.1.1).");
        return Solve(fd, hd, a + hanger, b, h, d, bearing, concrete, indirect: true, fyk, support, friction: 1.4, gammaN);
    }
}
