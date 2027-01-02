using Reacao.Codes.Concrete;
using Reacao.Codes.Concrete.Detailing;
using Reacao.Codes.Concrete.Foundations;
using Reacao.Codes.Design;
using Reacao.Core.Model;

namespace Reacao.Codes.Tests.Concrete;

/// <summary>
/// Bloco com estaca tracionada (ABNT NBR 6118:2023, 22.7.4.1.1) e armadura de suspensão (22.7.4.1.3): reações do bloco
/// rígido e equilíbrio dos nós à mão; a suspensão pelo exemplo 2 de P. S. Bastos, "Blocos de Fundação", UNESP, 2023, p. 42–45.
/// </summary>
public class PileCapUpliftTests
{
    private const double Fyd = 50 / 1.15; // kN/cm²

    private static double Value(MemberCheckResult r, string check, string symbol) =>
        r.Checks.Single(k => k.Id == check).Trail.Symbols.Single(s => s.Name == symbol).Value;

    private static readonly PileCapData TwoPiles = new(2, 0.6, 0, 0.8, 0.4, 0.4, 0.4, 600, 0.05, 30) { Weight = 12 };

    [Fact]
    public void CapOnOnePileIsCheckedForSplitting()
    {
        // P. S. Bastos, Blocos de Fundação, UNESP, 2023, item 5, p. 4: T = 0,25·P·(1 − ap/φe) em estribos horizontais fechados. Pilar 20 × 30 sobre
        // estaca φ 40: em a (20 cm) 0,25·560·0,5 = 70 kN; em b (30 cm) 35 kN.
        var f = new Foundation(1, FoundationKind.PileCap, [new(1, 0.2, 0.3)], 0.6, 0.6, 0.55, 0.05, 25_000)
        { PileDiameter = 0.4, PileCapacity = 450, Piles = [new(0, 0)] };
        var r = FoundationDesigner.Check(f, _ => [new("ELS", false, 400), new("ELU", true, 560)], _ => (0, 0));
        Assert.Equal(70, Value(r, "BLOCO_UMA_ESTACA", "Td,a"), 6);
        Assert.Equal(35, Value(r, "BLOCO_UMA_ESTACA", "Td,b"), 6);
        Assert.Equal(70 / Fyd, Value(r, "BLOCO_UMA_ESTACA", "As,estribos"), 6);
        Assert.Equal(560 / (Math.PI * 0.04) / (0.85 * 0.9 * 25_000 / 1.4), r.Checks.Single(k => k.Id == "BLOCO_UMA_ESTACA").Utilization, 6);
        Assert.Equal(CheckStatus.Ok, r.Status);
        Assert.True(PendingChecks.IsPending(r.Notes.Single(n => n.Id == "BLOCO_UMA_ESTACA")));
        // Gravados, 3 φ 6,3 fechados (1,87 cm², dois ramos) cobrem os 1,61 cm² e a pendência some.
        r = FoundationDesigner.Check(f with { Bars = [new(CapBars.Hoops, 0.0063, 3)] }, _ => [new("ELS", false, 400), new("ELU", true, 560)], _ => (0, 0));
        Assert.Equal(70 / Fyd / (6 * Math.PI * 0.63 * 0.63 / 4), r.Checks.Single(k => k.Id == "ARMADURA_FENDILHAMENTO").Utilization, 6);
        Assert.DoesNotContain(r.Notes, n => n.Id == "BLOCO_UMA_ESTACA");
        // No desenho, tudo dentro do cobrimento, e os horizontais por fora dos verticais, sem encostar.
        var drawn = Rebars(f with { Bars = [new(CapBars.Hoops, 0.008, 4)] });
        Assert.Equal(["F1.1", "F1.U", "F1.V"], drawn.Select(b => b.Mark).Order());
        Assert.All(drawn, b => Assert.All(new[] { 0, b.Count - 1 }.SelectMany(i => b.Points.Select(p => p + b.Direction * (i * b.Spacing))), p =>
        {
            Assert.InRange(Math.Max(Math.Abs(p.X), Math.Abs(p.Y)), 0, 0.3 - 0.05 - b.Diameter / 2 + 1e-9);
            Assert.InRange(p.Z, -0.55 + 0.05 + b.Diameter / 2 - 1e-9, -0.05 - b.Diameter / 2 + 1e-9);
        }));
        Assert.Equal(0.25 - 0.004 - 0.004 - 0.00315, drawn.Single(b => b.Mark == "F1.V").Points.Max(p => p.Y), 9);
        Assert.InRange(drawn.Single(b => b.Mark == "F1.V").Spacing, 0.10, 0.15);

        // Com momento, uma estaca não equilibra: continua sem verificação.
        r = FoundationDesigner.Check(f, _ => [new("ELS", false, 400), new("ELU", true, 560, Ma: 30)], _ => (0, 0));
        Assert.Contains(r.Notes, n => n.Id == "BIELAS_NAO_APLICAVEIS" && n.Kind == CriteriaIssueKind.Error);
    }

    [Fact]
    public void PileInTensionGetsAMirroredStrutModelWithTheTiesOnTop()
    {
        // Estacas a 1,2 m, d = 0,74. ELU: R = (100 + 12/1,2)/2 ± 240/1,2 = 255 e −145 kN. Biela espelhada de 0,6 − 0,4/4 = 0,5 m em
        // planta: tirante de cima 145·0,5/0,74 = 97,97 kN; sen²θ = 0,74²/(0,74² + 0,5²).
        var r = FoundationDesigner.PileCapCheck(1, TwoPiles, [new("ELS", false, 500), new("ELU", true, 100, Ma: 240)]);
        Assert.Equal(145, Value(r, "ESTACA_TRACIONADA", "Rt,d"), 6);
        Assert.Equal(145 * 0.5 / 0.74 / Fyd, Value(r, "ESTACA_TRACIONADA", "As,sup,a"), 6);
        Assert.Equal(0, Value(r, "ESTACA_TRACIONADA", "As,sup,b"), 9);
        Assert.Equal(145 / Fyd, Value(r, "ESTACA_TRACIONADA", "As,est"), 6);
        var sin2 = 0.74 * 0.74 / (0.74 * 0.74 + 0.25);
        Assert.Equal(145 / (0.16 * sin2) / (0.60 * (1 - 30 / 250.0) * 30_000 / 1.4), r.Checks.Single(k => k.Id == "ESTACA_TRACIONADA").Utilization, 6);
        Assert.Equal(CheckStatus.Ok, r.Status);
        Assert.Contains(r.Notes, n => n.Id == "ESTACA_TRACIONADA" && n.Message.Contains("145"));

        // O peso segura as duas estacas: nada a verificar em cima.
        Assert.DoesNotContain(FoundationDesigner.PileCapCheck(1, TwoPiles, [new("ELS", false, 500), new("ELU", true, 100, Ma: 60)]).Checks, k => k.Id == "ESTACA_TRACIONADA");
    }

    [Fact]
    public void ServiceTensionNeedsTheAllowableTensionOfTheProject()
    {
        // ELS: R = (100 + 12)/2 ± 100/1,2 = 139,33 e −27,33 kN. Com 10 % de 600 kN à tração: 27,33/60, maior que 139,33/600.
        IReadOnlyList<FoundationLoad> loads = [new("ELS", false, 100, Ma: 100), new("ELU", true, 140, Ma: 140)];
        double Use(double ratio) => FoundationDesigner.PileCapCheck(1, TwoPiles with { Settings = new() { UpliftRatio = ratio } }, loads).Checks.Single(k => k.Id == "ESTACAS").Utilization;
        Assert.True(double.IsPositiveInfinity(Use(0)));
        Assert.Equal((100 / 1.2 - 56) / 60, Use(0.1), 9);
        Assert.Equal((56 + 100 / 1.2) / 600, Use(1), 9);
    }

    [Fact]
    public void AnyLayoutPullsOnEveryRowOfPiles()
    {
        // Quatro estacas em (±0,8; ±0,5), h = 0,8 e d = 0,74: W = 25·2,3·1,7·0,8 = 78,2 kN. Nd = −400: −(400 − 78,2/1,2)/4 em cada estaca.
        // Duas filas em cada direção, cada uma com R·(0,8 − 0,1)/d em a e R·(0,5 − 0,1)/d em b.
        var f = new Foundation(1, FoundationKind.PileCap, [new(1, 0.4, 0.4)], 2.3, 1.7, 0.8, 0.05, 30_000)
        { Piles = [new(0.8, 0.5), new(-0.8, 0.5), new(-0.8, -0.5), new(0.8, -0.5)], PileDiameter = 0.4, PileCapacity = 600, FillHeight = 0 };
        IReadOnlyList<FoundationLoad> loads = [new("ELS", false, 1000), new("ELU 1", true, 1000), new("ELU 2", true, -400)];
        var bare = FoundationDesigner.Check(f, _ => loads, _ => (0, 0));
        var pull = (400 - 78.2 / 1.2) / 4;
        Assert.Equal(pull, Value(bare, "ESTACA_TRACIONADA", "Rt,d"), 6);
        Assert.Equal(2 * pull * 0.7 / 0.74 / Fyd, Value(bare, "ESTACA_TRACIONADA", "As,sup,a"), 6);
        Assert.Equal(2 * pull * 0.4 / 0.74 / Fyd, Value(bare, "ESTACA_TRACIONADA", "As,sup,b"), 6);
        Assert.True(bare.Status == CheckStatus.Ok, string.Join("; ", bare.Checks.Where(k => k.Utilization > 1).Select(k => $"{k.Id} {k.Utilization}")));

        // Com malha gravada, a de cima também precisa estar: 4 φ12,5 (4,91 cm²) em a e 4 φ10 (3,14) em b.
        FoundationBars[] mesh = [new("a", 0.020, 8), new("b", 0.020, 8)];
        var missing = FoundationDesigner.Check(f with { Bars = mesh }, _ => loads, _ => (0, 0));
        Assert.True(double.IsPositiveInfinity(missing.Checks.Single(k => k.Id == "ARMADURA_SUPERIOR_A").Utilization));
        var saved = f with { Bars = [.. mesh, new("superior a", 0.0125, 4), new("superior b", 0.010, 4)] };
        var full = FoundationDesigner.Check(saved, _ => loads, _ => (0, 0));
        Assert.Equal(2 * pull * 0.7 / 0.74 / Fyd / (Math.PI * 1.25 * 1.25), full.Checks.Single(k => k.Id == "ARMADURA_SUPERIOR_A").Utilization, 6);
        Assert.Equal(CheckStatus.Ok, full.Status);

        // No desenho: em cima, dentro do cobrimento, com os ganchos para baixo, e "b" por baixo de "a".
        var bars = Rebars(saved);
        var (topA, topB) = (bars.Where(b => b.Mark == "F1.3").ToList(), bars.Where(b => b.Mark == "F1.4").ToList());
        Assert.Equal((4, 4), (topA.Sum(b => b.Count), topB.Sum(b => b.Count)));
        Assert.All(topA, b => Assert.Equal(-0.05 - 0.0125 / 2, b.Points[1].Z, 9));
        Assert.All(topB, b => Assert.Equal(-0.05 - 0.0125 - 0.005, b.Points[1].Z, 9));
        Assert.All(topA.Concat(topB), b => Assert.True(b.Points[0].Z < b.Points[1].Z && b.Points[0].Z > -0.75));
    }

    // Os tirantes em a e b são os maiores entre as combinações, mesmo quando a biela mais tensionada é de outra: 1000 kN centrados
    // (250 por estaca) dão mais tensão no pilar; 700 kN com 288 kN·m dão 175 + 288/(4·0,8) = 265 kN nas estacas de um lado.
    [Fact]
    public void TiesComeFromTheCombinationThatPullsThemMost()
    {
        var f = new Foundation(1, FoundationKind.PileCap, [new(1, 0.4, 0.4)], 2.3, 1.7, 0.8, 0.05, 30_000)
        { Piles = [new(0.8, 0.5), new(-0.8, 0.5), new(-0.8, -0.5), new(0.8, -0.5)], PileDiameter = 0.4, PileCapacity = 600, FillHeight = 0 };
        var r = FoundationDesigner.Check(f, _ => [new("ELS", false, 500), new("ELU 1", true, 1000), new("ELU 2", true, 700, Ma: 288)], _ => (0, 0));
        Assert.Equal("ELU 1", r.Checks.Single(k => k.Id == "BIELA_PILAR").Combination);
        Assert.Equal(2 * 265 * 0.7 / 0.74 / Fyd, Value(r, "BIELA_PILAR", "As,x"), 6);
    }

    [Fact]
    public void SuspensionSteelFollowsTheBookWhenThePilesAreFarApart()
    {
        // Bastos: Nd = 7350 kN e n = 3 → 7350/(1,5·3·43,48) = 37,57 cm² (37,55 com fyd = 43,5). O limite é da NBR 6118: três alturas.
        MemberCheckResult Cap(double spacing) => FoundationDesigner.PileCapCheck(1,
            new(3, spacing / Math.Sqrt(3), 0, 0.6, 0.8, 0.8, 0.4, 9000, 0.05, 30), [new("ELS", false, 5250), new("ELU", true, 7350)]);
        Assert.Equal(7350 / (1.5 * 3 * Fyd), Value(Cap(1.81), "BIELA_ESTACA", "As,susp"), 6);
        Assert.Contains(Cap(1.81).Notes, n => n.Id == "ARMADURA_SUSPENSAO");
        Assert.Equal(0, Value(Cap(1.79), "BIELA_ESTACA", "As,susp"));
        Assert.DoesNotContain(Cap(1.79).Notes, n => n.Id == "ARMADURA_SUSPENSAO");
    }

    [Fact]
    public void SavedSuspensionStirrupsAreCheckedAndDrawnBetweenThePiles()
    {
        // Duas estacas a 1,9 m com h = 0,6: Nd = 1000 → 1000/(1,5·2·43,48) = 7,67 cm²; 8 estribos φ8 de dois ramos dão 8,04.
        var f = new Foundation(1, FoundationKind.PileCap, [new(1, 0.4, 0.4)], 2.6, 0.7, 0.6, 0.05, 30_000)
        { Piles = [new(0.95, 0), new(-0.95, 0)], PileDiameter = 0.4, PileCapacity = 600, FillHeight = 0, Bars = [new("tirante", 0.025, 5), new("suspensão", 0.008, 8)] };
        IReadOnlyList<FoundationLoad> loads = [new("ELS", false, 700), new("ELU", true, 1000)];
        var r = FoundationDesigner.Check(f, _ => loads, _ => (0, 0));
        Assert.Equal(1000 / (3 * Fyd) / (16 * Math.PI * 0.16), r.Checks.Single(k => k.Id == "ARMADURA_SUSPENSAO").Utilization, 6);
        Assert.True(double.IsPositiveInfinity(FoundationDesigner.Check(f with { Bars = [new("tirante", 0.025, 5)] }, _ => loads, _ => (0, 0)).Checks.Single(k => k.Id == "ARMADURA_SUSPENSAO").Utilization));
        var v = Assert.Single(Rebars(f), b => b.Mark == "F1.V");
        Assert.Equal(0.008, v.Diameter);
        Assert.True(Enumerable.Range(0, v.Count).Count(i => Math.Abs(v.Points[0].X + i * v.Spacing) <= 0.75) >= 8);

        // Três estacas: três lados, os estribos entre as faces das estacas e de pé dentro do bloco, com as malhas por dentro.
        var radius = 1.9 / Math.Sqrt(3);
        var ring = f with
        {
            A = 2.6, B = 2.6, Bars = [new("a", 0.0125, 8), new("suspensão", 0.008, 9)],
            Piles = [.. Enumerable.Range(0, 3).Select(i => new FoundationPile(radius * Math.Cos(i * 2 * Math.PI / 3), radius * Math.Sin(i * 2 * Math.PI / 3)))],
        };
        var sides = Rebars(ring).Where(b => b.Mark == "F1.2").ToList();
        Assert.Equal((3, 9), (sides.Count, sides.Sum(b => b.Count)));
        foreach (var (x, y) in sides.SelectMany(s => Enumerable.Range(0, s.Count).Select(i => ((s.Points[0].X + s.Points[1].X) / 2 + s.Direction.X * i * s.Spacing, (s.Points[0].Y + s.Points[1].Y) / 2 + s.Direction.Y * i * s.Spacing))))
            Assert.True(ring.Piles!.Min(p => Math.Sqrt((p.X - x) * (p.X - x) + (p.Y - y) * (p.Y - y))) > 0.2);
        Assert.All(Rebars(ring).Where(b => b.Mark == "F1.1"), b => Assert.Equal(-0.6 + 0.05 + 0.008 + 0.0125 / 2, b.Points[1].Z, 9));
        // Só a suspensão gravada não muda a situação do bloco em volta; com "a", a malha fora dos tirantes segue como pendência.
        MemberCheckResult Ring(Foundation x) => FoundationDesigner.Check(x, _ => loads, _ => (0, 0));
        Assert.DoesNotContain(Ring(ring with { Bars = [new("suspensão", 0.008, 9)] }).Notes, n => n.Id == "MALHA_NAO_VERIFICADA");
        Assert.Contains(Ring(ring).Notes, n => n.Id == "MALHA_NAO_VERIFICADA");
    }

    [Theory]
    [InlineData(3)]
    [InlineData(5)]
    [InlineData(6)]
    public void TiesOnTheSidesOfThePolygonAreCheckedAndPlaced(int n)
    {
        // Blévot e Frémy (1967), equilíbrio dos nós: T = (Nd/n)·(r − c)/(2·d·sen(π/n)) em cada lado, com c do pilar 40 × 40. Aqui
        // d = 0,8 − 0,05 − 0,01 = 0,74, e os lados se cruzam em 3 níveis (n ímpar) ou 2 (par) de φ16: o de cima tem
        // d = 0,75 − (níveis − 0,5)·0,016.
        const double phi = 0.016, spacing = 1.4;
        var (radius, area, levels) = (spacing / (2 * Math.Sin(Math.PI / n)), Math.PI * phi * phi / 4, n % 2 == 0 ? 2 : 3);
        var size = 2 * radius + 0.8;
        var f = new Foundation(1, FoundationKind.PileCap, [new(1, 0.4, 0.4)], size, size, 0.8, 0.05, 30_000)
        {
            PileDiameter = 0.4, PileCapacity = 900, FillHeight = 0, Bars = [new(CapBars.Sides, phi, 5 * n)],
            Piles = [.. Enumerable.Range(0, n).Select(i => new FoundationPile(radius * Math.Cos(i * 2 * Math.PI / n), radius * Math.Sin(i * 2 * Math.PI / n)))],
        };
        IReadOnlyList<FoundationLoad> loads = [new("ELS", false, 500 * n), new("ELU", true, 700 * n)];
        MemberCheckResult Check(Foundation x) => FoundationDesigner.Check(x, _ => loads, _ => (0, 0));
        var result = Check(f);
        var need = Value(result, "BIELA_PILAR", "As") * 0.74 / (0.75 - (levels - 0.5) * phi);
        Assert.Equal(need / (5 * area * 1e4), Assert.Single(result.Checks, k => k.Id == "ARMADURA_ADOTADA").Utilization, 6);
        Assert.DoesNotContain(result.Notes, x => x.Id == "MALHA_NAO_VERIFICADA");
        Assert.Contains(Check(f with { Bars = [new(CapBars.Sides, 0.008, n)] }).Checks, k => k.Id == "ARMADURA_ADOTADA" && k.Utilization > 1);
        // Malha gravada (22.7.4.1.2): 20 % de n·As/2 em cada direção.
        Assert.Equal(0.1 * n * need / (8 * Math.PI * 0.16), Check(f with { Bars = [.. f.Bars!, new("a", 0.008, 8)] }).Checks.Last(k => k.Id == "ARMADURA_ADOTADA").Utilization, 6);

        var bars = Rebars(f);
        var ties = bars.Where(b => b.Mark == "F1.1").ToList();
        Assert.Equal((n, 5 * n), (ties.Count, ties.Sum(b => b.Count)));
        Assert.Equal(levels, ties.Select(b => Math.Round(b.Points.Min(p => p.Z), 4)).Distinct().Count());
        // Vizinhos nunca no mesmo nível; cada barra passa das duas estacas e fica dentro do bloco menos o cobrimento.
        for (var k = 0; k < n; k++)
            Assert.NotEqual(ties[k].Points.Min(p => p.Z), ties[(k + 1) % n].Points.Min(p => p.Z), 4);
        foreach (var tie in ties)
            for (var i = 0; i < tie.Count; i++)
            {
                var points = tie.Points.Select(p => p + tie.Direction * (i * tie.Spacing)).ToList();
                Assert.All(points, p => Assert.True(Math.Max(Math.Abs(p.X), Math.Abs(p.Y)) <= size / 2 - 0.05 + 1e-9 && p.Z <= -0.05 && p.Z >= -0.75));
                Assert.True((points[^1] - points[0]).Length > spacing + 0.4);
            }

        // A malha automática cobre os 20 % em cada direção.
        foreach (var mark in new[] { "F1.Ma", "F1.Mb" })
            Assert.True(bars.Where(b => b.Mark == mark).Sum(b => b.Count * Math.PI * b.Diameter * b.Diameter / 4) >= 0.2 * 5 * n * area / 2);
    }

    [Fact]
    public void TiesAreAnchoredFromTheInnerFaceOfThePile()
    {
        // Solução fechada (NBR 6118:2023, 9.3.2.1, 9.4.2.4 e 9.4.2.5; EN 1992-1-1, Tabela 8.2): C25, φ20, fbd = 2,25·0,7·0,3·25^(2/3)/1,4 = 2,885 MPa,
        // ℓb = 5·434,78/2,885 = 753 mm. Estaca φ30 com 560/2 = 280 kN: p = 3,961 MPa, α = 0,7·(1 − 0,04·3,961) = 0,589. Estaca a 0,45 m do
        // centro e bloco de 1,20: da face de dentro à ponta, 0,60 − 0,05 − 0,45 + 0,15 = 0,25 m.
        var f = new Foundation(1, FoundationKind.PileCap, [new(1, 0.3, 0.3)], 1.2, 0.6, 0.6, 0.05, 25_000)
        { PileDiameter = 0.3, PileCapacity = 450, FillHeight = 0, Piles = [new(-0.45, 0), new(0.45, 0)], Bars = [new("tirante", 0.020, 2)] };
        MemberCheckResult Check(Foundation x) => FoundationDesigner.Check(x, _ => [new("ELS", false, 400), new("ELU", true, 560)], _ => (0, 0));
        var result = Check(f);
        var check = result.Checks.Single(c => c.Id == "ANCORAGEM_TIRANTE");
        var fbd = 2.25 * 0.7 * 0.3 * Math.Pow(25, 2.0 / 3) / 1.4;
        var lb = 0.005 * (500 / 1.15) / fbd;
        var alpha = 0.7 * (1 - 0.04 * 0.28 / (Math.PI * 0.0225));
        var ratio = result.Checks.Single(c => c.Id == "ARMADURA_ADOTADA").Utilization;
        Assert.Equal(0.25, Value(result, "ANCORAGEM_TIRANTE", "ℓb,disp"), 9);
        Assert.Equal(Math.Max(alpha * ratio, 0.3) * lb / 0.25, check.Utilization, 6);
        Assert.True(check.Utilization > 1); // as barras bastam, mas não ancoram
        Assert.True(ratio < 1);

        // Com a parte da tração que a bitola ancora, a área que ela pede fecha a verificação no limite; a φ12,5 ancora com menos aço.
        var share = FoundationDesigner.TieShare(f, result, "tirante", 0.020);
        Assert.Equal(0.25 / (alpha * lb), share, 6);
        Assert.True(Check(f with { Bars = [new("tirante", 0.020, (int)Math.Ceiling(2 * ratio / share))] }).Checks.Single(c => c.Id == "ANCORAGEM_TIRANTE").Ok);
        Assert.Equal(1, FoundationDesigner.TieShare(f with { A = 1.6 }, result, "tirante", 0.0125));
        Assert.Equal(0, FoundationDesigner.TieShare(f with { A = 1.0 }, result, "tirante", 0.025));
        // Sapata não tem tirante sobre estaca.
        Assert.DoesNotContain(FoundationDesigner.Check(new Foundation(1, FoundationKind.Footing, [new(1, 0.4, 0.4)], 2, 2, 0.6, 0.05, 30_000)
            { SoilPressure = 300, FillHeight = 0, Bars = [new("a", 0.0125, 11), new("b", 0.0125, 11)] }, _ => [new("ELS", false, 500), new("ELU", true, 700)], _ => (0, 0)).Checks, c => c.Id == "ANCORAGEM_TIRANTE");
    }

    [Fact]
    public void FlexibleCapAndPileOutsideItAreNotCheckedInSilence()
    {
        // NBR 6118:2023, 22.7.1: pilar 30 em bloco de 2,40 pede h ≥ (2,40 − 0,30)/3 = 0,70 m. Com 0,60 a biela tem tg θ = 0,54/0,825 = 0,65, dentro do
        // limite de 0,57, e o bloco saía como atendido.
        var f = new Foundation(1, FoundationKind.PileCap, [new(1, 0.3, 0.3)], 2.4, 0.6, 0.6, 0.05, 25_000)
        { PileDiameter = 0.3, PileCapacity = 450, FillHeight = 0, Piles = [new(-0.9, 0), new(0.9, 0)] };
        MemberCheckResult Check(Foundation x) => FoundationDesigner.Check(x, _ => [new("ELS", false, 200), new("ELU", true, 280)], _ => (0, 0));
        var low = Check(f);
        Assert.All(low.Checks, c => Assert.True(c.Ok));
        Assert.DoesNotContain(low.Notes, n => n.Id == "ANGULO_BIELA");
        Assert.Contains("0,7 m", Assert.Single(low.Notes, n => n.Id == "BLOCO_FLEXIVEL" && n.Kind == CriteriaIssueKind.Error).Message);
        Assert.NotEqual(CheckStatus.Ok, low.Status);
        Assert.DoesNotContain(Check(f with { H = 0.7 }).Notes, n => n.Id is "BLOCO_FLEXIVEL" or "ESTACA_FORA_DO_BLOCO");
        // Estaca φ30 a 0,90 m do centro em bloco de 1,90 passa 0,90 + 0,15 − 0,95 = 10 cm da face.
        Assert.Contains("10 cm", Assert.Single(Check(f with { A = 1.9 }).Notes, n => n.Id == "ESTACA_FORA_DO_BLOCO").Message);
    }

    // Triângulo de estacas φ30 a 90 cm com 4 φ12,5 por lado: as pontas recuam até os ganchos subirem livres entre as barras do vizinho, sem
    // sair do cobrimento nem parar antes da estaca. Com 7 φ20 por lado em estacas φ50 não há lugar, e o encontro é contado.
    [Theory]
    [InlineData(0.3, 0.0125, 4, 0.6, true)]
    [InlineData(0.5, 0.020, 7, 1.0, false)]
    public void HooksOfTheSideTiesClimbBetweenTheNeighbours(double pile, double phi, int each, double h, bool clear)
    {
        var radius = 3 * pile / Math.Sqrt(3);
        var size = 2 * radius + pile + 0.3;
        var f = new Foundation(1, FoundationKind.PileCap, [new(1, 0.3, 0.3)], size, size, h, 0.05, 25_000)
        {
            PileDiameter = pile, PileCapacity = 900, FillHeight = 0, Bars = [new(CapBars.Sides, phi, 3 * each)],
            Piles = [.. Enumerable.Range(0, 3).Select(i => new FoundationPile(radius * Math.Cos(i * 2 * Math.PI / 3), radius * Math.Sin(i * 2 * Math.PI / 3)))],
        };
        var ties = Rebars(f).Where(b => b.Mark == "F1.1").ToList();
        Assert.Equal(3 * each, ties.Sum(b => b.Count));
        Assert.Equal(clear, ConcreteMemberDesigner.FoundationClashes(ties).Count == 0);
        foreach (var p in ties.SelectMany(t => t.Points.SelectMany(p => new[] { p, p + t.Direction * ((t.Count - 1) * t.Spacing) })))
            Assert.True(Math.Max(Math.Abs(p.X), Math.Abs(p.Y)) <= size / 2 - 0.05 - phi / 2 + 1e-9);
        Assert.All(ties, t => Assert.True((t.Points[^1] - t.Points[0]).Length >= 3 * pile + pile));
    }

    // A sapata puxada também mostra As,sup na trilha: com a malha gravada, ela não pode reprovar por falta das barras do bloco.
    [Fact]
    public void PulledFootingWithSavedMeshIsNotAskedForTheCapBars()
    {
        var f = new Foundation(1, FoundationKind.Footing, [new(1, 0.4, 0.4)], 2, 2, 0.6, 0.05, 30_000)
        { SoilPressure = 300, FillHeight = 0, Bars = [new("a", 0.0125, 11), new("b", 0.0125, 11)] };
        var r = FoundationDesigner.Check(f, _ => [new("ELS", false, 500), new("ELU 1", true, 700), new("ELU 2", true, -30)], _ => (0, 0));
        Assert.Contains(r.Checks, k => k.Trail.Symbols.Any(s => s.Name == "As,sup,a" && s.Value > 0));
        Assert.DoesNotContain(r.Checks, k => k.Id.StartsWith("ARMADURA_SUPERIOR", StringComparison.Ordinal));
    }

    private static IReadOnlyList<RebarPlacement> Rebars(Foundation f)
    {
        var m = new StructuralModel();
        m.AddNode(1, 0, 0, 0);
        m.Foundations = [f];
        return ConcreteMemberDesigner.FoundationRebars(m, 1)!.Bars;
    }
}
