using Reacao.Codes.Concrete.Foundations;
using Reacao.Codes.Design;
using Reacao.Core.Model;

namespace Reacao.Codes.Tests.Concrete;

/// <summary>
/// Fundação gravada no modelo (formato 24) levada às funções de base, já testadas em conta fechada (ABNT NBR 6118:2023,
/// 22.6 e 22.7; divisa e associada pelo equilíbrio de AssociatedFootings).
/// </summary>
public class FoundationRecordTests
{
    private static readonly (double, double)[] Nodes = [(0, 0), (0, 0), (5, 0), (4, 0)];

    private static (double X, double Y) At(int n) => Nodes[n];

    [Fact]
    public void FootingGoesToTheFootingFacade()
    {
        var f = new Foundation(1, FoundationKind.Footing, [new(1, 0.4, 0.4)], 2, 2, 0.6, 0.05, 30_000) { SoilPressure = 300 };
        IReadOnlyList<FoundationLoad> loads = [new("ELS", false, 1000), new("ELU", true, 1400)];
        var r = FoundationDesigner.Check(f, _ => loads, At);
        var direct = FoundationDesigner.Footing(1, new FootingData(2, 2, 0.6, 0.4, 0.4, 0.05, 30, 300), loads);
        Assert.Equal(direct.Checks.Select(k => k.Utilization), r.Checks.Select(k => k.Utilization));
        Assert.Contains(FoundationDesigner.Check(f with { OffsetX = 0.2 }, _ => loads, At).Notes, n => n.Id == "SAPATA_DESLOCADA");
    }

    [Fact]
    public void SavedMeshBelowTheTieFails()
    {
        // Sapata 2 × 2 × 0,6, Nd = 1400: tirante T = Nd·(a − ap)/(8d) (22.6, modelo de bielas). Malha gravada de 4 φ8 em a
        // contra As,a: falha; sem barra em b, a direção b fica com a escolha automática.
        var f = new Foundation(1, FoundationKind.Footing, [new(1, 0.4, 0.4)], 2, 2, 0.6, 0.05, 30_000) { SoilPressure = 300 };
        IReadOnlyList<FoundationLoad> loads = [new("ELS", false, 1000), new("ELU", true, 1400)];
        var plain = FoundationDesigner.Check(f, _ => loads, At);
        Assert.DoesNotContain(plain.Checks, k => k.Id == "ARMADURA_ADOTADA");
        var need = plain.Checks.Single(k => k.Id == "BIELA_PILAR").Trail.Symbols.Single(s => s.Name == "As,a").Value / 1e4;
        var r = FoundationDesigner.Check(f with { Bars = [new("a", 0.008, 4)] }, _ => loads, At);
        Assert.Equal(need / (4 * Math.PI * 0.008 * 0.008 / 4), r.Checks.Single(k => k.Id == "ARMADURA_ADOTADA").Utilization, 9);
        Assert.Equal(CheckStatus.Fails, r.Status);
        Assert.Equal(CheckStatus.Ok, FoundationDesigner.Check(f with { Bars = [new("a", 0.0125, 12)] }, _ => loads, At).Status);
    }

    [Fact]
    public void SoilFrictionFromTheFileChecksTheSliding()
    {
        // Formato 42: μ gravado na fundação. FS·H ≤ μ·(N + W): H = 50 kN (30, 40), N = 1000, W = 25·2·2·0,6 = 60 kN.
        var f = new Foundation(1, FoundationKind.Footing, [new(1, 0.4, 0.4)], 2, 2, 0.6, 0.05, 30_000) { SoilPressure = 300, SoilFriction = 0.5 };
        IReadOnlyList<FoundationLoad> loads = [new("ELS", false, 1000, Ha: 30, Hb: 40), new("ELU", true, 1400)];
        var r = FoundationDesigner.Check(f, _ => loads, At);
        Assert.Equal(1.5 * 50 / (0.5 * 1060), r.Checks.Single(k => k.Id == "DESLIZAMENTO").Utilization, 9);
        Assert.DoesNotContain(r.Notes, n => n.Id == "DESLIZAMENTO");
    }

    [Fact]
    public void FillOverTheFootingAddsToTheSoilAndHoldsTheUplift()
    {
        // Sapata 2 × 2 × 0,6 com 1 m de aterro (formato 38), pilar 0,4 × 0,4: W = 25·2·2·0,6 + 18·1·(4 − 0,16) = 60 + 69,12
        // (18 kN/m³ quando só vem a altura, NBR 6120). Solo: (1000 + 129,12)/4/300; arrancamento: 100/(0,9·129,12).
        var f = new Foundation(1, FoundationKind.Footing, [new(1, 0.4, 0.4)], 2, 2, 0.6, 0.05, 30_000) { SoilPressure = 300, FillHeight = 1 };
        Assert.Equal(69.12, FoundationDesigner.FillWeight(f), 9);
        var r = FoundationDesigner.Check(f, _ => [new("ELS", false, 1000), new("ELU", true, -100)], At);
        Assert.Equal(1129.12 / 4 / 300, r.Checks.Single(k => k.Id == "SOLO").Utilization, 9);
        Assert.Equal(100 / (0.9 * 129.12), r.Checks.Single(k => k.Id == "ARRANCAMENTO").Utilization, 9);
        Assert.Equal(20 * 1 * 3.84, FoundationDesigner.FillWeight(f with { FillUnitWeight = 20 }), 9);
    }

    [Fact]
    public void EdgeFootingComparesTheRequiredWidth()
    {
        // Sapata 2,0 (ao longo da viga) × 1,5, pilar 0,3 na divisa: e = 0,85, folga 0; viga até o nó 2, ℓ = 5.
        var f = new Foundation(1, FoundationKind.EdgeFooting, [new(1, 0.3, 0.3)], 2, 1.5, 0.6, 0.05, 30_000)
        { SoilPressure = 300, LeverNode = 2, OffsetX = 0.85 };
        var r = FoundationDesigner.Check(f, _ => [new("ELS", false, 800)], At);
        var direct = AssociatedFootings.Edge(800, 5, 2, 0.3, 0, 300);
        Assert.Equal(direct.Width / 1.5, r.Checks.Single(k => k.Id == "SOLO").Utilization, 9);
    }

    [Fact]
    public void CombinedFootingCentredOnTheResultantHasUniformPressure()
    {
        // Pilares 600 e 400 kN a 4 m: resultante a 1,6 m do pilar 1; sapata 6 × 1 × 0,8 centrada nela, com o peso
        // 25·6·1·0,8 = 120 kN: σ = 1120/6.
        var f = new Foundation(1, FoundationKind.CombinedFooting, [new(1, 0.3, 0.3), new(3, 0.3, 0.3)], 6, 1, 0.8, 0.05, 30_000)
        { SoilPressure = 200, OffsetX = 1.6 };
        var r = FoundationDesigner.Check(f, n => [new("ELS", false, n == 1 ? 600 : 400)], At);
        Assert.Equal(1120 / 6.0 / 200, r.Checks.Single(k => k.Id == "SOLO").Utilization, 3);
    }

    [Fact]
    public void CombinedFootingKeepsTheCombinationThatPullsOneColumn()
    {
        // A mesma sapata com o vento que traciona o pilar 1 (−100 kN) e comprime o 2 (400 kN): N = 420 kN com o peso,
        // M = 100·1,6 + 400·2,4 = 1120 kN·m, e = 2,667 m, contato 3·(3 − e) = 1 m, σ = 2·420/1 = 840 kPa. Antes essa combinação
        // era descartada e a sapata saía "atende" só com a gravidade.
        var f = new Foundation(1, FoundationKind.CombinedFooting, [new(1, 0.3, 0.3), new(3, 0.3, 0.3)], 6, 1, 0.8, 0.05, 30_000)
        { SoilPressure = 200, OffsetX = 1.6 };
        var r = FoundationDesigner.Check(f, n => [new("ELS G", false, n == 1 ? 600 : 400), new("ELS V", false, n == 1 ? -100 : 400),
            new("ELU V", true, n == 1 ? -300 : 100)], At);
        var soil = r.Checks.Single(k => k.Id == "SOLO");
        Assert.Equal("ELS V", soil.Combination);
        Assert.Equal(840 / 200.0, soil.Utilization, 3);
        // Arrancamento pela soma dos dois pilares: 200 kN contra 0,9·120.
        Assert.Equal(200 / 108.0, r.Checks.Single(k => k.Id == "ARRANCAMENTO").Utilization, 9);
    }

    [Fact]
    public void RegularPileCapGoesToBlevotAndAnyLayoutToTheGeneralModel()
    {
        var piles = new FoundationPile[] { new(0.6, 0.6), new(-0.6, 0.6), new(-0.6, -0.6), new(0.6, -0.6) };
        var f = new Foundation(1, FoundationKind.PileCap, [new(1, 0.4, 0.4)], 1.8, 1.8, 0.9, 0.05, 30_000)
        { Piles = piles, PileDiameter = 0.4, PileCapacity = 400 };
        IReadOnlyList<FoundationLoad> loads = [new("ELS", false, 1200), new("ELU", true, 1680)];
        var r = FoundationDesigner.Check(f, _ => loads, At);
        var direct = FoundationDesigner.PileCapCheck(1, new PileCapData(4, 0.6 * Math.Sqrt(2), Math.PI / 4, 0.9, 0.4, 0.4, 0.4, 400, 0.05, 30) { Weight = 25 * 1.8 * 1.8 * 0.9 }, loads);
        Assert.Equal(direct.Checks.Select(k => k.Utilization), r.Checks.Select(k => k.Utilization).Select(u => Math.Round(u, 12)), new ToleranceComparer());

        // Três estacas em L, pilar sobre a do canto deslocado: reações com o pilar fora do centroide e o peso do bloco
        // (25·1,8·1,8·0,9 = 72,9 kN) no centroide das estacas, sem momento.
        var odd = f with { Piles = [new(0.8, 0), new(-0.4, 0), new(-0.4, 1.2)] };
        var g = FoundationDesigner.Check(odd, _ => loads, At);
        var expected = PileCap.Reactions([(0.8, 0), (-0.4, 0), (-0.4, 1.2)], 1200 + 72.9, -1200 * 0.4, -1200 * 0);
        Assert.Equal(expected.Max() / 400, g.Checks.Single(k => k.Id == "ESTACAS").Utilization, 9);
        Assert.Contains(g.Checks, k => k.Id == "BIELA_ESTACA");
    }

    [Fact]
    public void SavedPileCapMeshIsCheckedOrMarkedNotChecked()
    {
        // Quatro estacas em quadrado (Blévot, 22.7): duas filas em cada direção, cada uma com o tirante de As da trilha.
        // 4 φ10 em a (2 por fila) não cobrem; 2·As por direção com φ20 cobrem.
        var piles = new FoundationPile[] { new(0.6, 0.6), new(-0.6, 0.6), new(-0.6, -0.6), new(0.6, -0.6) };
        var f = new Foundation(1, FoundationKind.PileCap, [new(1, 0.4, 0.4)], 1.8, 1.8, 0.9, 0.05, 30_000)
        { Piles = piles, PileDiameter = 0.4, PileCapacity = 400 };
        IReadOnlyList<FoundationLoad> loads = [new("ELS", false, 1200), new("ELU", true, 1680)];
        var tie = FoundationDesigner.Check(f, _ => loads, At).Checks.Single(k => k.Id == "BIELA_PILAR").Trail.Symbols.Single(x => x.Name == "As").Value / 1e4;
        var weak = FoundationDesigner.Check(f with { Bars = [new("a", 0.010, 4)] }, _ => loads, At);
        Assert.Equal(2 * tie / (4 * Math.PI * 0.01 * 0.01 / 4), weak.Checks.Single(k => k.Id == "ARMADURA_ADOTADA").Utilization, 9);
        Assert.Equal(CheckStatus.Fails, weak.Status);
        var bars = (int)Math.Ceiling(2 * tie / (Math.PI * 0.02 * 0.02 / 4));
        Assert.True(FoundationDesigner.Check(f with { Bars = [new("a", 0.020, bars), new("b", 0.020, bars)] }, _ => loads, At).Checks.Single(k => k.Id == "ARMADURA_ADOTADA").Utilization <= 1);

        // Três estacas em triângulo (tirantes fora de a e b): com barras gravadas, "não verificada", nunca "atende".
        var triangle = f with { Piles = [new(0.7, 0), new(-0.35, 0.35 * Math.Sqrt(3)), new(-0.35, -0.35 * Math.Sqrt(3))], Bars = [new("a", 0.016, 6)] };
        var t = FoundationDesigner.Check(triangle, _ => loads, At);
        Assert.Equal(CheckStatus.NotChecked, t.Status);
        Assert.Contains(t.Notes, n => n.Id == "MALHA_NAO_VERIFICADA");
    }

    private sealed class ToleranceComparer : IEqualityComparer<double>
    {
        public bool Equals(double x, double y) => Math.Abs(x - y) < 1e-9;

        public int GetHashCode(double obj) => 0;
    }
}
