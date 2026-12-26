using Reacao.Codes.Concrete;
using Reacao.Codes.Concrete.Foundations;
using Reacao.Codes.Design;

namespace Reacao.Codes.Tests.Concrete;

/// <summary>
/// Fachada das fundações para a janela do módulo: confere que leva os esforços às funções de base, já testadas em
/// conta fechada (sapata rígida e blocos de Blévot, ABNT NBR 6118:2023, 22.6 e 22.7).
/// </summary>
public class FoundationDesignerTests
{
    private static readonly FootingData Footing = new(2, 2, 0.6, 0.4, 0.4, 0.05, 30, 300);

    [Fact]
    public void ColumnPullingTheFootingIsCheckedAgainstItsWeight()
    {
        // Pilar tracionado no ELU (Nd = −40 kN): equilíbrio com o peso favorável W/1,2 = 60/1,2 = 50 kN (ABNT NBR 6122:2019, 6.2.1.1.2), aproveitamento 40/50.
        // Em serviço N = −80 kN supera o peso (60 kN): a base toda descola e o solo sai infinito, em vez de sumir.
        var r = FoundationDesigner.Footing(1, Footing, [new("ELS", false, -80), new("ELU", true, -40)]);
        Assert.Equal(40 / 50.0, r.Checks.Single(k => k.Id == "ARRANCAMENTO").Utilization, 9);
        Assert.True(double.IsPositiveInfinity(r.Checks.Single(k => k.Id == "SOLO").Utilization));
        Assert.Equal(CheckStatus.Fails, r.Status);

        var cap = new PileCapData(2, 0.6, 0, 0.8, 0.4, 0.4, 0.4, 600, 0.05, 30);
        var pulled = FoundationDesigner.PileCapCheck(1, cap, [new("ELS", false, 100), new("ELU", true, -5.3), new("ELU2", true, 140)]);
        Assert.Contains(pulled.Notes, n => n.Id == "ARRANCAMENTO" && n.Kind == CriteriaIssueKind.Error && n.Message.Contains("ELU"));
    }

    [Fact]
    public void FootingChecksTheSoilInServiceAndTheStrutsAtUltimate()
    {
        var r = FoundationDesigner.Footing(7, Footing, [new("ELS", false, 1000, Ha: 10), new("ELU", true, 1400)]);
        Assert.Equal(7, r.MemberId);
        var soil = r.Checks.Single(k => k.Id == "SOLO");
        // Ha = 10 kN no topo vira Ma = 10·0,6 = 6 kN·m na base; com o peso W = 25·2·2·0,6 = 60 kN, N = 1060 e e = 6/1060,
        // dentro do núcleo: σmáx = N/A·(1 + 6e/a).
        Assert.Equal(1060 / 4.0 * (1 + 6 * (6 / 1060.0) / 2) / 300, soil.Utilization, 5);
        var strut = r.Checks.Single(k => k.Id == "BIELA_PILAR");
        var (tauSd, tauRd2) = SpreadFooting.ColumnFaceShear(1400, 2, 2, 0.4, 0.4, 0.54, new ConcreteDesignParameters(30));
        Assert.Equal(tauSd / tauRd2, strut.Utilization, 9);
        // Tirante 11,93 cm² contra a mínima de laje em duas direções (19.3.3.2, Tabela 19.1): 0,67·ρmín·h = 0,67·0,150 %·60 cm
        // = 6,03 cm²/m em 2 m de largura, 12,06 cm². A 22.6.4.1.1 não dá mínima para a sapata rígida; a de laje vale aqui.
        var minimum = Reacao.Codes.Concrete.Slabs.SlabMinimumSteel.PerMeter(Reacao.Codes.Concrete.Slabs.SlabSteelPosition.PositiveTwoWay, 0.6, 0.54, new ConcreteDesignParameters(30));
        Assert.Equal(0.67 * 0.0015 * 0.6, minimum, 6);
        Assert.Equal(Math.Max(StrutAndTie.TieSteel(SpreadFooting.Tie(1400, 2, 0.4, 0.54)!.Value), 2 * minimum) * 1e4, strut.Trail.Symbols.Single(s => s.Name == "As,a").Value, 9);
        Assert.Equal(CheckStatus.Ok, r.Status);
    }

    // Pilar leve de galpão com vento: N = 20 kN e Ma = 30 kN·m. Sem o peso, e = 1,5 m sai da base de 2 m e a biela dava
    // infinito. Com 0,9·W = 54 kN, e = 30/74 = 0,405 m > a/6: σmáx = 2·74/(3·2·(1 − 0,405)) e Nd,eq = σmáx·4 − 54.
    [Fact]
    public void TheFootingWeightHoldsTheBaseUnderALightColumnWithWind()
    {
        var r = FoundationDesigner.Footing(1, Footing, [new("ELU", true, 20, Ma: 30), new("ELS", false, 15, Ma: 20)]);
        var strut = r.Checks.Single(k => k.Id == "BIELA_PILAR");
        var equivalent = 2 * 74 / (3 * 2 * (1 - 30 / 74.0)) * 4 - 54;
        Assert.Equal(equivalent, strut.Trail.Symbols.Single(s => s.Name == "Nd,eq").Value, 9);
        Assert.Equal(CheckStatus.Ok, r.Status);

        // Tombamento com o peso favorável W/1,2 = 50 kN (ABNT NBR 6122:2019, 6.2.1.1.2): e = 30/70 contra a/2 = 1 m.
        Assert.Equal(30 / 70.0, r.Checks.Single(k => k.Id == "TOMBAMENTO").Utilization, 9);
    }

    // Equilíbrio de corpo rígido com o peso favorável W/1,2 = 50 kN (ABNT NBR 6122:2019, 6.2.1.1.2): e = M/(Nd + 50) contra a/2 = 1 m. Antes, a sapata que
    // tomba saía como biela infinita, e a combinação com o pilar tracionado não era vista (galpão 10 × 20 m, 25/12).
    [Fact]
    public void OverturningIsItsOwnFiniteCheckAndNotAnInfiniteStrut()
    {
        var over = FoundationDesigner.Footing(1, Footing, [new("ELS", false, 15), new("ELU 1", true, 20, Ma: 80), new("ELU 2", true, 20, Ma: 30)]);
        var check = over.Checks.Single(k => k.Id == "TOMBAMENTO");
        Assert.Equal(80 / 70.0, check.Utilization, 9);
        Assert.Equal("ELU 1", check.Combination);
        Assert.Equal("ELU 2", over.Checks.Single(k => k.Id == "BIELA_PILAR").Combination);
        Assert.All(over.Checks, k => Assert.True(double.IsFinite(k.Utilization)));
        Assert.Equal(CheckStatus.Fails, over.Status);

        // Pilar puxando 14 kN: sobram 36 kN na base; Mb = 30 + 20·0,6 = 42 kN·m tomba, com o arrancamento folgado (14/50).
        var pulled = FoundationDesigner.Footing(1, Footing, [new("ELS", false, 15), new("ELU", true, -14, Mb: 30, Hb: 20)]);
        Assert.Equal(42 / 36.0, pulled.Checks.Single(k => k.Id == "TOMBAMENTO").Utilization, 9);
        Assert.Equal(14 / 50.0, pulled.Checks.Single(k => k.Id == "ARRANCAMENTO").Utilization, 9);
        Assert.Equal(CheckStatus.Fails, pulled.Status);
    }

    [Fact]
    public void MissingCombinationsLeaveTheFoundationNotCheckedAndHorizontalForceIsNoted()
    {
        // Só ELU: o solo não foi conferido, então a sapata não pode sair "atende" (erro SEM_SERVICO).
        var onlyUltimate = FoundationDesigner.Footing(1, Footing, [new("ELU", true, 1400)]);
        Assert.Contains(onlyUltimate.Notes, n => n.Id == "SEM_SERVICO" && n.Kind == CriteriaIssueKind.Error);
        Assert.Equal(CheckStatus.NotChecked, onlyUltimate.Status);

        var cap = new PileCapData(2, 0.6, 0, 0.8, 0.4, 0.4, 0.4, 600, 0.05, 30);
        var onlyService = FoundationDesigner.PileCapCheck(1, cap, [new("ELS", false, 500)]);
        Assert.Contains(onlyService.Notes, n => n.Id == "SEM_ELU" && n.Kind == CriteriaIssueKind.Error);
        Assert.Equal(CheckStatus.NotChecked, onlyService.Status);

        // Com ELU só de tração as bielas não existem e o ARRANCAMENTO cobre a combinação: aí SEM_ELU é só nota.
        // Força horizontal: sem μ no critério, o deslizamento fica como nota com a maior H (3-4-5 = 50 kN).
        var pushed = FoundationDesigner.Footing(1, Footing, [new("ELS", false, 1000, Ha: 30, Hb: 40), new("ELU", true, 1400, Ha: 6)]);
        var sliding = Assert.Single(pushed.Notes, n => n.Id == "DESLIZAMENTO");
        Assert.Contains("50 kN em ELS", sliding.Message);
    }

    [Fact]
    public void SlidingIsCheckedWhenTheSoilFrictionIsGiven()
    {
        // ABNT NBR 6122:2019, 6.2.1.1.2, no ELU: Hd ≤ μ·(Nd + W/1,2)/1,4. Hd = 70 kN (42, 56), Nd = 280, W = 60, μ = 0,5
        // → 70·1,4/(0,5·(280 + 50)) = 98/165. A força horizontal só de serviço não entra.
        var r = FoundationDesigner.Footing(1, Footing with { SoilFriction = 0.5 }, [new("ELS", false, 200, Ha: 30, Hb: 40), new("ELU", true, 280, Ha: 42, Hb: 56)]);
        Assert.Equal(98 / 165.0, r.Checks.Single(k => k.Id == "DESLIZAMENTO").Utilization, 9);
        Assert.DoesNotContain(r.Notes, n => n.Id == "DESLIZAMENTO");
        // Sem μ, nota.
        Assert.Contains(FoundationDesigner.Footing(1, Footing, [new("ELS", false, 200, Ha: 30, Hb: 40), new("ELU", true, 280)]).Notes, n => n.Id == "DESLIZAMENTO");
    }

    [Fact]
    public void FlexibleFootingIsNotChecked()
    {
        var r = FoundationDesigner.Footing(1, Footing with { H = 0.4 }, [new("ELU", true, 1400)]);
        Assert.Equal(CheckStatus.NotChecked, r.Status);
        Assert.Contains(r.Notes, n => n.Id == "SAPATA_FLEXIVEL");
    }

    [Fact]
    public void PileCapChecksThePilesAndTheStruts()
    {
        // Duas estacas a ±0,6 m na direção de a: Ri = N/2 ± Ma·0,6/(2·0,6²).
        var cap = new PileCapData(2, 0.6, 0, 0.8, 0.4, 0.4, 0.4, 600, 0.05, 30);
        var r = FoundationDesigner.PileCapCheck(3, cap, [new("ELS", false, 1000, Ma: 100), new("ELU", true, 1400, Ma: 140)]);
        Assert.Equal((500 + 100 * 0.6 / 0.72) / 600, r.Checks.Single(k => k.Id == "ESTACAS").Utilization, 9);
        var direct = PileCap.DesignWithMoments(2, 0.6, 0.1, 1400, 0, 140, 0.74, 0.16, Math.PI * 0.04, new ConcreteDesignParameters(30)).Cap;
        Assert.Equal(direct.StressAtColumn / direct.LimitAtColumn, r.Checks.Single(k => k.Id == "BIELA_PILAR").Utilization, 9);
        Assert.Equal(direct.StressAtPile / direct.LimitAtPile, r.Checks.Single(k => k.Id == "BIELA_ESTACA").Utilization, 9);
        Assert.Equal(CheckStatus.Ok, r.Status);
    }

    [Fact]
    public void Base_that_lifts_puts_tension_on_the_top_of_the_overhang()
    {
        // Sapata 2,0 × 1,2 × 0,6 m, pilar 30 × 20, aterro de 1,4 m: w = 0,6·25 + 1,4·18 = 40,2 kN/m², W = 96,48 kN. ELU com
        // Nd = 40 kN e Md = 85 kN·m na direção de a. Distribuição plana numa direção com descolamento (equilíbrio da
        // resultante no terço do triângulo: contato 3·(a/2 − e), σmáx = 2N/(3·b·(a/2 − e)), como em SoilPressureUniaxial). Aba de 0,85 m do lado que sobe:
        // γ = 0,9: N = 126,83, contato 0,99 m &lt; 1,15 m, aba sem solo: Md = 0,9·40,2·0,85²/2 = 13,07 kN·m/m.
        // γ = 1,4: N = 175,07, e = 0,4855, contato 1,543 m, σmáx = 189,0; solo nos 0,393 m junto ao pilar:
        // Md = 1,4·40,2·0,85²/2 − 189,0/1,543·0,393³/6 = 20,33 − 1,24 = 19,09 kN·m/m (o pior).
        var f = new FootingData(2.0, 1.2, 0.6, 0.3, 0.2, 0.04, 30, 400) { Weight = 1.2 * 2.0 * 40.2 };
        Assert.Equal(13.07, FoundationDesigner.TopMoment(40, 0.9 * f.Weight, 85, 2.0, 1.2, 0.3), 2);
        Assert.Equal(19.09, FoundationDesigner.TopMoment(40, 1.4 * f.Weight, 85, 2.0, 1.2, 0.3), 1);
        // Sem armadura em cima, a face é concreto simples (NBR 6118:2023, 24.5.2.1 e 24.5.2.2): σct,Rd = 0,85·fctk,inf/1,68,
        // fctk,inf = 0,7·0,3·30^(2/3) = 2,0275 MPa, σct,Rd = 1,0258 MPa e Mrd = 1025,8·0,6²/6 = 61,55 kN·m/m: 19,09 passa sem armadura.
        var r = FoundationDesigner.Footing(1, f, [new("ELU", true, 40, 85), new("Rara", false, 30, 60)]);
        var k = r.Checks.Single(c => c.Id == "FLEXAO_FACE_SUPERIOR");
        Assert.Equal(19.09, k.Trail.All().SelectMany(x => x.Symbols).Single(x => x.Name == "Md").Value, 1);
        Assert.Equal(61.55, k.Trail.All().SelectMany(x => x.Symbols).Single(x => x.Name == "Mrd").Value, 2);
        Assert.Equal(19.09 / 61.55, k.Utilization, 2);
        Assert.Equal("24.5.2.1 e 24.5.2.2", k.Reference.Item);
        Assert.DoesNotContain(r.Notes, n => n.Id == "SAPATA_FACE_SUPERIOR");

        // Com sismo no modelo o concreto simples não vale (24.2): volta a armadura da face de cima, com a pendência.
        var seismic = FoundationDesigner.Footing(1, f with { PlainConcreteAllowed = false }, [new("ELU", true, 40, 85), new("Rara", false, 30, 60)]);
        Assert.Equal("22.6.4.1.3 e 17.3.5.2.1", seismic.Checks.Single(c => c.Id == "FLEXAO_FACE_SUPERIOR").Reference.Item);
        Assert.Contains(seismic.Notes, n => n.Id == "SAPATA_FACE_SUPERIOR");

        // fck acima de 40 MPa fica fora do concreto simples (24.3).
        Assert.Contains(FoundationDesigner.Footing(1, f with { FckMPa = 45 }, [new("ELU", true, 40, 85), new("Rara", false, 30, 60)]).Notes, n => n.Id == "SAPATA_FACE_SUPERIOR");

        // Base toda em contato: sem a verificação.
        Assert.DoesNotContain(FoundationDesigner.Footing(1, Footing, [new("ELU", true, 400, 20), new("Rara", false, 300, 10)]).Checks, c => c.Id == "FLEXAO_FACE_SUPERIOR");
    }
}
