using Reacao.Codes.Concrete.Beams;
using Reacao.Codes.Concrete.Foundations;

namespace Reacao.Codes.Concrete.Corbels;

/// <summary>Consolo ou dente Gerber pelo modelo de bielas e tirantes (kN, m, m²).</summary>
/// <param name="Tie">Força no tirante, kN.</param>
/// <param name="Lever">Braço z entre o tirante e o centro do nó comprimido na face do apoio, m.</param>
/// <param name="TanTheta">Inclinação da biela (z/a), que deve ficar entre 0,57 e 2 (22.3.1).</param>
/// <param name="StrutStress">Tensão na biela junto ao aparelho de apoio (nó CCT), kN/m².</param>
/// <param name="StrutLimit">fcd3 do nó CCT (22.3.2), kN/m².</param>
/// <param name="TieSteel">Armadura do tirante, com a mínima de viga b × h (22.5.1.4.1 e 17.3.5.2).</param>
/// <param name="Stitching">Armadura de costura: 40 % do tirante em estribos horizontais em 2/3·d (22.5.1.4.3).</param>
/// <param name="Suspension">Armadura de suspensão para a carga toda (22.5.1.4.4 e 22.5.2.2 c); zero no consolo com carga direta.</param>
/// <param name="VeryShort">a &lt; 0,5·d: consolo muito curto, em que a norma prefere o modelo atrito-cisalhamento (22.5.1.3).</param>
public sealed record CorbelResult(double Tie, double Lever, double TanTheta, double StrutStress, double StrutLimit,
    double TieSteel, double Stitching, double Suspension, bool VeryShort)
{
    public bool AngleOk => StrutAndTie.StrutAngleOk(TanTheta);

    public bool StrutOk => StrutStress <= StrutLimit;
}

/// <summary>
/// Consolo curto e dente Gerber (ABNT NBR 6118:2023, 22.5) por bielas e tirantes (22.3): a carga Fd a uma distância a da
/// face do apoio desce pela biela até o nó comprimido junto à face, de altura x com a tensão fcd1 do nó CCC
/// (x = T/(b·fcd1)); o braço é z = d − x/2 e o tirante sai do equilíbrio de momentos nesse nó,
/// T·z = Fd·a + Hd·(z + h − d), com a força horizontal Hd no topo. A biela é verificada junto ao aparelho de apoio de
/// comprimento ℓp, com largura ℓp·sen θ + 2·(h − d)·cos θ, contra fcd3 (nó CCT).
/// shortcut: consolo muito curto fica no mesmo modelo, marcado; o atrito-cisalhamento entra quando houver a NBR 9062
/// para conferir.
/// </summary>
public static class Corbel
{
    /// <param name="fd">Carga vertical de cálculo, kN.</param>
    /// <param name="hd">Força horizontal de cálculo no topo, kN (a NBR 9062 dá os mínimos).</param>
    /// <param name="a">Distância da carga à face do apoio, m.</param>
    /// <param name="b">Largura do consolo, m.</param>
    /// <param name="h">Altura do consolo na face do apoio, m.</param>
    /// <param name="d">Altura útil do tirante, m.</param>
    /// <param name="bearing">Comprimento do aparelho de apoio na direção de a, m.</param>
    /// <param name="indirect">Carga indireta (pede armadura de suspensão, 22.5.1.4.4).</param>
    public static CorbelResult Design(double fd, double hd, double a, double b, double h, double d, double bearing,
        ConcreteDesignParameters concrete, bool indirect = false, double fyk = 500_000)
    {
        if (!(fd > 0 && hd >= 0 && a > 0 && b > 0 && h > d && d > 0 && bearing > 0))
            throw new ArgumentException("Exige carga, a, b, d e apoio maiores que zero, h > d e Hd não negativa.");
        if (a > d)
            throw new ArgumentException("a > d: não é consolo, calcule como viga em balanço (22.5.1.1).");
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
        var tan = z / a;
        var theta = Math.Atan(tan);
        var strut = fd / Math.Sin(theta);
        var width = bearing * Math.Sin(theta) + 2 * (h - d) * Math.Cos(theta);
        var fyd = Nbr6118.Fyd(fyk);
        var steel = Math.Max(StrutAndTie.TieSteel(tie, fyk), RectangularBeamFlexure.MinimumSteel(b, h, d, concrete, fyd));
        return new CorbelResult(tie, z, tan, strut / (b * width), fcd3, steel, 0.4 * steel, indirect ? fd / fyd : 0, a < 0.5 * d);
    }

    /// <summary>
    /// Dente Gerber (22.5.2): o mesmo modelo, com a suspensão de no mínimo Fd (22.5.2.2 c) em estribos concentrados na
    /// ponta da viga (22.5.2.4.2). O tirante entra na viga e se ancora a partir da primeira biela dela (22.5.2.4.3).
    /// </summary>
    public static CorbelResult Gerber(double fd, double hd, double a, double b, double h, double d, double bearing,
        ConcreteDesignParameters concrete, double fyk = 500_000) =>
        Design(fd, hd, a, b, h, d, bearing, concrete, indirect: true, fyk);
}
