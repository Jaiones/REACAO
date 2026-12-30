using Reacao.Codes.Concrete;
using Reacao.Codes.Concrete.Foundations;
using Reacao.Codes.Design;
using Reacao.Core.Model;

namespace Reacao.Codes.Tests.Concrete;

/// <summary>Ajuste automático da sapata que não atende ao solo (balanços iguais, rígida pela ABNT NBR 6118:2023, 22.6.1).</summary>
public class FootingResizeTests
{
    private static readonly IReadOnlyList<FoundationLoad> Loads = [new("ELS", false, 1200), new("ELU", true, 1680)];

    [Fact]
    public void FootingGrowsUntilTheSoilPasses()
    {
        // Pilar 0,4 × 0,4, sapata 2 × 2 × 0,6, σadm = 300: (1200 + 25·4·0,6)/4 = 315 > 300. Com 2,05: (1200 + 63,04)/4,2025
        // = 300,5 (não atende); com 2,10: (1200 + 66,15)/4,41 = 287,1. h = 0,6 ≥ (2,10 − 0,4)/3 = 0,57 continua rígida.
        var f = new Foundation(1, FoundationKind.Footing, [new(1, 0.4, 0.4)], 2, 2, 0.6, 0.05, 30_000)
        {
            SoilPressure = 300,
            Bars = [new("a", 0.0125, 11, 0.19), new("b", 0.0125, 11, 0.19)],
        };
        var r = FoundationDesigner.Resize(f, _ => Loads, _ => (0, 0));
        Assert.Equal((2.10, 2.10, 0.6), (r.After.A, r.After.B, r.After.H));
        // A malha gravada (11 φ12,5 = 13,5 cm²) não cobre o tirante 1680·1,7/(8·0,54)/fyd = 15,2 cm²: a sapata não cresce
        // por isso; as barras passam a ⌈11·15,2/13,5⌉ = 13 φ12,5, espaçadas (2,10 − 0,10)/12 = 16 cm.
        Assert.True(r.Ok);
        Assert.All(r.After.Bars!, b => Assert.Equal((13, (double?)0.16), (b.Count, b.Spacing)));
        Assert.Equal(1266.15 / 4.41 / 300, r.Check.Checks.Single(k => k.Id == "SOLO").Utilization, 9);
        Assert.Equal((2, 2), (r.Before.A, r.Before.B));

        var same = FoundationDesigner.Resize(r.After, _ => Loads, _ => (0, 0));
        Assert.False(same.Changed);
    }

    [Fact]
    public void Office_sizes_are_the_start_and_the_multiple_holds_while_it_grows()
    {
        var office = ConcreteCriteria.Default with { FootingMinSide = 0.8, FootingMinHeight = 0.6, FootingSideStep = 0.25 };
        // A do primeiro teste para em 2,10; com lados múltiplos de 25 cm, 2,25: (1200 + 25·2,25²·0,6)/2,25² = 252 < 300.
        var f = new Foundation(1, FoundationKind.Footing, [new(1, 0.4, 0.4)], 2, 2, 0.6, 0.05, 30_000) { SoilPressure = 300 };
        var r = FoundationDesigner.Resize(f, _ => Loads, _ => (0, 0), criteria: office);
        Assert.True(r.Ok);
        Assert.Equal((2.25, 2.25), (r.After.A, r.After.B));
        // Carga pequena: 0,60 × 0,60 × 0,30 já atende ao solo e vai às medidas do escritório; 0,80 sobe ao múltiplo 1,00.
        var small = f with { A = 0.6, B = 0.6, H = 0.3 };
        var light = FoundationDesigner.Resize(small, _ => [new("ELS", false, 50), new("ELU", true, 70)], _ => (0, 0), criteria: office);
        Assert.Equal((1.0, 1.0, 0.6), (light.After.A, light.After.B, light.After.H));
        Assert.Same(light.After, FoundationDesigner.WithOfficeSizes(light.After, office));
        Assert.Same(small, FoundationDesigner.WithOfficeSizes(small, ConcreteCriteria.Default));
    }

    [Fact]
    public void ShortCoverIsRaisedInsteadOfGrowingTheFooting()
    {
        // Sapata que atende ao solo com folga e tem cobrimento de 2,5 cm: antes crescia até 6 m sem resolver.
        var f = new Foundation(1, FoundationKind.Footing, [new(1, 0.4, 0.4)], 2.2, 2.2, 0.7, 0.025, 30_000) { SoilPressure = 300 };
        var r = FoundationDesigner.Resize(f, _ => Loads, _ => (0, 0));
        Assert.True(r.Ok);
        Assert.Equal((2.2, 2.2, 0.7), (r.After.A, r.After.B, r.After.H));
        Assert.Equal(Nbr6118.NominalCover(ConcreteKind.Reinforced, CoverElement.SoilContact, ConcreteCriteria.Default.Exposure), r.After.Cover);
    }

    [Fact]
    public void ResizedFootingStaysRigid()
    {
        // σadm = 100: a² ≥ (1200 + W)/100 pede a ≈ 3,6 m; h sobe para (a − 0,4)/3 em múltiplo de 5 cm.
        var f = new Foundation(1, FoundationKind.Footing, [new(1, 0.4, 0.4)], 2, 2, 0.6, 0.05, 30_000) { SoilPressure = 100 };
        var r = FoundationDesigner.Resize(f, _ => Loads, _ => (0, 0));
        Assert.True(r.Ok, string.Join("; ", r.Check.Checks.Select(k => $"{k.Id} {k.Utilization:F3}")) + $" {r.After.A} {r.After.H} {r.Check.Status} " + string.Join("; ", r.Check.Notes.Select(n => n.ToString())));
        Assert.True(SpreadFooting.IsRigid(r.After.A, r.After.B, 0.4, 0.4, r.After.H));
        Assert.True(r.After.H > 0.6);
    }

    // Bastos, "Sapatas de fundação" (UNESP Bauru, out/2023), Exemplo 1: pilar 80 × 20 cm, N = 1250 kN, σadm = 260 kPa, C25.
    private static readonly Foundation Bastos = new(1, FoundationKind.Footing, [new(1, 0.8, 0.2)], 4, 3, 1.1, 0.05, 25_000)
    {
        SoilPressure = 260,
        Bars = [new("a", 0.0125, 20, 0.15), new("b", 0.0125, 27, 0.15)],
    };

    private static readonly IReadOnlyList<FoundationLoad> BastosLoads = [new("ELS", false, 1250), new("ELU", true, 1750)];

    [Fact]
    public void Trim_reaches_the_book_size_from_an_oversized_footing_and_stops_there()
    {
        // O livro estima peso e aterro em 10 % de N (125 kN) e chega a 2,65 × 2,05 m. Com o peso próprio calculado (sem aterro):
        // 2,55 × 1,95 × 0,60 dá (1250 + 74,6)/4,97/260 = 1,02; 2,60 × 2,00 × 0,60 dá (1250 + 78)/5,2/260 = 0,98.
        var r = FoundationDesigner.Resize(Bastos, _ => BastosLoads, _ => (0, 0), trim: true);
        Assert.True(r.Ok);
        Assert.Equal((2.60, 2.00, 0.60), (r.After.A, r.After.B, r.After.H));
        Assert.Equal((1250 + 25 * 2.6 * 2 * 0.6) / 5.2 / 260, r.Check.Checks.Single(k => k.Id == "SOLO").Utilization, 9);
        Assert.All(r.After.Bars!, b => Assert.True(b.Count < 20, $"{b.Position}: {b.Count}"));

        // Sem trim, a sapata que atende mantém as medidas; reduzir de novo não muda mais nada.
        var kept = FoundationDesigner.Resize(Bastos, _ => BastosLoads, _ => (0, 0)).After;
        Assert.Equal((4.0, 3.0, 1.1), (kept.A, kept.B, kept.H));
        var again = FoundationDesigner.Resize(r.After, _ => BastosLoads, _ => (0, 0), trim: true).After;
        Assert.Equal((2.60, 2.00, 0.60), (again.A, again.B, again.H));
    }

    [Fact]
    public void Trim_keeps_the_office_sizes()
    {
        // Lado múltiplo de 25 cm: de 2,60 × 2,00 sobe a 2,75 × 2,00 (a primeira base que atende); altura mínima 0,70.
        var office = ConcreteCriteria.Default with { FootingMinSide = 0.8, FootingMinHeight = 0.7, FootingSideStep = 0.25 };
        var r = FoundationDesigner.Resize(Bastos, _ => BastosLoads, _ => (0, 0), criteria: office, trim: true);
        Assert.True(r.Ok);
        Assert.Equal((2.75, 2.00, 0.70), (r.After.A, r.After.B, r.After.H));
    }

    [Fact]
    public void Sloped_footing_takes_much_less_concrete_for_the_same_soil()
    {
        var flat = FoundationDesigner.Resize(Bastos, _ => BastosLoads, _ => (0, 0), starters: 0.6, trim: true).After;
        var sloped = FoundationDesigner.Resize(Bastos with { EdgeHeight = Bastos.H }, _ => BastosLoads, _ => (0, 0), starters: 0.6, trim: true);
        Assert.True(sloped.Ok);
        // As esperas pedem h = 0,05 + 0,60 = 0,65 nas duas; h0 = 0,65/3 = 0,22, arredondado para 0,25.
        Assert.Equal((0.65, (double?)null), (flat.H, flat.EdgeHeight));
        Assert.Equal((2.60, 2.00, 0.65, 0.25), (sloped.After.A, sloped.After.B, sloped.After.H, sloped.After.EdgeHeight));
        Assert.True(FoundationDesigner.Volume(sloped.After) < 0.7 * FoundationDesigner.Volume(flat));
    }

    [Theory]
    [InlineData(0.70, 0.25)] // Exemplo 1 do livro: h = 70 e h0 = 25 cm (h/3 = 23,3)
    [InlineData(0.80, 0.30)] // Exemplo 3: h = 80 e h0 = 30 cm (h/3 = 26,7)
    [InlineData(1.00, 0.50)] // governa a rampa: 1,00 − 0,875·tan 30° = 0,495
    public void Edge_height_follows_the_book(double h, double h0) =>
        Assert.Equal(h0, FoundationDesigner.Slope(Bastos with { A = 2.65, B = 2.05, H = h }).EdgeHeight);

    [Fact]
    public void Low_footing_stays_flat() =>
        Assert.Null(FoundationDesigner.Slope(Bastos with { H = 0.29, EdgeHeight = 0.2 }).EdgeHeight);
}

/// <summary>Sapata piramidal (formato 43): volume pelo prismoide, peso no solo, aterro sobre as rampas e gancho na borda.</summary>
public class SlopedFootingTests
{
    // Sapata 2 × 2, h1 = 0,5 junto ao pilar 0,4 × 0,4, h0 = 0,2 na borda, folga do topo 2,5 cm (topo 0,45 × 0,45).
    private static Foundation Sloped() =>
        new(1, FoundationKind.Footing, [new(1, 0.4, 0.4)], 2, 2, 0.5, 0.05, 30_000) { SoilPressure = 300, EdgeHeight = 0.2 };

    [Fact]
    public void VolumeIsThePrismoid()
    {
        // Prismoide: V = A·B·h0 + (h1 − h0)/6·(A_base + A_topo + 4·A_meio) = 0,8 + 0,3/6·(4 + 0,2025 + 4·1,225²) = 1,31025 m³.
        Assert.Equal(1.31025, FoundationDesigner.Volume(Sloped()), 9);
        Assert.Equal(2.0, FoundationDesigner.Volume(Sloped() with { EdgeHeight = null }), 9);

        // Aterro de 1 m: 18·(1·(4 − 0,16) + 4·0,5 − 1,31025) = 18·4,52975.
        Assert.Equal(18 * 4.52975, FoundationDesigner.FillWeight(Sloped() with { FillHeight = 1 }), 9);
    }

    [Fact]
    public void SoilTakesTheSlopedWeight()
    {
        // (1000 + 25·1,31025)/4/300.
        IReadOnlyList<FoundationLoad> loads = [new("ELS", false, 1000), new("ELU", true, 1400)];
        var r = FoundationDesigner.Check(Sloped(), _ => loads, _ => (0, 0));
        Assert.Equal((1000 + 25 * 1.31025) / 4 / 300, r.Checks.Single(k => k.Id == "SOLO").Utilization, 9);

        // A sapata nasce flexível (0,5 < 1,6/3): o ajuste sobe h até ficar rígida, cresce a base e mantém h0 e a folga do
        // topo; (1250 + W)/a² ≤ 300 pede a = 2,10.
        var resized = FoundationDesigner.Resize(Sloped(), _ => [new("ELS", false, 1250), new("ELU", true, 1750)], _ => (0, 0));
        Assert.True(resized.Ok, $"{resized.After.A} {resized.After.H} {resized.Check.Status} " + string.Join("; ", resized.Check.Checks.Select(k => $"{k.Id} {k.Utilization:F3}")) + string.Join("; ", resized.Check.Notes));
        Assert.Equal((2.10, 0.2), (resized.After.A, resized.After.EdgeHeight));
    }

    [Fact]
    public void Top_face_uses_the_section_with_the_ramps()
    {
        // Retângulo 2,00 × 0,20 com trapézio de 2,00 a 0,45 × 0,30 em cima: área 0,7675 m², centroide a 0,204560 m da base,
        // I = 0,0128549 m⁴ (integrada em fatias), W do topo = I/(0,5 − 0,20456)/2 = 0,0217555 m³/m; h²/6 daria 0,0417.
        var f = new FootingData(2, 2, 0.5, 0.4, 0.4, 0.05, 30, 300) { Sloped = true, Ramp = (0.2, 0.45, 0.45) };
        var (w, mean) = f.FaceSection(true);
        Assert.Equal(0.0217555, w, 7);
        Assert.Equal(0.38375, mean, 9);
        Assert.Equal((0.25 / 6, 0.5), (f with { Sloped = false }).FaceSection(true));
    }

    [Fact]
    public void HookLegFitsTheEdgeHeight()
    {
        // φ12,5: D/2 + φ/2 + 8φ = 13,75 cm cabe em h1 − 2c = 40 cm, mas não em h0 − 2c = 10 cm, contados da face de baixo da barra.
        var model = new StructuralModel();
        model.AddNode(1, 0, 0, 0);
        model.Foundations = [Sloped() with { Bars = [new FoundationBars("a", 0.0125, 10)] }];
        var bar = ConcreteMemberDesigner.FoundationRebars(model, 1)!.Bars.Single();
        // Sem lugar para os 8φ do ângulo reto, o gancho é semicircular com 2φ retos (9.4.2.3): 6φ = 7,5 cm entre eixos, em pé.
        Assert.Equal(6, bar.Points.Count);
        Assert.Equal(6 * 0.0125, (bar.Points[1] - bar.Points[2]).Length, 9);
        Assert.Equal(5 * 0.0125, (bar.Points[0] - bar.Points[1]).Length, 9);
        Assert.True(bar.Points.Max(p => p.Z) - bar.Points[2].Z <= 0.10 - 0.0125 / 2 + 1e-9);
    }
}
