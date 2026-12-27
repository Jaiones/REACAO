using Reacao.Codes.Concrete;
using Reacao.Codes.Concrete.Beams;

namespace Reacao.Codes.Tests.Concrete;

/// <summary>
/// Fissuração da laje trecho a trecho (ABNT NBR 6118:2023, 17.3.2.1.1) contra a integração direta da curvatura: numa faixa
/// isostática a carga não muda os momentos e o trabalho virtual (Martha, Análise de Estruturas, 2. ed., 2017, cap. 4) dá a
/// flecha exata.
/// </summary>
public sealed class SlabCrackingTests
{
    private static readonly ConcreteDesignParameters C30 = new(30);
    private const double Ecs = 26838e3;

    private static double Ratio(double m, bool _) =>
        BeamDeflection.Stiffness(1, 0.12, 0.09, 4e-4, m, C30, Ecs) is var s ? s.EI / (Ecs * s.Ic) : 0;

    [Fact]
    public void Simply_supported_strip_is_between_the_gross_and_the_critical_section()
    {
        // Mr = 1,5·fct,m·h²/6 = 10,43 kN·m/m; M no meio 1,3·Mr. A flecha no meio pela carga unitária ali (m̄ = x/2) usa outro
        // peso que a energia da carga real; numa faixa com carga uniforme os dois fatores ficam a menos de 4 %.
        const int n = 2000;
        var peak = 1.3 * 1.5 * C30.Fctm * 0.12 * 0.12 / 6;
        var x = Enumerable.Range(0, n).Select(i => (i + 0.5) / n).ToList();
        double M(double t) => 4 * peak * t * (1 - t);
        var factor = SlabCracking.Factor(x.Select(t => new SlabPatch(1.0 / n, M(t))), Ratio, 0.2);
        double Unit(double t) => Math.Min(t, 1 - t) / 2;
        var exact = x.Sum(t => M(t) * Unit(t) / Ratio(M(t), true)) / x.Sum(t => M(t) * Unit(t));
        Assert.Equal(exact, factor, 0.04 * exact);
        var critical = SlabCracking.Factor(x.Select(t => new SlabPatch(1.0 / n, M(t))), Ratio, 0.2, critical: 1);
        Assert.Equal(1 / Ratio(peak, true), critical, 0.001);
        Assert.InRange(factor, 1.2, 0.9 * critical);
    }

    [Fact]
    public void Uncracked_slab_keeps_the_gross_stiffness_and_both_faces_crack()
    {
        Assert.Equal(1, SlabCracking.Factor([new(1, 5, 4, 2), new(1, -5, 3, 1)], Ratio, 0.2), 12);
        Assert.Equal(1 / Ratio(-20, true), SlabCracking.Factor([new(1, -20)], Ratio, 0.2), 12);
        // Seção crítica: a do vão, ou a do apoio no balanço.
        Assert.Equal(1 / Ratio(15, true), SlabCracking.Factor([new(1, 15), new(1, -20)], Ratio, 0.2, critical: 1), 12);
        Assert.Equal(1 / Ratio(-20, true), SlabCracking.Factor([new(1, 15), new(1, -20)], Ratio, 0.2, critical: -1), 12);
        // Só torção: a rigidez da média das duas direções, sem momento nelas, fica a integral.
        Assert.Equal(1, SlabCracking.Factor([new(1, 0, 0, 30)], Ratio, 0.2), 12);
    }

    [Fact]
    public void Long_term_age_defaults_to_the_loading_age_and_reduces_creep()
    {
        // 17.3.2.1.2: ξ(1) = 0,677 e ξ(6) = 0,68·0,996⁶·6^0,32 = 1,178; αf = 2 − ξ(t0).
        Assert.Equal(1, ConcreteCriteria.Default.LongTermLoadingMonths);
        var late = ConcreteCriteria.FromOptions(new Dictionary<string, string> { [ConcreteCriteriaKeys.LongTermLoadingMonths] = "6" });
        Assert.Equal((30, 6), (late.LoadingAge, late.LongTermLoadingMonths));
        Assert.Equal(1.323, BeamDeflection.CreepFactor(1), 0.001);
        Assert.Equal(0.822, BeamDeflection.CreepFactor(6), 0.001);
    }
}
