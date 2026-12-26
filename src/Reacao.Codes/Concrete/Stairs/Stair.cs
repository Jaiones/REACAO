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

/// <summary>Serviço do lance: flecha total e limite (m), abertura de fissuras e limite (m).</summary>
public sealed record StairService(double Deflection, double DeflectionLimit, double CrackWidth, double CrackLimit)
{
    public bool Ok => Deflection <= DeflectionLimit && CrackWidth <= CrackLimit && SteelRatio <= 1 + 1e-9;

    /// <summary>Armadura do ELU sobre a adotada (0 quando não informada): acima de 1 a adotada não basta no ELU.</summary>
    public double SteelRatio { get; init; }
}

/// <summary>Trecho do vão da escada na horizontal: lance (espelho e piso) ou patamar (espelho zero).</summary>
/// <param name="Length">Comprimento horizontal do trecho, m.</param>
/// <param name="Riser">Espelho e, m; zero no patamar.</param>
/// <param name="Tread">Piso s, m; ignorado no patamar.</param>
public sealed record StairSegment(double Length, double Riser = 0, double Tread = 0)
{
    public bool IsLanding => Riser == 0;

    public static StairSegment Landing(double length) => new(length);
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
        if (!(riser > 0 && tread > 0))
            throw new ArgumentException("Exige espelho e piso maiores que zero.");
        return Design([new StairSegment(span, riser, tread)], h, finish, live, concrete, edge, gammaF);
    }

    /// <summary>
    /// Vão biapoiado com patamares e lances em sequência na horizontal (escada com patamar intermediário ou de chegada),
    /// mesma espessura h em todo o vão. Cada trecho leva sua carga por m² de projeção (patamar 25·h + revestimento + uso);
    /// o momento máximo fica onde a cortante zera. <see cref="StairFlight.Load"/> é a maior carga dos trechos.
    /// Escada em L ou U: cada lance com os patamares em que se apoia vira um vão destes, na direção do lance; o patamar do
    /// canto entra nos dois vãos com a carga inteira (a favor da segurança).
    /// shortcut: patamar apoiado nas três bordas (placa) fica como faixa; usar a laje do modelo quando a tela pedir.
    /// </summary>
    public static StairFlight Design(IReadOnlyList<StairSegment> segments, double h, double finish, double live,
        ConcreteDesignParameters concrete, double edge = 0.03, double gammaF = 1.4)
    {
        if (segments is not { Count: > 0 } || segments.Any(s => !(s.Length > 0 && s.Riser >= 0 && (s.IsLanding || s.Tread > 0)))
            || !(h > edge && edge > 0 && finish >= 0 && live >= 0))
            throw new ArgumentException("Exige trechos de comprimento maior que zero (lance com piso), h > cobrimento e cargas não negativas.");
        var (loads, moment, ra, rb) = Bending(segments, h, finish, live);
        var alpha = segments.Max(s => s.IsLanding ? 0 : Math.Atan(s.Riser / s.Tread));
        var md = gammaF * moment;
        var vd = gammaF * Math.Max(ra, rb);
        var d = h - edge;
        var main = RectangularBeamFlexure.DesignSingly(1, h, d, md, concrete);
        var distribution = SlabMinimumSteel.PerMeter(SlabSteelPosition.PositiveOneWaySecondary, h, d, concrete, mainSteel: main.As);
        return new StairFlight(alpha, loads.Max(), md, vd, main, distribution, SlabShear.VRd1(1, d, main.As, concrete));
    }

    // Cargas por trecho (kN/m² de projeção), momento máximo (onde a cortante zera) e reações, com a carga de uso dada.
    private static (double[] Loads, double Moment, double Ra, double Rb) Bending(IReadOnlyList<StairSegment> segments, double h, double finish, double live)
    {
        var loads = segments.Select(s => s.IsLanding
            ? ConcreteUnitWeight * h + finish + live
            : ConcreteUnitWeight * h / Math.Cos(Math.Atan(s.Riser / s.Tread)) + ConcreteUnitWeight * s.Riser / 2 + finish + live).ToArray();
        var span = segments.Sum(s => s.Length);
        // Reação esquerda pelo momento em torno do apoio direito.
        double x = 0, ra = 0;
        for (var i = 0; i < loads.Length; i++)
        {
            ra += loads[i] * segments[i].Length * (span - x - segments[i].Length / 2) / span;
            x += segments[i].Length;
        }

        var rb = loads.Zip(segments, (w, s) => w * s.Length).Sum() - ra;
        // M(x0) = integral da cortante até onde ela zera, trecho a trecho.
        double shear = ra, moment = 0;
        for (var i = 0; i < loads.Length; i++)
        {
            var l = segments[i].Length;
            if (shear - loads[i] * l <= 0)
            {
                var a = shear / loads[i];
                moment += shear * a - loads[i] * a * a / 2;
                break;
            }

            moment += shear * l - loads[i] * l * l / 2;
            shear -= loads[i] * l;
        }

        return (loads, moment, ra, rb);
    }

    /// <summary>
    /// Estados-limites de serviço do lance (laje armada numa direção, faixa de 1 m) com a armadura adotada: flecha na
    /// combinação quase permanente (g + ψ2·q) pela rigidez de Branson (17.3.2.1.1), δ = 5·M·ℓ²/(48·EI·cos α) do vão
    /// biapoiado (o lance tem comprimento ℓ/cos α; com patamares vale o α do lance em todo o vão, a favor da segurança), vezes (1 + αf) com carga aos t0 meses (17.3.2.1.2), contra ℓ/250 (Tabela 13.3); abertura de
    /// fissuras na frequente (g + ψ1·q) por 17.3.3.2 contra o limite dado (Tabela 13.4). ψ padrão de edifício residencial
    /// (Tabela 11.2): ψ1 = 0,4 e ψ2 = 0,3.
    /// </summary>
    /// <param name="ecs">Módulo secante Ecs, kN/m².</param>
    /// <param name="steel">Armadura principal adotada, m²/m.</param>
    /// <param name="diameter">φ da armadura principal, m.</param>
    /// <param name="required">As do ELU (m²/m, <see cref="Design(IReadOnlyList{StairSegment}, double, double, double, ConcreteDesignParameters, double, double)"/>); com ela, adotada abaixo da necessária não atende.</param>
    public static StairService Service(IReadOnlyList<StairSegment> segments, double h, double finish, double live,
        ConcreteDesignParameters concrete, double ecs, double steel, double diameter, double edge = 0.03,
        double psi1 = 0.4, double psi2 = 0.3, double crackLimit = 0.3e-3, double t0Months = 1, double required = 0)
    {
        if (!(ecs > 0 && steel > 0 && diameter > 0 && h > edge))
            throw new ArgumentException("Exige Ecs, armadura e φ maiores que zero e h maior que a borda.");
        var span = segments.Sum(x => x.Length);
        var d = h - edge;
        var mqp = Bending(segments, h, finish, psi2 * live).Moment;
        var mfr = Bending(segments, h, finish, psi1 * live).Moment;
        var stiffness = BeamDeflection.Stiffness(1, h, d, steel, mqp, concrete, ecs);
        var cos = segments.Min(s => s.IsLanding ? 1 : Math.Cos(Math.Atan(s.Riser / s.Tread)));
        var deflection = 5 * mqp * span * span / (48 * stiffness.EI * cos) * (1 + BeamDeflection.CreepFactor(t0Months));
        var sigma = BeamCracking.SteelStress(1, d, steel, mfr);
        var crack = BeamCracking.Width(diameter, sigma, steel / Math.Min(edge + 7.5 * diameter, h / 2), concrete).Wk;
        return new StairService(deflection, span / 250, crack, crackLimit) { SteelRatio = required / steel };
    }
}
