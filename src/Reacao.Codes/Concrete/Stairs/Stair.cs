using Reacao.Codes.Concrete.Beams;
using Reacao.Codes.Concrete.Slabs;

namespace Reacao.Codes.Concrete.Stairs;

/// <summary>Lance de escada armado longitudinalmente, por metro de largura (kN, m).</summary>
/// <param name="Alpha">Inclinação do lance, rad (tan α = espelho/piso).</param>
/// <param name="Load">Carga total de serviço por m² de projeção horizontal: laje, degraus, revestimento e uso.</param>
/// <param name="Md">Momento de cálculo no meio do vão, kN·m/m.</param>
/// <param name="Vd">Cortante de cálculo no apoio, kN/m.</param>
/// <param name="Main">Armadura longitudinal (principal), já com a mínima.</param>
/// <param name="Distribution">Armadura de distribuição, m²/m (Tabela 19.1, secundária de laje numa direção).</param>
/// <param name="VRd1">Resistência à cortante sem estribos (19.4.1), kN/m.</param>
public sealed record StairFlight(double Alpha, double Load, double Md, double Vd, BeamFlexureResult Main, double Distribution, double VRd1)
{
    public bool ShearOk => Vd <= VRd1;
}

/// <summary>
/// Escada de concreto armado com o lance como laje inclinada biapoiada nas extremidades (vigas ou patamares), armada na
/// direção do lance, no roteiro de R. C. Carvalho e L. M. Pinheiro, <i>Cálculo e Detalhamento de Estruturas Usuais de
/// Concreto Armado</i>, vol. 2, Pini, 2009 (capítulo de escadas): carga por m² de projeção horizontal, com a laje de
/// espessura h medida na perpendicular (peso 25·h/cos α) e os degraus de concreto (25·e/2); M = p·ℓ²/8 e V = p·ℓ/2 com
/// o vão ℓ na horizontal. Flexão pela NBR 6118:2023 (17.2.2), cortante pelo 19.4.1 e distribuição pela Tabela 19.1.
/// </summary>
public static class Stair
{
    /// <summary>Peso específico do concreto armado, kN/m³ (ABNT NBR 6120:2019, Tabela 1).</summary>
    public const double ConcreteUnitWeight = 25;

    /// <param name="span">Vão horizontal entre os apoios, m.</param>
    /// <param name="riser">Espelho e (altura do degrau), m.</param>
    /// <param name="tread">Piso s (largura do degrau), m.</param>
    /// <param name="h">Espessura da laje do lance, na perpendicular, m.</param>
    /// <param name="finish">Revestimento, kN/m² de projeção horizontal.</param>
    /// <param name="live">Carga de uso de escada, kN/m², pela ABNT NBR 6120:2019 conforme o uso.</param>
    /// <param name="edge">Distância da borda ao centro da armadura, m.</param>
    public static StairFlight Design(double span, double riser, double tread, double h, double finish, double live,
        ConcreteDesignParameters concrete, double edge = 0.03, double gammaF = 1.4)
    {
        if (!(span > 0 && riser > 0 && tread > 0 && h > edge && edge > 0 && finish >= 0 && live >= 0))
            throw new ArgumentException("Exige vão, espelho, piso e espessura maiores que zero, h > cobrimento e cargas não negativas.");
        var alpha = Math.Atan(riser / tread);
        var load = ConcreteUnitWeight * h / Math.Cos(alpha) + ConcreteUnitWeight * riser / 2 + finish + live;
        var md = gammaF * load * span * span / 8;
        var vd = gammaF * load * span / 2;
        var d = h - edge;
        var main = RectangularBeamFlexure.Design(1, h, d, edge, md, concrete);
        var distribution = SlabMinimumSteel.PerMeter(SlabSteelPosition.PositiveOneWaySecondary, h, d, concrete, mainSteel: main.As);
        return new StairFlight(alpha, load, md, vd, main, distribution, SlabShear.VRd1(1, d, main.As, concrete));
    }
}
