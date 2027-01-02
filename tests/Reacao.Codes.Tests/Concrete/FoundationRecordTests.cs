using Reacao.Codes.Concrete;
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
        Assert.Equal(direct.Checks.Select(k => k.Utilization), r.Checks.Where(k => k.Id is not ("COBRIMENTO" or "DIMENSAO_MINIMA")).Select(k => k.Utilization));
        Assert.Equal(0.60 / 2, r.Checks.Single(k => k.Id == "DIMENSAO_MINIMA").Utilization, 9); // ABNT NBR 6122:2019, 7.7.1
        Assert.Equal(0.03 / 0.05, r.Checks.Single(k => k.Id == "COBRIMENTO").Utilization, 9); // CAA II, contato com o solo
        Assert.Contains(FoundationDesigner.Check(f with { OffsetX = 0.9 }, _ => loads, At).Notes, n => n.Id == "SAPATA_DESLOCADA"); // o pilar sai da base
    }

    // Sapata de divisa sem viga alavanca, 1,2 × 1,0 × 0,6 com o pilar 0,3 × 0,3 na borda (e = 0,45 m) e o apoio no centro dela: o solo
    // vê a carga centrada, (400 + 18)/1,2 = 348,33 kPa. Bielas e tirantes pela sapata centrada com a aba maior dos dois lados,
    // a' = 1,2 + 2·0,45 = 2,1 m: T = 560·(2,1/1,2)·(2,1 − 0,3)/(8·0,54) = 408,33 kN em a e 560·(1,0 − 0,3)/(8·0,54·…) em b.
    [Theory]
    [InlineData(0)]
    [InlineData(Math.PI / 2)]
    public void OffCenterFootingKeepsTheSoilCenteredAndStrutsOnTheLongSide(double rotation)
    {
        var f = new Foundation(1, FoundationKind.Footing, [new(1, 0.3, 0.3)], 1.2, 1.0, 0.6, 0.05, 30_000)
        { SoilPressure = 350, Rotation = rotation, OffsetX = 0.45 * Math.Cos(rotation), OffsetY = 0.45 * Math.Sin(rotation) };
        IReadOnlyList<FoundationLoad> loads = [new("ELS", false, 400), new("ELU", true, 560)];
        var r = FoundationDesigner.Check(f, _ => loads, At);
        Assert.Equal((400 + 18) / 1.2 / 350, r.Checks.Single(k => k.Id == "SOLO").Utilization, 9);
        var strut = r.Checks.Single(k => k.Id == "BIELA_PILAR").Trail.Symbols;
        Assert.Equal(2.1, strut.Single(s => s.Name == "a'").Value, 9);
        Assert.Equal(StrutAndTie.TieSteel(560 * (2.1 / 1.2) * 1.8 / (8 * 0.54)) * 1e4, strut.Single(s => s.Name == "As,a").Value, 6);
        var centered = FoundationDesigner.Check(f with { OffsetX = 0, OffsetY = 0 }, _ => loads, At);
        Assert.Equal(centered.Checks.Single(k => k.Id == "BIELA_PILAR").Trail.Symbols.Single(s => s.Name == "As,b").Value, strut.Single(s => s.Name == "As,b").Value, 6);
        Assert.Contains(r.Notes, n => n.Id == "SAPATA_EXCENTRICA" && n.Message.Contains("252 kN·m")); // 560·0,45
        // h abaixo de (a' − ap)/3 = 0,60: a flexível com o pilar fora do centro não é verificada.
        Assert.Equal(CheckStatus.NotChecked, FoundationDesigner.Check(f with { H = 0.55 }, _ => loads, At).Status);
    }

    // NBR 6118:2023, 7.4.7.2 e Tabela 7.2: elementos em contato com o solo, c,nom = 30/30/40/50 mm nas CAA I a IV (já com Δc = 10 mm).
    [Fact]
    public void FootingCoverBelowTheSoilContactMinimumFails()
    {
        var f = new Foundation(1, FoundationKind.Footing, [new(1, 0.4, 0.4)], 2, 2, 0.6, 0.025, 30_000) { SoilPressure = 300 };
        IReadOnlyList<FoundationLoad> loads = [new("ELS", false, 1000), new("ELU", true, 1400)];
        var ii = FoundationDesigner.Check(f, _ => loads, At);
        Assert.Equal(0.030 / 0.025, ii.Checks.Single(k => k.Id == "COBRIMENTO").Utilization, 9);
        Assert.Equal(CheckStatus.Fails, ii.Status);
        var iv = FoundationDesigner.Check(f with { Cover = 0.045 }, _ => loads, At, Reacao.Codes.Concrete.ConcreteCriteria.Default with { Exposure = Reacao.Codes.Concrete.ExposureClass.IV });
        Assert.Equal(0.050 / 0.045, iv.Checks.Single(k => k.Id == "COBRIMENTO").Utilization, 9);
        Assert.DoesNotContain(ii.Notes, n => n.Id == "COBRIMENTO_PILAR_SOLO");
        Assert.Contains(FoundationDesigner.Check(f with { FillHeight = 0.8 }, _ => loads, At).Notes, n => n.Id == "COBRIMENTO_PILAR_SOLO");
        // Pilar de aço chegando na sapata (galpão IBLab): não há armadura de pilar no trecho enterrado.
        Assert.DoesNotContain(FoundationDesigner.Check(f with { FillHeight = 0.8 }, _ => loads, At, concreteColumn: false).Notes, n => n.Id == "COBRIMENTO_PILAR_SOLO");
        // Pilar com 4,5 cm de cobrimento gravado no critério da barra (Tabela 7.2, nota do contato com o solo): fecha a pendência.
        Assert.DoesNotContain(FoundationDesigner.Check(f with { FillHeight = 0.8 }, _ => loads, At, columnCover: 0.045).Notes, n => n.Id == "COBRIMENTO_PILAR_SOLO");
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
        // Formato 42: μ gravado na fundação. ABNT NBR 6122:2019, 6.2.1.1.2: Hd ≤ μ·(Nd + W/1,2)/1,4, Hd = 70 kN (42, 56),
        // Nd = 1400, W = 25·2·2·0,6 = 60 kN.
        var f = new Foundation(1, FoundationKind.Footing, [new(1, 0.4, 0.4)], 2, 2, 0.6, 0.05, 30_000) { SoilPressure = 300, SoilFriction = 0.5 };
        IReadOnlyList<FoundationLoad> loads = [new("ELS", false, 1000, Ha: 30, Hb: 40), new("ELU", true, 1400, Ha: 42, Hb: 56)];
        var r = FoundationDesigner.Check(f, _ => loads, At);
        Assert.Equal(1.4 * 70 / (0.5 * (1400 + 50)), r.Checks.Single(k => k.Id == "DESLIZAMENTO").Utilization, 9);
        Assert.DoesNotContain(r.Notes, n => n.Id == "DESLIZAMENTO");
    }

    [Fact]
    public void FillOverTheFootingAddsToTheSoilAndHoldsTheUplift()
    {
        // Sapata 2 × 2 × 0,6 com 1 m de aterro (formato 38), pilar 0,4 × 0,4: W = 25·2·2·0,6 + 18·1·(4 − 0,16) = 60 + 69,12
        // (18 kN/m³ quando só vem a altura, NBR 6120). Solo: (1000 + 129,12)/4/300; arrancamento: 100/(129,12/1,2) (NBR 6122:2019, 6.2.1.1.2).
        var f = new Foundation(1, FoundationKind.Footing, [new(1, 0.4, 0.4)], 2, 2, 0.6, 0.05, 30_000) { SoilPressure = 300, FillHeight = 1 };
        Assert.Equal(69.12, FoundationDesigner.FillWeight(f), 9);
        var r = FoundationDesigner.Check(f, _ => [new("ELS", false, 1000), new("ELU", true, -100)], At);
        Assert.Equal(1129.12 / 4 / 300, r.Checks.Single(k => k.Id == "SOLO").Utilization, 9);
        Assert.Equal(100 / (129.12 / 1.2), r.Checks.Single(k => k.Id == "ARRANCAMENTO").Utilization, 9);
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
        // R1 = 800·5/4,15 = 963,9 kN, com o peso 25·2·1,5·0,6 = 45 kN: σ = 1008,9/3 = 336,3 kPa > 300. Antes só a
        // largura sem o peso (b = 1,61 m contra 1,5) era conferida.
        var soil = r.Checks.Single(k => k.Id == "SOLO");
        Assert.Equal((direct.EdgeReaction + 45) / 3 / 300, soil.Utilization, 9);
        Assert.Equal(direct.Width, soil.Trail.Symbols.Single(x => x.Name == "bnec").Value, 9);
    }

    // ABNT NBR 6122:2019, 7.7.2: na divisa, profundidade de apoio de pelo menos 1,5 m. Com 0,6 m de sapata e 0,5 m de aterro
    // (1,1 m) sai a nota; com 0,9 m de aterro (1,5 m), não; sem aterro informado, não há como saber.
    [Theory]
    [InlineData(0.5, true)]
    [InlineData(0.9, false)]
    public void EdgeFootingShallowerThanOneAndAHalfMetresIsNoted(double fill, bool noted)
    {
        var f = new Foundation(1, FoundationKind.EdgeFooting, [new(1, 0.3, 0.3)], 2, 1.5, 0.6, 0.05, 30_000)
        { SoilPressure = 300, LeverNode = 2, OffsetX = 0.85, FillHeight = fill };
        var r = FoundationDesigner.Check(f, _ => [new("ELS", false, 500), new("ELU", true, 700)], At);
        Assert.Equal(noted, r.Notes.Any(n => n.Id == "PROFUNDIDADE_DIVISA"));
    }

    [Fact]
    public void EdgeFootingChecksTheFootingAndGivesTheLeverBeamForces()
    {
        // Mesma sapata no ELU (Nd = 1120 kN) e momento transversal de 30 kN·m em serviço: σ ganha 6·30/(2·1,5²) = 40 kPa.
        // R1d = 1120·5/4,15 = 1349,4 kN; tirante transversal R1d·(1,5 − 0,3)/(8·0,54) = 374,8 kN (22.6.3); τSd = 1120/((0,3
        // + 2·0,3)·0,54) = 2305 kPa (três faces); viga alavanca Md = 1120·0,85 = 952 kN·m e Vd = 1349,4 − 1120 = 229,4 kN.
        var f = new Foundation(1, FoundationKind.EdgeFooting, [new(1, 0.3, 0.3)], 2, 1.5, 0.6, 0.05, 30_000)
        { SoilPressure = 400, LeverNode = 2, OffsetX = 0.85, FillHeight = 0 };
        var r = FoundationDesigner.Check(f, _ => [new("ELS", false, 800, Mb: 30), new("ELU", true, 1120)], At);
        var r1 = 800 * 5 / 4.15;
        Assert.Equal(((r1 + 45) / 3 + 40) / 400, r.Checks.Single(k => k.Id == "SOLO").Utilization, 9);
        var elu = r.Checks.Single(k => k.Id == "BIELA_PILAR");
        double Sym(string n) => elu.Trail.Symbols.Single(x => x.Name == n).Value;
        var r1d = 1120 * 5 / 4.15;
        Assert.Equal(r1d, Sym("R1d"), 9);
        Assert.Equal(StrutAndTie.TieSteel(r1d * 1.2 / (8 * 0.54)) * 1e4, Sym("As,b"), 9);
        Assert.Equal(1120 / (0.9 * 0.54) / Reacao.Codes.Concrete.Slabs.Punching.TauRd2(new Reacao.Codes.Concrete.ConcreteDesignParameters(30)), elu.Utilization, 9);
        // Viga alavanca: q = R1d/2 = 674,7 kN/m; cortante nula em x = 1120/674,7 = 1,66 m, Md = 1120·(1,66 − 0,15) − 674,7·1,66²/2
        // = 761,6 kN·m; na face de dentro do pilar, Vd = 1120 − 674,7·0,3 = 917,6 kN; no vão, 1349,4 − 1120 = 229,4 kN.
        Assert.Equal(761.6, Sym("Md,viga"), 0.05);
        Assert.Equal(1120 - r1d / 2 * 0.3, Sym("Vd,viga"), 9);
        Assert.Equal(r1d - 1120, Sym("Vd,vão"), 9);
        var lever = Assert.Single(r.Notes, n => n.Id == "VIGA_ALAVANCA");
        Assert.Contains("761,6 kN·m", lever.Message);
        Assert.Contains("917,6 kN", lever.Message);
        Assert.True(PendingChecks.IsPending(lever));
        Assert.DoesNotContain(r.Notes, n => n.Id == "ATERRO_NAO_INFORMADO");
    }

    private static readonly Foundation Strap = new(1, FoundationKind.EdgeFooting, [new(1, 0.3, 0.3)], 2, 1.5, 0.6, 0.05, 30_000)
    { SoilPressure = 400, LeverNode = 2, OffsetX = 0.85, FillHeight = 0 };

    private static FoundationLoad[] StrapLoads(int n) => [new("ELS", false, 800), new("ELU", true, 1120)];

    [Fact]
    public void LeverBeamWithItsSectionIsCheckedAndItsBarsCloseThePendingItem()
    {
        // A mesma viga com 40 × 100: a As de cima é a do bloco retangular para 761,6 kN·m e os estribos saem do modelo I.
        var f = Strap with { LeverBeam = new(0.40, 1.00) };
        var open = FoundationDesigner.Check(f, StrapLoads, At);
        var section = open.Checks.Single(k => k.Id == "VIGA_ALAVANCA_SECAO");
        double Sym(string n) => section.Trail.Symbols.Single(x => x.Name == n).Value;
        var concrete = new Reacao.Codes.Concrete.ConcreteDesignParameters(30);
        Assert.True(section.Ok);
        Assert.Equal(Reacao.Codes.Concrete.Beams.RectangularBeamFlexure.Design(0.40, 1.00, Sym("d"), 0.068, Sym("Md"), concrete).As * 1e4, Sym("As,viga"), 9);
        Assert.Equal(Reacao.Codes.Concrete.Beams.BeamShear.ModelI(0.40, Sym("d"), 917.6, concrete).AswPerS * 1e4, Sym("Asw/s,sapata"), 0.01);
        Assert.Equal(0.001 * 0.40 * 1.00 * 1e4, Sym("As,pele"), 9);
        Assert.True(PendingChecks.IsPending(Assert.Single(open.Notes, n => n.Id == "VIGA_ALAVANCA")));

        var bars = FoundationDesigner.LeverBars(f, open);
        Assert.Equal([LeverPositions.Top, LeverPositions.TopShort, LeverPositions.Bottom, LeverPositions.Skin, LeverPositions.EdgeStirrups, LeverPositions.SpanStirrups], bars.Select(b => b.Position));
        var done = FoundationDesigner.Check(f with { Bars = [.. bars] }, StrapLoads, At);
        Assert.InRange(done.Checks.Single(k => k.Id == "VIGA_ALAVANCA_BARRAS").Utilization, 0.5, 1);
        Assert.DoesNotContain(done.Notes, n => n.Id == "VIGA_ALAVANCA");

        // Uma barra de cima a menos ou o estribo da sapata no passo do vão reprovam.
        foreach (var worse in new[] { bars.Select(b => b.Position == LeverPositions.Top ? b with { Count = b.Count / 2 } : b), bars.Select(b => b.Position == LeverPositions.EdgeStirrups ? b with { Spacing = 0.30 } : b) })
            Assert.False(FoundationDesigner.Check(f with { Bars = [.. worse] }, StrapLoads, At).Checks.Single(k => k.Id == "VIGA_ALAVANCA_BARRAS").Ok);

        // Seção baixa demais: não atende, e não sai barra nenhuma.
        var small = FoundationDesigner.Check(f with { LeverBeam = new(0.20, 0.40) }, StrapLoads, At);
        Assert.False(small.Checks.Single(k => k.Id == "VIGA_ALAVANCA_SECAO").Ok);
        Assert.Empty(FoundationDesigner.LeverBars(f with { LeverBeam = new(0.20, 0.40) }, small));
        Assert.NotEmpty((f with { Kind = FoundationKind.Footing, LeverNode = null }).Validate());
        Assert.NotEmpty((f with { LeverBeam = new(0.35, 0.04) }).Validate());
    }

    [Fact]
    public void LeverTopBarsAreCutWhereTheDiagramNoLongerAsksForThem()
    {
        var f = Strap with { LeverBeam = new(0.40, 1.00) };
        var bars = FoundationDesigner.LeverBars(f, FoundationDesigner.Check(f, StrapLoads, At));
        var (whole, cut) = (bars.Single(b => b.Position == LeverPositions.Top), bars.Single(b => b.Position == LeverPositions.TopShort));
        double Bars(FoundationBars top, FoundationBars? part) => FoundationDesigner.Check(f with { Bars = [top, .. part is null ? [] : new[] { part }, .. bars.Where(b => b != whole && b != cut)] }, StrapLoads, At)
            .Checks.Single(k => k.Id == "VIGA_ALAVANCA_BARRAS").Utilization;
        Assert.InRange(whole.Count, 2, 99);
        Assert.InRange(Bars(whole, cut), 0.5, 1);
        Assert.True(Bars(whole, cut with { Length = cut.Length - 0.05 }) > 1); // 5 cm mais curta já não cobre
        // Aqui as inteiras já levam o momento e as curtas só dividem a ancoragem na divisa: passam ℓb da face de dentro do pilar, com
        // fbd = 2,25·0,7·fctd na má aderência (NBR 6118:2023, 9.3.2.1 e 9.4.2.4): ℓb = φ/4·434,8/2,281 = 47,65φ.
        Assert.Equal(Math.Ceiling((0.30 + 47.65 * cut.Diameter) / 0.05) * 0.05, cut.Length!.Value, 9);
        // Pilar interno de 14 cm: a barra para 3 cm antes e a face fica 3 cm depois, e a cobertura só pode piorar.
        var thin = f with { Columns = [f.Columns[0] with { LeverSupport = 0.14 }] };
        Assert.Equal(0.14, FoundationDesigner.Check(thin, StrapLoads, At).Checks.Single(k => k.Id == "VIGA_ALAVANCA_SECAO").Trail.Symbols.Single(s => s.Name == "ap,int").Value, 9);
        Assert.NotEmpty(FoundationDesigner.LeverBars(thin, FoundationDesigner.Check(thin, StrapLoads, At)));
        // Só as inteiras, sem as curtas, não cobrem; todas inteiras, sim.
        Assert.True(Bars(whole, null) > 1);
        Assert.InRange(Bars(whole with { Count = whole.Count + cut.Count }, null), 0.5, 1);
        Assert.NotEmpty((f with { Bars = [cut with { Length = null }] }).Validate());
        Assert.NotEmpty((f with { Bars = [whole with { Length = 2 }] }).Validate());
    }

    [Fact]
    public void EdgeAndCombinedFootingsAreCheckedAgainstSliding()
    {
        // ABNT NBR 6122:2019, 6.2.1.1.2, com μ = 0,5. Divisa: Hd = √(60² + 80²) = 100 kN e a menor reação do solo,
        // (1120·5 − 41,5)/4,15 = 1339,4 kN (My no plano da viga, com H·h: 5,5 + 60·0,6 = 41,5), mais 45/1,2 do peso.
        FoundationLoad[] edge = [new("ELS", false, 800), new("ELU", true, 1120, Ma: 5.5, Ha: 60, Hb: 80)];
        var r = FoundationDesigner.Check(Strap with { SoilFriction = 0.5 }, _ => edge, At);
        Assert.Equal(1.4 * 100 / (0.5 * ((1120 * 5 - 41.5) / 4.15 + 45 / 1.2)), r.Checks.Single(k => k.Id == "DESLIZAMENTO").Utilization, 9);
        Assert.DoesNotContain(r.Notes, n => n.Id == "DESLIZAMENTO");
        Assert.Contains(FoundationDesigner.Check(Strap, _ => edge, At).Notes, n => n.Id == "DESLIZAMENTO");

        // Associada: 30 kN e 50 kN no mesmo sentido somam, contra 840 + 560 kN e W = 25·6·1·0,8 = 120 kN.
        FoundationLoad[] Pair(int n) => [new("ELS", false, n == 1 ? 600 : 400), new("ELU", true, n == 1 ? 840 : 560, Ha: n == 1 ? 30 : 50)];
        var f = new Foundation(1, FoundationKind.CombinedFooting, [new(1, 0.3, 0.3), new(3, 0.3, 0.3)], 6, 1, 0.8, 0.05, 30_000)
        { SoilPressure = 300, OffsetX = 1.6, FillHeight = 0, SoilFriction = 0.5 };
        Assert.Equal(1.4 * 80 / (0.5 * (1400 + 120 / 1.2)), FoundationDesigner.Check(f, Pair, At).Checks.Single(k => k.Id == "DESLIZAMENTO").Utilization, 9);
        // Empuxos opostos de pórtico se anulam na base: nem verificação nem nota. Sem μ, a nota traz a soma.
        FoundationLoad[] Thrust(int n) => [.. Pair(n).Select(l => l with { Ha = l.Ultimate ? n == 1 ? 30 : -30 : 0 })];
        var balanced = FoundationDesigner.Check(f, Thrust, At);
        Assert.DoesNotContain(balanced.Checks, k => k.Id == "DESLIZAMENTO");
        Assert.DoesNotContain(balanced.Notes, n => n.Id == "DESLIZAMENTO");
        Assert.Contains("80 kN", Assert.Single(FoundationDesigner.Check(f with { SoilFriction = null }, Pair, At).Notes, n => n.Id == "DESLIZAMENTO").Message);
    }

    [Fact]
    public void LeverBeamWithTheColumnClampedOnItPushesTheBase()
    {
        // Comparação do Beachlife com o Eberick (30/12), que põe a viga alavanca no pórtico. Pilar 30 × 30 de 3 m, viga 40 × 100, e = 0,85 m,
        // ℓ = 5 m, N1d = 1120 kN. Rotação no balanço com N e com M = 1 (Gere e Goodno, Mecânica dos Materiais, 7. ed., 2010, tabelas
        // G-1 e G-2): Mc = N·e·(e/2 + 4,15/3)/(EIv·h/(4·EIc) + e + 4,15/3) e H = 1,5·Mc/h.
        var (iv, ic, third) = (0.4 / 12, Math.Pow(0.3, 4) / 12, 4.15 / 3);
        var ecs = Reacao.Catalogs.Materials.Concrete.FromFck(30).SecantModulus;
        var moment = 1120 * 0.85 * (0.425 + third) / (iv * 3 / (4 * ic) + 0.85 + third);
        var framed = Strap with { LeverBeam = new(0.40, 1.00), SoilFriction = 0.5, Columns = [new(1, 0.3, 0.3) { Lift = (ecs, 3) }] };
        FoundationLoad[] loads = [new("ELS", false, 800), new("ELU", true, 1120, Ha: -10, Hb: 5)];
        var r = FoundationDesigner.Check(framed, _ => loads, At);
        var sliding = r.Checks.Single(k => k.Id == "DESLIZAMENTO").Trail;
        // O empuxo fica na viga alavanca, que liga as duas bases: no solo, só a horizontal da análise.
        Assert.Equal(Math.Sqrt(10 * 10 + 25), sliding.Symbols.Single(s => s.Name == "Hd").Value, 6);
        Assert.Contains($"{(moment / 2).ToString("0.0", System.Globalization.CultureInfo.GetCultureInfo("pt-BR"))} kN de empuxo", Assert.Single(r.Notes, n => n.Id == "EMPUXO_VIGA_ALAVANCA").Message);
        // Linha digitada ao lado das do cálculo: o texto segue a origem dos números citados.
        var mixed = FoundationDesigner.Check(framed, _ => [.. loads, new("ELU2", true, 1, Ha: -10) { LeverFrame = (0.1, 0.05) }], At);
        Assert.Contains("estimados com as seções brutas", Assert.Single(mixed.Notes, n => n.Id == "EMPUXO_VIGA_ALAVANCA").Message);
        // Bastos, Sapatas de fundação, UNESP, 2023, 1.10.4: a rigidez é conferida só na direção transversal à viga, e o memorial diz isso.
        Assert.Contains("quem leva a flexão nessa direção é a viga alavanca", Assert.Single(r.Notes, n => n.Id == "RIGIDEZ_VIGA_ALAVANCA").Message);

        // Sem força horizontal na análise não há deslizamento; sem pilar de concreto ou sem a seção da viga, não há pórtico.
        Assert.DoesNotContain(FoundationDesigner.Check(framed, StrapLoads, At).Checks, k => k.Id == "DESLIZAMENTO");
        foreach (var f in new[] { framed with { LeverBeam = null }, framed with { Columns = [new(1, 0.3, 0.3)] } })
            Assert.DoesNotContain(FoundationDesigner.Check(f, StrapLoads, At).Notes, n => n.Id == "EMPUXO_VIGA_ALAVANCA");
    }

    [Fact]
    public void LeverBeamDeflectionUsesTheQuasiPermanentWithCrackingAndCreep()
    {
        var f = Strap with { LeverBeam = new(0.40, 1.00) };
        FoundationLoad[] Loads(int n) => [new("RARA", false, 800), new("QP", false, 600) { QuasiPermanent = true }, new("ELU", true, 1120)];
        var check = FoundationDesigner.Check(f, Loads, At).Checks.Single(k => k.Id == "VIGA_ALAVANCA_FLECHA");
        Assert.Equal("QP", check.Combination);
        double Sym(string n) => check.Trail.Symbols.Single(x => x.Name == n).Value;
        // Ma = 600·(1,66 − 0,15) − 361,4·1,66²/2 = 408 kN·m passa de Mr = 0,25·b·h²·fct,m = 289,6 kN·m (17.3.1): fissurada.
        Assert.Equal(408.0, Sym("Ma"), 0.05);
        Assert.Equal(289.6, Sym("Mr"), 0.1);
        var (_, tip, rise) = AssociatedFootings.LeverBending(600, 0, 5, 2, 0.3, 0);
        var af = Reacao.Codes.Concrete.ConcreteCriteria.Default.Creep;
        Assert.Equal(tip * (1 + af) / Sym("(EI)eq"), Sym("δ,divisa"), 9);
        Assert.Equal(Math.Max(Sym("δ,divisa") / (2 * 0.85 / 250), rise * (1 + af) / Sym("(EI)eq") / (4.15 / 250)), check.Utilization, 9);
        // Sem quase permanente marcada valem todas as de serviço, e governa a maior.
        Assert.Equal("RARA", FoundationDesigner.Check(f, n => [.. Loads(n).Select(l => l with { QuasiPermanent = false })], At).Checks.Single(k => k.Id == "VIGA_ALAVANCA_FLECHA").Combination);
    }

    [Fact]
    public void EdgeFootingIsSizedWithItsLeverBeam()
    {
        // Parte da sapata pequena demais, com a divisa a 0,05 m da face do pilar.
        var f = Strap with { A = 1, B = 1, OffsetX = 0.30, SoilPressure = 250, Bars = [new("a", 0.0125, 8, 0.15), new("b", 0.0125, 8, 0.15)] };
        Assert.False(FoundationDesigner.Check(f, StrapLoads, At).Checks.Single(k => k.Id == "SOLO").Ok);
        var r = FoundationDesigner.ResizePair(f, StrapLoads, At);
        Assert.True(r.Ok);
        Assert.All(r.Check.Checks, c => Assert.True(c.Ok, c.Id));
        Assert.DoesNotContain(r.Check.Notes, n => n.Id == "VIGA_ALAVANCA");
        var g = r.After;
        Assert.Equal(0.05, g.A / 2 - 0.15 - g.OffsetX, 9); // a borda fica na divisa
        Assert.InRange(g.B / g.A, 1, 3);
        Assert.Equal(0, Math.IEEERemainder(g.A, 0.05), 6);
        Assert.Equal(0.35, g.LeverBeam!.Width, 9);
        Assert.True(g.LeverBeam.Height >= g.H);
        // 5 cm a menos na largura já não passa em alguma verificação.
        Assert.Contains(FoundationDesigner.Check(g with { B = g.B - 0.05 }, StrapLoads, At).Checks, c => !c.Ok);
        // Dimensionar de novo dá a mesma sapata.
        Assert.Equal((g.A, g.B, g.H, g.LeverBeam), FoundationDesigner.ResizePair(g, StrapLoads, At).After is var again ? (again.A, again.B, again.H, again.LeverBeam) : default);
    }

    [Fact]
    public void CombinedFootingIsSizedCentredOnTheResultant()
    {
        FoundationLoad[] Loads(int n) => [new("ELS", false, n == 1 ? 600 : 400), new("ELU", true, n == 1 ? 840 : 560)];
        var f = new Foundation(1, FoundationKind.CombinedFooting, [new(1, 0.3, 0.3), new(3, 0.3, 0.3)], 5, 0.6, 0.4, 0.05, 30_000)
        { SoilPressure = 200, OffsetX = 2, FillHeight = 0, Bars = [new("a", 0.0125, 4, 0.15), new("b", 0.0125, 30, 0.15)] };
        var r = FoundationDesigner.ResizePair(f, Loads, At);
        Assert.True(r.Ok);
        Assert.All(r.Check.Checks, c => Assert.True(c.Ok, c.Id));
        Assert.Equal(1.6, r.After.OffsetX, 9); // 400·4/1000
        Assert.True(r.After.A >= 2 * (4 - 1.6 + 0.15 + 0.10) - 1e-9); // cobre o pilar 2 com 10 cm
        Assert.Null(r.After.LeverBeam);
        Assert.Equal(["a", "b", "superior", "estribo"], r.After.Bars!.Select(b => b.Position));
        Assert.Contains(r.Check.Checks, c => c.Id == "ASSOCIADA_ARMADURA");
    }

    [Fact]
    public void CombinedFootingIsDesignedAsAnInvertedBeam()
    {
        // Pilares de 840 e 560 kN (ELU) a 4 m, sapata 6 × 1 × 0,8 centrada na resultante: pressão uniforme de 1400/6 kN/m,
        // os mesmos momentos e cortante da viga de AssociatedFootings.Combined (Md+ = 228,7 no balanço, Md− = −336 entre os
        // pilares, V = 513,3 kN), As nas duas faces pelo bloco retangular (17.2.2) e tirante de cada pilar pelas bielas (22.6.3,
        // com o braço limitado a 2·(b − b⊥)/4 = 0,35 m, como na sapata isolada).
        var f = new Foundation(1, FoundationKind.CombinedFooting, [new(1, 0.3, 0.3), new(3, 0.3, 0.3)], 6, 1, 0.8, 0.05, 30_000)
        { SoilPressure = 200, OffsetX = 1.6, FillHeight = 0 };
        var r = FoundationDesigner.Check(f, n => [new("ELS", false, n == 1 ? 600 : 400), new("ELU", true, n == 1 ? 840 : 560)], At);
        var beam = r.Checks.Single(k => k.Id == "VIGA_ASSOCIADA");
        double Sym(string n) => beam.Trail.Symbols.Single(x => x.Name == n).Value;
        var closed = AssociatedFootings.Combined(840, 0, 560, 4, 6, 200);
        Assert.Equal(closed.MaxPositive, Sym("Md+"), 0.5);
        Assert.Equal(closed.MaxNegative, Sym("Md−"), 0.5);
        Assert.Equal(closed.MaxShear, Sym("VSd"), 0.5);
        Assert.Equal(228.67, Sym("Md+"), 0.5);
        Assert.Equal(-336, Sym("Md−"), 0.5);
        var d = 0.8 - 0.05 - 0.008 - 0.010 - 0.005; // por dentro do estribo φ 8 e da malha φ 10
        var concrete = new Reacao.Codes.Concrete.ConcreteDesignParameters(30);
        Assert.Equal(Reacao.Codes.Concrete.Beams.RectangularBeamFlexure.Design(1, 0.8, d, 0.06, -Sym("Md−"), concrete).As * 1e4, Sym("As,sup"), 9);
        Assert.Equal((StrutAndTie.TieSteel(SpreadFooting.Tie(840, 1, 0.3, d)!.Value) + StrutAndTie.TieSteel(SpreadFooting.Tie(560, 1, 0.3, d)!.Value)) * 1e4, Sym("As,b"), 9);
        Assert.True(beam.Utilization < 1);
    }

    [Fact]
    public void CombinedFootingTopBarsAndStirrupsAreSuggestedCheckedAndPlaced()
    {
        // Largura de 1,0 m < 5d: é viga, com o estribo mínimo mesmo com a cortante baixa: 0,2·fctm/fywk·bw (17.4.1.1.1).
        FoundationLoad[] Loads(int n, double k) => [new("ELS", false, n == 1 ? 600 * k : 400 * k), new("ELU", true, n == 1 ? 840 * k : 560 * k)];
        var f = new Foundation(1, FoundationKind.CombinedFooting, [new(1, 0.3, 0.3), new(3, 0.3, 0.3)], 6, 1, 0.8, 0.05, 30_000)
        { SoilPressure = 300, OffsetX = 1.6, FillHeight = 0, Bars = [new("a", 0.016, 7, 0.14), new("b", 0.0125, 30, 0.2)] };
        MemberCheckResult Run(Foundation g, double k = 1) => FoundationDesigner.Check(g, n => Loads(n, k), At);
        double Sym(MemberCheckResult r, string n) => r.Checks.Single(c => c.Id == "VIGA_ASSOCIADA").Trail.Symbols.Single(x => x.Name == n).Value;
        var light = Run(f, 0.1);
        Assert.True(Sym(light, "VSd") < Sym(light, "VRd1"));
        Assert.Equal(0.2 * 0.3 * Math.Pow(30, 2.0 / 3) / 500 * 1e4, Sym(light, "Asw/s"), 6);
        // Com 5d ou mais de largura, a cortante baixa dispensa os estribos (19.4.1).
        Assert.Equal(0, Sym(Run(f with { B = 4, H = 0.8 }, 0.1), "Asw/s"));

        var open = Run(f);
        Assert.Contains(open.Notes, n => n.Id == "ASSOCIADA_BARRAS" && n.Message.Contains("\"estribo\""));
        var bars = FoundationDesigner.CombinedBars(f, open);
        Assert.Equal([CombinedPositions.Top, CombinedPositions.Stirrups], bars.Select(b => b.Position));
        var g = f with { Bars = [.. f.Bars!, .. bars] };
        var done = Run(g);
        Assert.DoesNotContain(done.Notes, n => n.Id == "ASSOCIADA_BARRAS");
        Assert.InRange(done.Checks.Single(c => c.Id == "ASSOCIADA_ARMADURA").Utilization, 0.5, 1);
        Assert.False(Run(g with { Bars = [.. f.Bars!, bars[0] with { Count = bars[0].Count / 2 }, bars[1]] }).Checks.Single(c => c.Id == "ASSOCIADA_ARMADURA").Ok);
        Assert.False(Run(g with { Bars = [.. f.Bars!, bars[0], bars[1] with { Spacing = 0.40 }] }).Checks.Single(c => c.Id == "ASSOCIADA_ARMADURA").Ok);

        // Desenho: tudo dentro do cobrimento, a malha por dentro dos estribos e as barras de cima por baixo deles.
        var model = new StructuralModel();
        foreach (var n in new[] { 1, 3 })
            model.AddNode(n, At(n).X, At(n).Y, 0);
        foreach (var turned in new[] { false, true })
        {
            var h = turned ? g with { Rotation = Math.PI / 2, A = g.B, B = g.A, Bars = [.. g.Bars!.Select(b => b.Position is "a" ? b with { Position = "b" } : b.Position is "b" ? b with { Position = "a" } : b)] } : g;
            model.Foundations = [h];
            var placed = Reacao.Codes.Concrete.ConcreteMemberDesigner.FoundationRebars(model, 1)!.Bars;
            var (top, hoops) = (Assert.Single(placed, b => b.Mark == "F1.3"), placed.Where(b => b.Mark == "F1.4").ToList());
            Assert.Equal(bars[0].Count, top.Count);
            Assert.Equal(bars[1].Count / 2, hoops.Count);
            Assert.All(hoops, b => Assert.True(b.Spacing <= bars[1].Spacing + 1e-9 && b.Points[0].X >= 1.6 - 3 + 0.05 - 1e-9));
            Assert.Equal(1.6 + 3 - 0.05 - bars[1].Diameter / 2, hoops[0].Points[0].X + (hoops[0].Count - 1) * hoops[0].Spacing, 9);
            Assert.Equal(-0.05 - bars[1].Diameter - top.Diameter / 2, top.Points[1].Z, 9);
            // As transversais do pilar tracionado vão encostadas por baixo das longitudinais de cima, com a perna para dentro.
            model.Foundations = [h with { Bars = [.. h.Bars!, new(turned ? CapBars.TopA : CapBars.TopB, 0.010, 32)] }];
            var hung = Assert.Single(Reacao.Codes.Concrete.ConcreteMemberDesigner.FoundationRebars(model, 1)!.Bars, b => b.Mark == "F1.5");
            Assert.Equal((32, Math.Round(top.Points[1].Z - top.Diameter / 2 - 0.005, 9)), (hung.Count, Math.Round(hung.Points.Max(p => p.Z), 9)));
            Assert.True(Math.Abs(hung.Direction.Y) < 0.5 == (Math.Abs(hung.Points[^2].Y - hung.Points[1].Y) > 0.5) && hung.Points[0].Z < hung.Points.Max(p => p.Z));
            var (low, side) = (hoops[0].Points.Min(p => p.Z) + bars[1].Diameter / 2, hoops[0].Points.Max(p => p.Y) - bars[1].Diameter / 2);
            var mesh = placed.Where(b => b.Mark is "F1.1" or "F1.2").ToList();
            Assert.All(mesh, b => Assert.True(b.Points[1].Z - b.Diameter / 2 >= low - 1e-9));
            var along = mesh.Single(b => Math.Abs(b.Direction.Y) > 0.5);
            Assert.True(Math.Abs(along.Points[1].Y) + along.Diameter / 2 <= side + 1e-9);

            // Sapata baixa: as pernas de cima param sobre a malha e as dela, sob as barras de cima, umas ao lado das outras.
            model.Foundations = [h with { H = 0.25 }];
            var thin = Reacao.Codes.Concrete.ConcreteMemberDesigner.FoundationRebars(model, 1)!.Bars;
            var (upper, lower, other) = (thin.Single(b => b.Mark == "F1.3"), thin.Single(b => b.Mark is "F1.1" or "F1.2" && Math.Abs(b.Direction.Y) > 0.5),
                thin.Single(b => b.Mark is "F1.1" or "F1.2" && Math.Abs(b.Direction.X) > 0.5));
            var meshTop = new[] { lower, other }.Max(b => b.Points.Min(p => p.Z) + b.Diameter / 2);
            Assert.True(upper.Points[0].Z >= meshTop - 1e-9 && upper.Points[0].Z < upper.Points.Max(p => p.Z));
            Assert.All(new[] { lower, other }, b => Assert.True(b.Points.Max(p => p.Z) <= upper.Points.Max(p => p.Z) - upper.Diameter / 2 + 1e-9));
            Assert.True(lower.Points.Max(p => p.X) - upper.Points.Max(p => p.X) >= (lower.Diameter + upper.Diameter) / 2 - 1e-9);

            var drawing = Reacao.Codes.Concrete.ConcreteMemberDesigner.DrawCombined(model, h, placed, -0.8)!;
            Assert.Equal((6, 1.4, 5.25), (Math.Round(drawing.Length, 9), Math.Round(drawing.Axis, 9), Math.Round(drawing.Near, 9)));
            Assert.Equal(hoops[0].Count, drawing.Stirrups.Count);
            Assert.Equal(bars[0].Count + 7, drawing.Cut.Count);
        }
    }

    [Fact]
    public void SteelComesFromItsOwnWorstCombination()
    {
        // ELU 1 governa a biela (maior normal); ELU 2, com menos normal e momentos opostos nos pilares, pede mais aço em cima.
        // Viga invertida à mão na ELU 2: q = 1333,3/6 = 222,2 kN/m, V = 0 a 800/q = 3,6 m do início, Md− = q·3,6²/2 − 800·(3,6 − 1,4) − 200 = −520.
        FoundationLoad one = new("ELU 1", true, 840), two = new("ELU 2", true, 800, -200);
        FoundationLoad[] Loads(int n, params FoundationLoad[] first) =>
            [new("ELS", false, n == 1 ? 600 : 400), .. first.Select(l => n == 1 ? l : l with { N = l.N / 1.5, Ma = -l.Ma })];
        var f = new Foundation(1, FoundationKind.CombinedFooting, [new(1, 0.3, 0.3), new(3, 0.3, 0.3)], 6, 1, 0.8, 0.05, 30_000)
        { SoilPressure = 200, OffsetX = 1.6, FillHeight = 0 };
        MemberCheck Beam(params FoundationLoad[] loads) => FoundationDesigner.Check(f, n => Loads(n, loads), At).Checks.Single(k => k.Id == "VIGA_ASSOCIADA");
        double Sym(MemberCheck c, string n) => c.Trail.Symbols.Single(x => x.Name == n).Value;
        var (a, b, both) = (Beam(one), Beam(two), Beam(one, two));
        Assert.Equal(("ELU 1", a.Utilization), (both.Combination, both.Utilization));
        Assert.True(Sym(b, "As,sup") > 1.2 * Sym(a, "As,sup"));
        Assert.Equal((Sym(b, "As,sup"), Sym(b, "Md−")), (Sym(both, "As,sup"), Sym(both, "Md−")));
        Assert.Equal(-520, Sym(both, "Md−"), 0.5);
        Assert.Contains("ELU 2", both.Trail.Symbols.Single(s => s.Name == "As,sup").Meaning);
        Assert.Equal((Sym(a, "As,b"), Sym(a, "VSd")), (Sym(both, "As,b"), Sym(both, "VSd")));

        // Divisa: o momento transversal aumenta o tirante, e a biela continua a da maior normal.
        MemberCheck Edge(params FoundationLoad[] loads) => FoundationDesigner.Check(Strap, _ => [new("ELS", false, 800), .. loads], At).Checks.Single(k => k.Id == "BIELA_PILAR");
        FoundationLoad straight = new("ELU 1", true, 1120), turned = new("ELU 2", true, 1100, 60, 100);
        var edge = Edge(straight, turned);
        Assert.Equal("ELU 1", edge.Combination);
        Assert.True(Sym(edge, "As,b") > 1.1 * Sym(Edge(straight), "As,b"));
        Assert.Equal(Sym(Edge(turned), "As,b"), Sym(edge, "As,b"));
        Assert.Equal(Sym(Edge(turned), "Md,viga"), Sym(edge, "Md,viga"));
        Assert.Equal(Sym(Edge(straight), "Vd,viga"), Sym(edge, "Vd,viga"));
    }

    [Fact]
    public void LightCombinedFootingIsNotSizedNarrowerThanSixtyCentimetres()
    {
        var f = new Foundation(1, FoundationKind.CombinedFooting, [new(1, 0.2, 0.2), new(3, 0.2, 0.2)], 5, 0.4, 0.4, 0.05, 30_000)
        { SoilPressure = 200, OffsetX = 2, FillHeight = 0 };
        var r = FoundationDesigner.ResizePair(f, _ => [new("ELS", false, 80), new("ELU", true, 112)], At);
        Assert.True(r.Ok);
        Assert.Equal(0.60, r.After.B, 9);
    }

    [Theory]
    [InlineData(-30, true)]
    [InlineData(-45, false)] // 45 ≤ W/1,2 = 50, mas pela viga alavanca são 54,2
    public void EdgeColumnInTensionHangsItsWeightThroughTheLeverBeam(double n, bool holds)
    {
        // ℓ = 5, e = 0,85: o equilíbrio em torno do pilar interno pede |N|·5/4,15 de peso no centro da sapata. W = 45 da sapata e 15 da metade
        // do trecho livre da viga 40 × 100. A viga recebe os esforços da compressão de 1120 kN na proporção das cargas, com a tração embaixo.
        var f = Strap with { LeverBeam = new(0.40, 1.00) };
        var r = FoundationDesigner.Check(f, _ => [new("ELS", false, 800), new("ELU", true, 1120), new("VENTO", true, n)], At);
        double Sym(string check, string name) => r.Checks.Single(k => k.Id == check).Trail.Symbols.Single(x => x.Name == name).Value;
        var pull = -n * 5 / 4.15;
        Assert.Equal(pull / 50, r.Checks.Single(k => k.Id == "ARRANCAMENTO").Utilization, 6);
        Assert.Equal(holds, r.Checks.Single(k => k.Id == "ARRANCAMENTO").Ok);
        Assert.Equal(StrutAndTie.TieSteel(pull * (1.5 - 0.3) / (8 * 0.54)) * 1e4, Sym("BIELA_TRACAO", "As,sup,b"), 6);
        Assert.Equal(Sym("VIGA_ALAVANCA_SECAO", "Md") * -n / 1120, Sym("VIGA_ALAVANCA_SECAO", "Md,inf"), 6);
        // Com a seção, a viga é verificada invertida, e as barras sugeridas embaixo ancoram na divisa com gancho; sem a seção, fica a nota.
        Assert.DoesNotContain(r.Notes, x => x.Id == "VIGA_ALAVANCA_TRACAO");
        Assert.Contains(FoundationDesigner.Check(Strap, _ => [new("ELS", false, 800), new("ELU", true, 1120), new("VENTO", true, n)], At).Notes, x => x.Id == "VIGA_ALAVANCA_TRACAO");
        double Low(IReadOnlyList<FoundationBars> bars, double pulled) => FoundationDesigner.Check(f with { Bars = bars }, _ => [new("ELS", false, 800), new("ELU", true, 1120), new("VENTO", true, pulled)], At)
            .Checks.Single(k => k.Id == "VIGA_ALAVANCA_BARRAS").Trail.Symbols.Single(x => x.Name == "ancoragem inferior").Value;
        var strong = FoundationDesigner.LeverBars(f, FoundationDesigner.Check(f, _ => [new("ELS", false, 800), new("ELU", true, 1120), new("VENTO", true, 20 * n)], At));
        Assert.Equal(0, Low(strong, 1)); // sem tração
        // No pilar de 30 cm a barra com gancho entra 30 − 5 − φ de cima; a força é Md,inf decalado de d sobre 0,9·d. A seção de Md,inf fica a menos de d da face.
        var (low, top) = (strong.Single(b => b.Position == LeverPositions.Bottom), strong.Where(b => b.Position == LeverPositions.Top || b.Position == LeverPositions.TopShort).Max(b => b.Diameter));
        Assert.InRange(Low(strong, 20 * n), 0.5, 1);
        Assert.Equal(Low(strong, 20 * n) * low.Count, Low([.. strong.Select(b => b == low ? b with { Count = 2 * low.Count } : b)], 20 * n) * 2 * low.Count, 6);
    }

    [Fact]
    public void CombinedFootingWithBothColumnsInTensionBendsTheOtherWay()
    {
        // A viga de CombinedFootingIsDesignedAsAnInvertedBeam com −30 e −20 kN, segura pelo peso (120/1,2 = 100 kN): a base segue toda em contato
        // e os momentos são os de 840 e 560 kN na proporção das cargas, com o sinal trocado. Antes a combinação era descartada sem aviso.
        var f = new Foundation(1, FoundationKind.CombinedFooting, [new(1, 0.3, 0.3), new(3, 0.3, 0.3)], 6, 1, 0.8, 0.05, 30_000)
        { SoilPressure = 200, OffsetX = 1.6, FillHeight = 0 };
        FoundationCheckOf(-30, -20, out var beam);
        double Sym(string n) => beam.Trail.Symbols.Single(x => x.Name == n).Value;
        Assert.Equal(336.0 * 30 / 840, Sym("Md+"), 0.05);
        Assert.Equal(-228.67 * 30 / 840, Sym("Md−"), 0.05);
        Assert.True(Sym("As,sup,b") > 0);
        Assert.True(beam.Ok);
        // Puxando mais do que o peso segura, reprova.
        FoundationCheckOf(-70, -40, out beam);
        Assert.False(beam.Ok);

        void FoundationCheckOf(double n1, double n2, out MemberCheck check) => check = FoundationDesigner.Check(f,
            n => [new("ELS", false, n == 1 ? 600 : 400), new("ELU", true, n == 1 ? n1 : n2)], At).Checks.Single(k => k.Id == "VIGA_ASSOCIADA");
    }

    [Fact]
    public void CombinedFootingHangsFromTheTensionColumnWithTransverseTopBars()
    {
        // Pilar 1 de 0,30 m puxado com 300 kN, sapata de 6 × 1,5 × 0,42 m com aterro: T = 300·(1,5 − 0,3)/(8·d) na faixa 0,30 + 2·d, e as barras vão
        // iguais nos 6 m. Equilíbrio das bielas da sapata rígida (NBR 6118:2023, 22.6.3), com o peso no lugar do solo.
        var f = new Foundation(1, FoundationKind.CombinedFooting, [new(1, 0.3, 0.3), new(3, 0.3, 0.3)], 6, 1.5, 0.42, 0.05, 30_000)
        {
            SoilPressure = 200, OffsetX = 1.6, FillHeight = 2, FillUnitWeight = 20,
            Bars = [new("a", 0.010, 12), new("b", 0.010, 40), new(CombinedPositions.Top, 0.016, 10), new(CombinedPositions.Stirrups, 0.008, 6, 0.15)],
        };
        MemberCheckResult Run(Foundation x) => FoundationDesigner.Check(x, n => [new("ELS", false, n == 1 ? 100 : 500), new("ELU", true, n == 1 ? -300 : 300)], At);
        var d = 0.42 - 0.05 - 0.008 - 0.016 - 0.010 / 2;
        var need = StrutAndTie.TieSteel(300 * 1.2 / (8 * d)) * 1e4 * 6 / (0.3 + 2 * d);
        Assert.Equal(need, Run(f).Checks.Single(k => k.Id == "VIGA_ASSOCIADA").Trail.Symbols.Single(x => x.Name == "As,sup,b").Value, 9);
        Assert.Contains(Run(f).Notes, n => n.Id == "TIRANTE_DE_CIMA");
        var count = (int)Math.Ceiling(need / (Math.PI / 4));
        var armed = f with { Bars = [.. f.Bars!, new(CapBars.TopB, 0.010, count)] };
        Assert.DoesNotContain(Run(armed).Notes, n => n.Id == "TIRANTE_DE_CIMA");
        Assert.Equal(need / (count * Math.PI / 4), Run(armed).Checks.Single(k => k.Id == "ARMADURA_SUPERIOR_B").Utilization, 9);
    }

    [Fact]
    public void ColumnInTensionChecksTheInvertedStrutsAndMissingFillIsPending()
    {
        // Sapata 2 × 2 × 0,6 sem aterro informado: W = 60 kN; pilar tracionado com 40 kN ≤ 0,9·60 = 54: a sapata trabalha
        // invertida, tirantes de cima 40·(2 − 0,4)/(8·0,54) (22.6.3). Sem a altura do aterro, a pendência aparece.
        var f = new Foundation(1, FoundationKind.Footing, [new(1, 0.4, 0.4)], 2, 2, 0.6, 0.05, 30_000) { SoilPressure = 300 };
        var r = FoundationDesigner.Check(f, _ => [new("ELS", false, 500), new("ELU", true, 700), new("VENTO", true, -40)], At);
        var pulled = r.Checks.Single(k => k.Id == "BIELA_TRACAO");
        Assert.Equal("VENTO", pulled.Combination);
        Assert.Equal(StrutAndTie.TieSteel(40 * 1.6 / (8 * 0.54)) * 1e4, pulled.Trail.Symbols.Single(x => x.Name == "As,sup,a").Value, 9);
        // M = 40·1,6/8 = 8 kN·m em 2 m: cabe no concreto simples da face de cima (σct,Rd·h²/6 por metro), sem pendência. Com sismo o concreto
        // simples não vale (24.2) e a sapata pede a posição de cima, que gravada entra na verificação.
        Assert.DoesNotContain(r.Notes, n => n.Id == "TIRANTE_DE_CIMA");
        // Base que descola com sismo: a malha de cima é pedida nas duas posições que tiverem tração, e gravada tira a pendência.
        FoundationLoad[] tilted = [new("ELS", false, 30), new("ELU", true, 40, 85)];
        var flat = f with { A = 2.0, B = 1.2, FillHeight = 1.4 };
        var open = FoundationDesigner.Check(flat, _ => tilted, At, seismic: true);
        Assert.Contains("\"superior a\"", open.Notes.Single(n => n.Id == "SAPATA_FACE_SUPERIOR").Message);
        var face = open.Checks.Single(k => k.Id == "FLEXAO_FACE_SUPERIOR").Trail.Symbols;
        Assert.Equal(face.Single(s => s.Name == "As,sup").Value * 1.2, face.Single(s => s.Name == "As,sup,a").Value, 9);
        var meshed = FoundationDesigner.Check(flat with { Bars = [new("superior a", 0.0125, 12), new("superior b", 0.0125, 20)] }, _ => tilted, At, seismic: true);
        Assert.DoesNotContain(meshed.Notes, n => n.Id == "SAPATA_FACE_SUPERIOR");
        Assert.Equal(face.Single(s => s.Name == "As,sup,a").Value / (12 * Math.PI * 1.25 * 1.25 / 4), meshed.Checks.Single(k => k.Id == "ARMADURA_SUPERIOR_A").Utilization, 9);

        var wide = f with { A = 3, B = 3, H = 0.87, FillHeight = 6 };
        FoundationLoad[] Strong(int _) => [new("ELS", false, 500), new("ELU", true, 700), new("VENTO", true, -600)];
        var bare = FoundationDesigner.Check(wide, Strong, At, seismic: true);
        Assert.Equal(2, bare.Notes.Count(n => n.Id == "TIRANTE_DE_CIMA"));
        var armed = FoundationDesigner.Check(wide with { Bars = [new("superior a", 0.0125, 16), new("superior b", 0.0125, 16)] }, Strong, At, seismic: true);
        Assert.DoesNotContain(armed.Notes, n => n.Id == "TIRANTE_DE_CIMA");
        Assert.True(armed.Checks.Single(k => k.Id == "ARMADURA_SUPERIOR_A").Ok);
        // E sai no desenho e na lista, junto ao topo, a em cima de b.
        var model = new StructuralModel { Foundations = [wide with { Bars = [new("superior a", 0.0125, 16), new("superior b", 0.0125, 16)] }] };
        model.AddNode(1, 0, 0, 0);
        var laid = Reacao.Codes.Concrete.ConcreteMemberDesigner.FoundationRebars(model, 1)!.Bars;
        Assert.Equal([-0.05 - 0.00625, -0.05 - 0.01875], laid.Select(b => Math.Round(b.Points.Max(x => x.Z), 9)));
        // Piramidal: a mesma posição, com o tirante na altura média da seção, e cada barra acompanhando a face de cima sem sair do concreto.
        var sloped = wide with { EdgeHeight = 0.40, TopMargin = 0.05 };
        double Need(Foundation x) => FoundationDesigner.Check(x, _ => [new("ELS", false, 500), new("ELU", true, 700), new("VENTO", true, -400)], At, seismic: true)
            .Checks.Single(k => k.Id == "BIELA_TRACAO").Trail.Symbols.Single(s => s.Name == "As,sup,a").Value;
        // Mesa de 0,5 m: altura média (3·0,40 + (3 + 0,5)/2·0,47)/3 = 0,6742 m, contra 0,87.
        Assert.Equal(Need(wide) * (0.87 - 0.06) / (0.40 + 1.75 * 0.47 / 3 - 0.06), Need(sloped), 6);
        sloped = sloped with { Bars = [new("superior a", 0.0125, 16), new("superior b", 0.0125, 16)] };
        Assert.DoesNotContain(FoundationDesigner.Check(sloped, Strong, At, seismic: true).Notes, n => n.Id == "TIRANTE_DE_CIMA");
        model.Foundations = [sloped];
        var ramped = Reacao.Codes.Concrete.ConcreteMemberDesigner.FoundationRebars(model, 1)!.Bars;
        Assert.Equal(32, ramped.Sum(b => b.Count));
        double Face(double x) => 0.40 + 0.47 * Math.Clamp((1.5 - Math.Abs(x)) / 1.25, 0, 1);
        Assert.All(ramped, b => Assert.All(b.Points, p => Assert.InRange(p.Z + 0.87, 0.05 - 1e-9, Math.Min(Face(p.X), Face(p.Y)) - 0.05 - 0.00625 + 1e-9)));
        Assert.Equal(0.87 - 0.05625 * Math.Sqrt(1 + 0.376 * 0.376), ramped.Max(b => b.Points.Max(p => p.Z)) + 0.87, 9);
        var fill = Assert.Single(r.Notes, n => n.Id == "ATERRO_NAO_INFORMADO");
        Assert.True(PendingChecks.IsPending(fill));
        Assert.DoesNotContain(FoundationDesigner.Check(f with { FillHeight = 0 }, _ => [new("ELS", false, 500)], At).Notes, n => n.Id == "ATERRO_NAO_INFORMADO");
    }

    [Fact]
    public void EdgeAndCombinedFootingsFlexibleAcrossAreNotApproved()
    {
        // NBR 6118:2023, 22.6.1 na largura: (1,8 − 0,3)/3 = 0,50 m. Com h = 0,45 as bielas da rígida não valem; com 0,50, sim.
        FoundationLoad[] Loads(int n) => [new("ELS", false, n == 1 ? 300 : 200), new("ELU", true, n == 1 ? 420 : 280)];
        var combined = new Foundation(1, FoundationKind.CombinedFooting, [new(1, 0.3, 0.3), new(3, 0.3, 0.3)], 6, 1.8, 0.5, 0.05, 30_000)
        { SoilPressure = 200, OffsetX = 1.6, FillHeight = 0 };
        var edge = new Foundation(1, FoundationKind.EdgeFooting, [new(1, 0.3, 0.3)], 1.5, 1.8, 0.5, 0.05, 30_000)
        { SoilPressure = 300, OffsetX = 0.6, LeverNode = 3, FillHeight = 0 };
        foreach (var f in new[] { combined, edge })
        {
            Assert.DoesNotContain(FoundationDesigner.Check(f, Loads, At).Notes, n => n.Id == "SAPATA_FLEXIVEL");
            Assert.False(FoundationDesigner.FlexibleAcross(f));
            var thin = FoundationDesigner.Check(f with { H = 0.45 }, Loads, At);
            Assert.Contains(thin.Notes, n => n.Id == "SAPATA_FLEXIVEL" && n.Kind == CriteriaIssueKind.Error);
            Assert.NotEqual(CheckStatus.Ok, thin.Status);
            Assert.True(FoundationDesigner.FlexibleAcross(f with { H = 0.45 }));
        }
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
        // Arrancamento pela soma dos dois pilares: 200 kN contra 120/1,2 (NBR 6122:2019, 6.2.1.1.2).
        Assert.Equal(200 / 100.0, r.Checks.Single(k => k.Id == "ARRANCAMENTO").Utilization, 9);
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
        Assert.Equal(direct.Checks.Select(k => k.Utilization), r.Checks.Where(k => k.Id != "COBRIMENTO").Select(k => k.Utilization).Select(u => Math.Round(u, 12)), new ToleranceComparer());

        // Três estacas em L, pilar sobre a do canto deslocado: reações com o pilar fora do centroide e o peso do bloco
        // (25·1,8·1,8·0,9 = 72,9 kN) no centroide das estacas, sem momento.
        var odd = f with { Piles = [new(0.8, 0), new(-0.4, 0), new(-0.4, 1.2)] };
        var g = FoundationDesigner.Check(odd, _ => loads, At);
        var expected = PileCap.Reactions([(0.8, 0), (-0.4, 0), (-0.4, 1.2)], 1200 + 72.9, -1200 * 0.4, -1200 * 0);
        // Pela estática (três apoios): em torno de y = 0, R3 = 0; 0,8·R1 = 0,4·R2 com R1 + R2 = 1200; mais 24,3 do peso em cada.
        Assert.Equal([424.3, 824.3, 24.3], expected.Select(x => Math.Round(x, 9)));
        Assert.Equal(expected.Max() / 400, g.Checks.Single(k => k.Id == "ESTACAS").Utilization, 9);
        Assert.Contains(g.Checks, k => k.Id == "BIELA_ESTACA");
    }

    [Fact]
    public void PileCapFollowsTheProjectLimitsOfAngleAndSpacing()
    {
        // Quatro estacas φ40 a 1,2 m (3 diâmetros): d = 0,84 e projeção 0,8485 − 0,4·√2/4 = 0,7071 dão tg θ = 1,188, 49,9°.
        // Em L (uma na diagonal do pilar): modelo geral, com a biela mais abatida bem abaixo de 50°.
        var f = new Foundation(1, FoundationKind.PileCap, [new(1, 0.4, 0.4)], 1.8, 1.8, 0.9, 0.05, 30_000)
        { Piles = [new(0.6, 0.6), new(-0.6, 0.6), new(-0.6, -0.6), new(0.6, -0.6)], PileDiameter = 0.4, PileCapacity = 400 };
        var odd = f with { Piles = [new(0.8, 0), new(-0.4, 0), new(-0.4, 1.2)] };
        IReadOnlyList<FoundationLoad> loads = [new("ELS", false, 1200), new("ELU", true, 1680)];
        List<string> Notes(Foundation cap, params (string Key, string Value)[] options) =>
            [.. FoundationDesigner.Check(cap, _ => loads, At, ConcreteCriteria.FromOptions(options.ToDictionary(o => o.Key, o => o.Value))).Notes
                .Where(n => n.Id is "ANGULO_BIELA" or "ESPACAMENTO_ESTACAS").Select(n => n.Id)];
        Assert.Empty(Notes(f));
        Assert.Empty(Notes(f, (ConcreteCriteriaKeys.PileCapMinAngle, "45"), (ConcreteCriteriaKeys.PileCapMaxAngle, "55"), (ConcreteCriteriaKeys.PileCapMinSpacing, "3")));
        Assert.Equal(["ANGULO_BIELA"], Notes(f, (ConcreteCriteriaKeys.PileCapMinAngle, "50")));
        Assert.Equal(["ANGULO_BIELA"], Notes(f, (ConcreteCriteriaKeys.PileCapMaxAngle, "49")));
        Assert.Equal(["ESPACAMENTO_ESTACAS"], Notes(f, (ConcreteCriteriaKeys.PileCapMinSpacing, "3.5")));
        Assert.Equal(["ANGULO_BIELA", "ESPACAMENTO_ESTACAS"], Notes(odd, (ConcreteCriteriaKeys.PileCapMinAngle, "50"), (ConcreteCriteriaKeys.PileCapMinSpacing, "3.5")).Order());
        Assert.Throws<FormatException>(() => Notes(f, (ConcreteCriteriaKeys.PileCapMinAngle, "20")));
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
