using Reacao.Codes.Concrete;
using Reacao.Codes.Concrete.Slabs;
using Reacao.Core.Model;
using Xunit;

namespace Reacao.Codes.Tests.Concrete;

/// <summary>
/// Tensões da laje protendida pela ABNT NBR 6118:2023: ato (17.2.4.3.2), compressão em serviço (17.2.4.4.1) e tração
/// do ELS-F e ELS-D pelo nível de protensão (17.2.4.4.2 e Tabela 13.4, com a Nota 2 das lajes lisas). Contas à mão por
/// faixa de 1 m: σ = N/h ± 6M/h².
/// </summary>
public sealed class PrestressedSlabStressesTests
{
    [Fact]
    public void Faces_of_a_one_metre_strip()
    {
        // N = −1000 kN/m e M = 10 kN·m/m em h = 0,20: N/h = −5000 e 6M/h² = 1500 kN/m².
        Assert.Equal((-6500.0, -3500.0), PrestressedSlabStresses.Faces(-1000, 10, 0.20));
    }

    [Fact]
    public void Transfer_uses_fckj_at_the_age_of_the_jacking()
    {
        // C30 aos 7 dias: fckj = 30·e^(0,25·(1 − √4)) = 30·e^−0,25 = 23,36 MPa (12.3.3); compressão até 0,7·fckj e tração
        // até 1,2·0,3·fckj^(2/3) (8.2.5).
        var fckj = 30 * Math.Exp(-0.25);
        Assert.Equal(fckj, PrestressedSlabStresses.Fckj(30, 7), 9);
        var c = PrestressedSlabStresses.Transfer(-2000, 0, 0.20, 30, 7);
        Assert.Equal(700 * fckj, c.CompressionLimit, 6);
        Assert.Equal(1.2 * 300 * Math.Pow(fckj, 2.0 / 3), c.TensionLimit, 6);
        Assert.Equal(10_000 / (700 * fckj), c.Utilization, 9);
    }

    [Fact]
    public void Service_checks_follow_the_prestress_level()
    {
        var fctm = 300 * Math.Pow(30, 2.0 / 3);
        // Limitada: ELS-F na frequente (0,7·1,5·fctm) com 0,6·fck; ELS-D na quase permanente (tração nula) com 0,45·fck.
        var f = Assert.Single(PrestressedSlabStresses.Service(-500, 5, 0.20, 30, PrestressLevel.Limited, CombinationKind.ServiceFrequent, false));
        Assert.Equal(18_000.0, f.CompressionLimit, 6);
        Assert.Equal(1.05 * fctm, f.TensionLimit, 6);
        var qp = Assert.Single(PrestressedSlabStresses.Service(-500, 5, 0.20, 30, PrestressLevel.Limited, CombinationKind.ServiceQuasiPermanent, false));
        Assert.Equal(13_500.0, qp.CompressionLimit, 6);
        Assert.Equal(0.0, qp.TensionLimit);
        Assert.True(qp.Ok); // −2500 ± 750: tudo comprimido
        Assert.False(PrestressedSlabStresses.Service(-100, 5, 0.20, 30, PrestressLevel.Limited, CombinationKind.ServiceQuasiPermanent, false).Single().Ok);
        // Completa: ELS-F na rara e ELS-D na frequente.
        Assert.Equal(1.05 * fctm, PrestressedSlabStresses.Service(0, 0, 0.2, 30, PrestressLevel.Complete, CombinationKind.ServiceRare, false).Single().TensionLimit, 6);
        Assert.Equal(0.0, PrestressedSlabStresses.Service(0, 0, 0.2, 30, PrestressLevel.Complete, CombinationKind.ServiceFrequent, false).Single().TensionLimit);
        // Parcial fora da laje lisa: só o ELS-W, que não é de tensão.
        Assert.Empty(PrestressedSlabStresses.Service(0, 0, 0.2, 30, PrestressLevel.Partial, CombinationKind.ServiceFrequent, false));
        // Laje lisa (Nota 2): ELS-F na frequente em qualquer nível.
        Assert.Equal(1.05 * fctm, PrestressedSlabStresses.Service(0, 0, 0.2, 30, PrestressLevel.Partial, CombinationKind.ServiceFrequent, true).Single().TensionLimit, 6);
    }

    [Fact]
    public void Unbonded_tendons_and_passive_steel_close_the_ultimate_moment()
    {
        // b = 1, d = 0,13, dp = 0,14, Ap = 4 cm², σp∞ = 1200 MPa, C30 (NBR 6118:2023, 17.2.2 c): ρp = 0,0004/0,14,
        // Δσp = 70 + 30/(300·ρp) = 105 MPa (vão/dp > 35); σpd = 1305/1,15 MPa. Bloco: σc = 0,85·30/1,4 MPa, λ = 0,8.
        var c30 = new ConcreteDesignParameters(30);
        var rho = 0.0004 / 0.14;
        Assert.Equal(1000 * (70 + 30 / (300 * rho)), PrestressedSlabFlexure.UnbondedIncrease(30, 0.0004, 1, 0.14, 40), 9);
        Assert.Equal(1000 * 420, PrestressedSlabFlexure.UnbondedIncrease(30, 1e-6, 1, 0.14, 20), 9);
        var sigmaPd = PrestressedSlabFlexure.SigmaPd(false, 1_200_000, 105_000, 1_710_000);
        Assert.Equal(1_305_000 / 1.15, sigmaPd, 6);

        // Md = 80 kN·m: Ap·σpd·(dp − y/2) não basta; σc·b·y·(d − y/2) = 80 − Ap·σpd·0,01 dá y e As = (σc·b·y − Ap·σpd)/fyd.
        var sc = 0.85 * 30_000 / 1.4;
        var tp = 0.0004 * sigmaPd;
        var y = 0.13 - Math.Sqrt(0.13 * 0.13 - 2 * (80 - tp * 0.01) / sc);
        var r = PrestressedSlabFlexure.Design(80, 1, 0.13, 0.14, 0.0004, sigmaPd, c30);
        Assert.Equal((sc * y - tp) / (500_000 / 1.15), r.As, 9);
        Assert.Equal(y / 0.8 / 0.13, r.XOverD, 9);
        Assert.True(r.Ok);
        Assert.Equal(0, PrestressedSlabFlexure.Design(30, 1, 0.13, 0.14, 0.0004, sigmaPd, c30).As);
        Assert.False(PrestressedSlabFlexure.Design(400, 1, 0.13, 0.14, 0.0004, sigmaPd, c30).Ok);
    }

    [Fact]
    public void Cracked_slab_with_prestress_force_balances_n_and_m()
    {
        // Sem força normal, o estádio II com N reproduz a flexão simples do BeamCracking (17.3.3.2, αe = 15).
        Assert.Equal(Reacao.Codes.Concrete.Beams.BeamCracking.SteelStress(1, 0.13, 5e-4, 30), PrestressedSlabCracking.SteelStress(1, 0.16, 0.13, 5e-4, 0, 30), 3);
        // Com N = −200 kN (cabo) e M = 30 kN·m: a resultante das tensões tem de devolver N e M em torno do meio da altura.
        var s = PrestressedSlabCracking.SteelStress(1, 0.16, 0.13, 5e-4, -200, 30);
        Assert.True(s > 0 && s < Reacao.Codes.Concrete.Beams.BeamCracking.SteelStress(1, 0.13, 5e-4, 30));
        // x pela compatibilidade: σs = 15·σc·(d − x)/x; com Fs = As·σs, Fc = Fs − N e Fc = b·x·σc/2.
        var fs = 5e-4 * s;
        var fc = fs + 200;
        // b·x·σc/2 = fc e σc = s·x/(15·(d − x)) ⇒ x²/(30·(d − x)) = fc/s; o momento confere.
        double G(double x) => x * x / (30 * (0.13 - x)) - fc / s;
        double lo = 1e-6, hi = 0.13 - 1e-9;
        for (var i = 0; i < 200; i++) { var mid = (lo + hi) / 2; if (G(mid) > 0) hi = mid; else lo = mid; }
        var x = (lo + hi) / 2;
        Assert.Equal(30, fc * (0.08 - x / 3) + fs * (0.13 - 0.08), 6);
        // Seção sem tração (N grande): sem fissura.
        Assert.Equal(0, PrestressedSlabCracking.SteelStress(1, 0.16, 0.13, 5e-4, -2000, 30));
    }

    [Fact]
    public void Cracked_factor_adds_the_prestress_compression_to_the_cracking_moment()
    {
        // 17.3.2.1.1 (Branson, α = 1,5) com σN na fissuração. Faixa de 1 m, h = 20 cm, d = 17 cm, As = 5 cm²/m, C30,
        // Ecs = 26,84 GPa: fr = 1,5·0,3·30^(2/3) = 4,345 MPa. σN = −1 MPa e σM = 4 MPa: Mr/Ma = 5,345/4 > 1, sem fissura.
        var c30 = new ConcreteDesignParameters(30);
        Assert.Equal(1, PrestressedSlabStresses.CrackedFactor(-5000, 3000, 0.20, 0.17, 5e-4, c30, 2.684e7), 12);
        // σM = 8 MPa: (Mr/Ma)³ = (5,345/8)³ = 0,298; αe = 7,824, x = 3,277 cm, III = 8,540e-5 m⁴, Ic = 6,667e-4 m⁴:
        // Ieq = 0,298·Ic + 0,702·III = 2,587e-4 → Ic/Ieq = 2,577.
        Assert.Equal(2.577, PrestressedSlabStresses.CrackedFactor(-9000, 7000, 0.20, 0.17, 5e-4, c30, 2.684e7), 3);
    }
}
