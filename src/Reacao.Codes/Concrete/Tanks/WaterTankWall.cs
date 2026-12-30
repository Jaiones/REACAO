using Reacao.Codes.Concrete.Beams;
using Reacao.Codes.Concrete.Slabs;

namespace Reacao.Codes.Concrete.Tanks;

/// <summary>Como a parede do reservatório se prende: engastada no fundo e livre no topo, ou também apoiada na tampa.</summary>
public enum TankWallSupport
{
    /// <summary>Engastada no fundo, topo livre (reservatório aberto).</summary>
    Cantilever,

    /// <summary>Engastada no fundo e apoiada na laje de tampa.</summary>
    Propped,
}

/// <summary>Esforços de serviço de uma faixa vertical de 1 m da parede, kN e m (momentos que tracionam a face molhada positivos no fundo).</summary>
/// <param name="BaseMoment">Momento no engaste do fundo, kN·m/m (traciona a face molhada).</param>
/// <param name="SpanMoment">Maior momento do vão, kN·m/m (traciona a face seca); zero na parede em balanço.</param>
/// <param name="BaseShear">Cortante no fundo, kN/m.</param>
public sealed record TankWallForces(double BaseMoment, double SpanMoment, double BaseShear);

/// <summary>
/// Parede de reservatório de água como faixa vertical sob o empuxo triangular γw·(H − z), H o nível máximo compatível com
/// o extravasor (ABNT NBR 6118:2023, 11.4.1.3: γf = 1,2 no ELU). Esforços de viga em conta fechada (Martha, Análise de
/// Estruturas, 2. ed., 2017: balanço e viga engastada-apoiada com carga triangular nula no apoio): balanço M = γw·H³/6 e
/// V = γw·H²/2; engastada-apoiada M = γw·H³/15 no engaste, V = 2·γw·H²/5 e o maior positivo γw·H³/(15√5) a H/√5 do topo.
/// Fissuração com limite menor que o da Tabela 13.4 pela estanqueidade (13.4.2): o valor fica no critério do projeto.
/// shortcut: faixa vertical isolada; a parede longa (comprimento acima de 2H) é a que se comporta assim; a parede curta e a
/// tração das paredes vizinhas pedem a análise de placa do modelo.
/// </summary>
public static class WaterTankWall
{
    /// <summary>Peso específico da água, kN/m³.</summary>
    public const double WaterUnitWeight = 10;

    /// <summary>γf da água no nível máximo (11.4.1.3).</summary>
    public const double WaterGammaF = 1.2;

    /// <summary>Abertura de fissura usual para estanqueidade, m (valor de prática, 0,1 mm; a norma só pede "limites menores").</summary>
    public const double DefaultCrackLimit = 0.1e-3;

    public static TankWallForces Forces(double height, TankWallSupport support, double unitWeight = WaterUnitWeight)
    {
        if (!(height > 0 && unitWeight > 0))
            throw new ArgumentException("Exige altura de água e peso específico maiores que zero.");
        var (g, h) = (unitWeight, height);
        return support == TankWallSupport.Cantilever
            ? new TankWallForces(g * h * h * h / 6, 0, g * h * h / 2)
            : new TankWallForces(g * h * h * h / 15, g * h * h * h / (15 * Math.Sqrt(5)), 2 * g * h * h / 5);
    }

    /// <summary>Cortante no fundo da parede sem estribos (19.4.1): Vd = 1,2·V da água e VRd1 com a armadura dada, kN/m.</summary>
    public static (double Vd, double VRd1) Shear(double baseShear, double d, double steel, ConcreteDesignParameters concrete) =>
        (WaterGammaF * baseShear, SlabShear.VRd1(1, d, steel, concrete));

    /// <summary>
    /// Menor armadura por metro (m²/m) que atende o ELU (Md = γf·M) e deixa wk ≤ <paramref name="crackLimit"/> com o
    /// momento de serviço (17.3.3.2, estádio II com αe = 15, barras de φ <paramref name="diameter"/>), em passos de 1 %.
    /// <paramref name="ultimateMoment"/> nulo = γf·M da água (11.4.1.3); dê o valor quando há outras ações (peso do fundo).
    /// </summary>
    public static (double As, double Wk, double SteelStress) Steel(double serviceMoment, double t, double d, double diameter,
        ConcreteDesignParameters concrete, double crackLimit = DefaultCrackLimit, double? ultimateMoment = null)
    {
        if (!(t > 0 && d > 0 && d < t && diameter > 0 && crackLimit > 0 && serviceMoment >= 0 && !(ultimateMoment < 0)))
            throw new ArgumentException("Exige espessura, d < t, φ e limite maiores que zero e momentos não negativos.");
        var uls = RectangularBeamFlexure.DesignSingly(1, t, d, ultimateMoment ?? WaterGammaF * serviceMoment, concrete).As;
        var acr = Math.Min(t - d + 7.5 * diameter, t / 2);
        var steel = uls;
        for (var i = 0; i < 2000; i++, steel *= 1.01)
        {
            var sigma = serviceMoment > 0 ? BeamCracking.SteelStress(1, d, steel, serviceMoment) : 0;
            var wk = sigma > 0 ? BeamCracking.Width(diameter, sigma, steel / acr, concrete).Wk : 0;
            if (wk <= crackLimit)
                return (steel, wk, sigma);
        }

        throw new ArgumentException("Nenhuma armadura razoável atende o limite de fissura: aumente a espessura.");
    }

    /// <summary>
    /// Armadura de uma face (m²/m) com o momento que a traciona e a tração N que as paredes vizinhas passam (17.2.2): com a normal fora
    /// da seção entre as armaduras, As = As(M − N·(d − h/2)) + N/fyd; com ela entre as duas faces, a parte da face pelo equilíbrio.
    /// Cresce em passos de 1 % até wk ≤ <paramref name="crackLimit"/> (17.3.3.2), e não fica abaixo da mínima de laje nas duas direções.
    /// </summary>
    /// <param name="serviceMoment">Momento de serviço que traciona esta face, kN·m/m; zero se traciona a outra.</param>
    /// <param name="serviceTension">Tração de serviço no plano, kN/m; a compressão não entra.</param>
    public static (double As, double Wk) Face(double serviceMoment, double serviceTension, double ultimateMoment, double ultimateTension,
        double t, double d, double diameter, ConcreteDesignParameters concrete, double crackLimit = DefaultCrackLimit)
    {
        if (!(t > 0 && d > t / 2 && d < t && diameter > 0 && crackLimit > 0 && serviceMoment >= 0 && ultimateMoment >= 0 && serviceTension >= 0 && ultimateTension >= 0))
            throw new ArgumentException("Exige d entre meia espessura e a espessura, φ e limite maiores que zero e esforços não negativos.");
        var fyd = Nbr6118.Fyd(500_000);
        var arm = d - t / 2;
        double Force(double m, double n) => n / 2 + m / (2 * arm); // normal entre as duas armaduras
        var steel = Math.Max(SlabMinimumSteel.PerMeter(SlabSteelPosition.PositiveTwoWay, t, d, concrete), ultimateMoment > ultimateTension * arm
            ? RectangularBeamFlexure.DesignSingly(1, t, d, ultimateMoment - ultimateTension * arm, concrete).As + ultimateTension / fyd
            : Force(ultimateMoment, ultimateTension) / fyd);
        var acr = Math.Min(t - d + 7.5 * diameter, t / 2);
        for (var i = 0; i < 2000; i++, steel *= 1.01)
        {
            var sigma = serviceMoment > serviceTension * arm
                ? BeamCracking.SteelStress(1, d, steel, serviceMoment - serviceTension * arm) + serviceTension / steel
                : Force(serviceMoment, serviceTension) / steel;
            var wk = sigma > 0 ? BeamCracking.Width(diameter, sigma, steel / acr, concrete).Wk : 0;
            if (wk <= crackLimit)
                return (steel, wk);
        }

        throw new ArgumentException("Nenhuma armadura razoável atende o limite de fissura: aumente a espessura.");
    }
}
