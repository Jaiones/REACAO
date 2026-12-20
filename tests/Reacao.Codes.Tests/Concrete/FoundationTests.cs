using Reacao.Codes.Concrete;
using Reacao.Codes.Concrete.Foundations;

namespace Reacao.Codes.Tests.Concrete;

/// <summary>
/// Sapatas (ABNT NBR 6118:2023, 22.6) e blocos sobre estacas (22.7) pelo modelo de bielas e tirantes (22.3), em conta
/// fechada pelo equilíbrio dos nós, no roteiro de J. Blévot e R. Frémy, "Semelles sur pieux", Annales de l'ITBTP,
/// n. 230, 1967.
/// </summary>
public class FoundationTests
{
    private static readonly ConcreteDesignParameters C25 = new(25);

    [Fact]
    public void FootingRigidityAndSoilPressure()
    {
        // 2,0 × 1,6 m, pilar 40 × 30, h = 0,55: (2,0 − 0,4)/3 = 0,533 e (1,6 − 0,3)/3 = 0,433 → rígida.
        Assert.True(SpreadFooting.IsRigid(2.0, 1.6, 0.40, 0.30, 0.55));
        Assert.False(SpreadFooting.IsRigid(2.0, 1.6, 0.40, 0.30, 0.50));

        // N = 1000, M = 100 na direção de a: e = 0,1 m, σ = 312,5·(1 ± 0,3) = 406,25 e 218,75 kN/m².
        var (max, min) = SpreadFooting.SoilPressure(1000, 100, 0, 2.0, 1.6)!.Value;
        Assert.Equal(406.25, max, 9);
        Assert.Equal(218.75, min, 9);
        Assert.Null(SpreadFooting.SoilPressure(1000, 400, 0, 2.0, 1.6)); // e = 0,4 > a/6
    }

    [Fact]
    public void FootingTieAndColumnShear()
    {
        // Nd = 1400 kN, a = 2,0, ap = 0,4, d = 0,50: T = 1400·1,6/4 = 560 kN; As = 12,88 cm².
        Assert.Equal(560, SpreadFooting.Tie(1400, 2.0, 0.40, 0.50)!.Value, 9);
        Assert.Equal(12.88e-4, StrutAndTie.TieSteel(560), 6);
        // d = 1,0 > 2·0,4: limitado a tg θ = 2 (d = 0,8). d = 0,2: tg θ = 0,5 < 0,57.
        Assert.Equal(1400 * 1.6 / 6.4, SpreadFooting.Tie(1400, 2.0, 0.40, 1.0)!.Value, 9);
        Assert.Null(SpreadFooting.Tie(1400, 2.0, 0.40, 0.20));

        // FSd = 1400·(1 − 0,12/3,2) = 1347,5; u0 = 1,4 m; τSd = 1347,5/(1,4·0,5) = 1925 kN/m².
        var (tau, tauRd2) = SpreadFooting.ColumnFaceShear(1400, 2.0, 1.6, 0.40, 0.30, 0.50, C25);
        Assert.Equal(1925, tau, 9);
        Assert.Equal(0.27 * 0.9 * 25_000 / 1.4, tauRd2, 6);
    }

    [Fact]
    public void TwoPileCapMatchesBlevot()
    {
        // Duas estacas a 1,2 m (r = 0,6), pilar 30 × 30 (c = ap/4 = 0,075), d = 0,7, Nd = 1000 kN:
        // T = Nd·(2e − ap)/(8d) = 1000·2,1/5,6 = 375 kN; tg θ = 0,7/0,525 = 1,333.
        var r = PileCap.Design(2, 0.6, 0.075, 1000, 0.7, 0.09, Math.PI * 0.15 * 0.15, C25);
        Assert.Equal(375, r.TieForce, 9);
        Assert.Equal(1.3333, r.TanTheta, 4);
        Assert.True(r.AngleOk);
        // sen²θ = 0,64: σ no pilar = 1000/(0,09·0,64) = 17 361; limite fcd1 = 0,85·0,9·17 857 = 13 661 → biela esmaga.
        Assert.Equal(17_361.1, r.StressAtColumn, 1);
        Assert.False(r.StrutsOk);
    }

    [Fact]
    public void ThreeAndFourPilesSplitTheRadialForceIntoSides()
    {
        // Componente radial H = (Nd/n)·(r − c)/d; lados: T = H/(2·sen(π/n)).
        var three = PileCap.Design(3, 0.7, 0.1, 1500, 0.8, 0.16, 0.07, C25);
        Assert.Equal(1500.0 / 3 * 0.6 / 0.8 / Math.Sqrt(3), three.TieForce, 9);
        var four = PileCap.Design(4, 0.85, 0.14, 2000, 0.9, 0.16, 0.07, C25);
        Assert.Equal(2000.0 / 4 * 0.71 / 0.9 / Math.Sqrt(2), four.TieForce, 9);
        Assert.Equal(StrutAndTie.StrutStrength(StrutNode.Ctt, C25), four.LimitAtPile);
    }

    [Fact]
    public void UniaxialUplift()
    {
        // N = 1000, M = 400 em a = 2,0 × b = 1,6: e = 0,4 > a/6; contato 3·(1,0 − 0,4) = 1,8 m;
        // σmáx = 2·1000/(3·1,6·0,6) = 694,4 kN/m². Resultante de 0,5·694,4·1,8·1,6 = 1000 kN.
        var (max, contact) = SpreadFooting.SoilPressureUniaxial(1000, 400, 2.0, 1.6)!.Value;
        Assert.Equal(1.8, contact, 12);
        Assert.Equal(694.44, max, 2);
        Assert.Equal(1000, 0.5 * max * contact * 1.6, 9);
        // Dentro do núcleo vale o trapézio; fora da base, nada.
        Assert.Equal(406.25, SpreadFooting.SoilPressureUniaxial(1000, 100, 2.0, 1.6)!.Value.Max, 9);
        Assert.Null(SpreadFooting.SoilPressureUniaxial(1000, 1000, 2.0, 1.6));
    }

    [Fact]
    public void MomentLoadsTheOutermostPiles()
    {
        // Duas estacas em x = ±0,6: R = 1000/2 ± 120·0,6/(2·0,6²) = 500 ± 100 (estática do bloco rígido).
        var (cap, r) = PileCap.DesignWithMoments(2, 0.6, 0.075, 1000, 0, 120, 0.7, 0.09, Math.PI * 0.15 * 0.15, C25);
        Assert.Equal(600, r.Max(), 9);
        Assert.Equal(400, r.Min(), 9);
        var asIfCentered = PileCap.Design(2, 0.6, 0.075, 1200, 0.7, 0.09, Math.PI * 0.15 * 0.15, C25);
        Assert.Equal(asIfCentered.TieForce, cap.TieForce, 9);

        // Quatro estacas nos cantos de um quadrado de 1,0 m: Σx² = Σy² = 1. Mx = 100, My = 50, N = 2000:
        // canto (+0,5; +0,5) = 500 + 50 + 25 = 575; canto (−0,5; −0,5) = 425.
        var four = PileCap.Reactions([(0.5, 0.5), (-0.5, 0.5), (-0.5, -0.5), (0.5, -0.5)], 2000, 100, 50);
        Assert.Equal([575, 525, 425, 475], four.Select(x => Math.Round(x, 9)).ToArray());
        Assert.Throws<ArgumentException>(() => PileCap.Reactions([(0, -0.6), (0, 0.6)], 1000, 0, 10));
    }

    [Fact]
    public void BiaxialUplift()
    {
        // Dentro do núcleo é o trapézio de SoilPressure; numa direção só, o triângulo de SoilPressureUniaxial.
        var inside = SpreadFooting.SoilPressureBiaxial(1000, 100, 50, 2.0, 1.6)!.Value;
        Assert.Equal(SpreadFooting.SoilPressure(1000, 100, 50, 2.0, 1.6)!.Value.Max, inside.Max, 1);
        Assert.Equal(1.0, inside.ContactRatio, 9);
        var oneWay = SpreadFooting.SoilPressureBiaxial(1000, 600, 0, 2.0, 1.6)!.Value;
        Assert.Equal(SpreadFooting.SoilPressureUniaxial(1000, 600, 2.0, 1.6)!.Value.Max, oneWay.Max, 0);

        // Contato num triângulo de catetos p = q = 1,2 m no canto de uma sapata 2 × 2: pirâmide de volume σ·p·q/6 = N com
        // centroide a p/4 do canto, então ea = eb = 1 − 0,3 = 0,7 m e σmáx = 6·1000/1,44 = 4166,7 kN/m²; contato 0,72/4 = 18 %.
        var corner = SpreadFooting.SoilPressureBiaxial(1000, 700, 700, 2.0, 2.0, 400)!.Value;
        Assert.Equal(4166.7, corner.Max, 4166.7 * 0.01);
        Assert.Equal(0.18, corner.ContactRatio, 0.005);
        Assert.Null(SpreadFooting.SoilPressureBiaxial(1000, 1000, 0, 2.0, 2.0));

        // Caso que parava em "não convergiu" (a busca linear não descia mais na malha): agora devolve o mínimo, igual
        // ao da malha mais fina a 1 %.
        var stalled = SpreadFooting.SoilPressureBiaxial(1255.006641021467, 852.9289658816018, 292.23703644803027, 1.6412685134640284, 2.379634902989322)!.Value;
        var fine = SpreadFooting.SoilPressureBiaxial(1255.006641021467, 852.9289658816018, 292.23703644803027, 1.6412685134640284, 2.379634902989322, 400)!.Value;
        Assert.Equal(fine.Max, stalled.Max, fine.Max * 0.01);
    }
}
