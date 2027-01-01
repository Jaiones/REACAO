using Reacao.Core.Model;

namespace Reacao.Codes.Concrete.Foundations;

/// <summary>Capacidade de uma estaca pela sondagem (kN): ponta, atrito lateral e carga admissível.</summary>
public sealed record PileSoilResult(string Method, double Tip, double Shaft, double Allowable);

/// <summary>
/// Capacidade de carga da estaca pelo SPT: Aoki e Velloso (1975) e Décourt e Quaresma (1978, com os fatores α e β de 1996), com as tabelas de
/// J. C. A. Cintra e N. Aoki, Fundações por Estacas (Oficina de Textos, 2010), reproduzidas em D. S. de Sousa (UFMG, 2018), p. 33 a 40.
/// Fator de segurança global 2 (NBR 6122:2019, 6.2.1.2.1). Estaca de seção circular cheia.
/// </summary>
public static class PileSoilCapacity
{
    /// <summary>Maior N aceito nas contas: acima dele a sondagem é impenetrável e o ganho não se confirma.</summary>
    public const int MaxN = 50;

    // K (kN/m²) e α de Aoki-Velloso; grupo de Décourt-Quaresma (0 argila, 1 intermediário, 2 areia) e C (kN/m²).
    private static (double K, double Alpha, int Group, double C) Soil(SoilType soil) => soil switch
    {
        SoilType.Sand => (1000, 0.014, 2, 400),
        SoilType.SiltySand => (800, 0.020, 2, 400),
        SoilType.SiltyClayeySand => (700, 0.024, 2, 400),
        SoilType.ClayeySand => (600, 0.030, 2, 400),
        SoilType.ClayeySiltySand => (500, 0.028, 2, 400),
        // Silte sem outra fração: C do argiloso, o menor dos dois.
        SoilType.Silt => (400, 0.030, 1, 200),
        SoilType.SandySilt => (550, 0.022, 1, 250),
        SoilType.SandyClayeySilt => (450, 0.028, 1, 250),
        SoilType.ClayeySilt => (230, 0.034, 1, 200),
        SoilType.ClayeySandySilt => (250, 0.030, 1, 200),
        SoilType.Clay => (200, 0.060, 0, 120),
        SoilType.SandyClay => (350, 0.024, 0, 120),
        SoilType.SandySiltyClay => (300, 0.028, 0, 120),
        SoilType.SiltyClay => (220, 0.040, 0, 120),
        SoilType.SiltySandyClay => (330, 0.030, 0, 120),
        _ => throw new ArgumentOutOfRangeException(nameof(soil)),
    };

    /// <summary>F1 de Aoki-Velloso; F2 = 2·F1.</summary>
    private static double F1(PileType type, double diameter) => type switch
    {
        PileType.Franki => 2.5,
        PileType.Precast => 1 + diameter / 0.8,
        PileType.Bored or PileType.Strauss => 3.0,
        PileType.BoredWithFluid => 3.5,
        _ => 2.0, // hélice contínua e raiz
    };

    // Décourt-Quaresma: α da ponta e β do atrito por grupo de solo.
    private static (double Tip, double Shaft) Factors(PileType type, int group) => type switch
    {
        PileType.Franki or PileType.Precast => (1, 1),
        PileType.ContinuousAuger => (0.3, 1),
        PileType.Root => (group switch { 0 => 0.85, 1 => 0.6, _ => 0.5 }, 1.5),
        PileType.BoredWithFluid => group switch { 0 => (0.85, 0.9), 1 => (0.6, 0.75), _ => (0.5, 0.6) },
        _ => group switch { 0 => (0.85, 0.8), 1 => (0.6, 0.65), _ => (0.5, 0.5) },
    };

    /// <summary>
    /// Os dois métodos para a estaca com o topo a <paramref name="top"/> m do terreno; nulo quando a sondagem não passa 1 m da ponta. A leitura
    /// da profundidade i vale de i a i + 1 m (a amostragem começa em i), e o primeiro metro do terreno não conta. Na hélice contínua e
    /// na escavada com fluido, a ponta não passa do atrito lateral (NBR 6122:2019, 8.2.1.2).
    /// </summary>
    public static IReadOnlyList<PileSoilResult>? Estimate(PileDesign pile, double diameter, double top)
    {
        ArgumentNullException.ThrowIfNull(pile);
        var (spt, tip) = (pile.Spt, top + pile.Length);
        var at = (int)Math.Floor(tip + 1e-9); // profundidade da leitura da ponta
        if (!(diameter > 0) || !(top >= 0) || at < 1 || at + 1 > spt.Count)
            return null;
        int N(int depth) => Math.Min(spt[depth - 1].N, MaxN);
        var (area, around, f1) = (Math.PI * diameter * diameter / 4, Math.PI * diameter, F1(pile.Type, diameter));
        // Trechos do fuste por leitura.
        var shaft = Enumerable.Range(1, at).Select(d => (Depth: d, Run: Math.Min(d + 1, tip) - Math.Max(d, top))).Where(x => x.Run > 1e-9).ToList();
        var tipSoil = Soil(spt[at - 1].Soil);

        var aoki = Result("Aoki-Velloso", tipSoil.K * N(at) / f1 * area,
            around * shaft.Sum(x => Soil(spt[x.Depth - 1].Soil) is var s ? s.Alpha * s.K * N(x.Depth) / (2 * f1) * x.Run : 0));

        // N da ponta: média dela com a leitura de cima e a de baixo; as do fuste vão de 3 a 15, ou a 50 na estaca de deslocamento, sem as da ponta.
        var above = Math.Max(at - 1, 1);
        var limit = pile.Type is PileType.Franki or PileType.Precast ? MaxN : 15;
        var own = shaft.Where(x => x.Depth < at - 1).ToList();
        var nl = (own.Count > 0 ? own : shaft).Select(x => (double)Math.Clamp(N(x.Depth), 3, limit)).DefaultIfEmpty(3).Average();
        var decourt = Result("Décourt-Quaresma", Factors(pile.Type, tipSoil.Group).Tip * tipSoil.C * (N(above) + N(at) + N(at + 1)) / 3.0 * area,
            around * 10 * (nl / 3 + 1) * shaft.Sum(x => Factors(pile.Type, Soil(spt[x.Depth - 1].Soil).Group).Shaft * x.Run));
        // Segurança parcial do próprio método: 4 na ponta e 1,3 no atrito.
        return [aoki, decourt with { Allowable = Math.Min(decourt.Allowable, decourt.Tip / 4 + decourt.Shaft / 1.3) }];

        PileSoilResult Result(string method, double rp, double rl)
        {
            if (pile.Type is PileType.ContinuousAuger or PileType.BoredWithFluid)
                rp = Math.Min(rp, rl);
            return new(method, rp, rl, (rp + rl) / 2);
        }
    }

    /// <summary>
    /// Fuste moldado no local (NBR 6122:2019, Tabela 4): γc, fck (MPa), tensão de serviço até a qual a armadura é a mínima (MPa; zero quando é sempre
    /// calculada), comprimento mínimo da armadura (m; infinito: a estaca toda) e taxa máxima usada. Nulo na pré-moldada.
    /// </summary>
    public static (double GammaC, double Fck, double PlainStress, double BarLength, double MaxRatio)? Shaft(PileType type, ExposureClass exposure)
    {
        var harsh = exposure >= ExposureClass.III;
        return type switch
        {
            PileType.ContinuousAuger or PileType.BoredWithFluid => harsh ? (3.6, 40, 6, 4, 0.04) : (2.7, 30, 6, 4, 0.04),
            PileType.Bored => harsh ? (5.0, 40, 5, 2, 0.04) : (3.1, 25, 5, 2, 0.04),
            PileType.Strauss => (2.5, 20, 5, 2, 0.04),
            PileType.Franki => (1.8, 20, 0, double.PositiveInfinity, 0.04),
            PileType.Root => (1.6, 20, 0, double.PositiveInfinity, 0.06),
            _ => null,
        };
    }
}
