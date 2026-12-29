using Reacao.Catalogs;
using Reacao.Catalogs.Sections;
using Reacao.Codes.Concrete;
using Reacao.Codes.Concrete.Fire;
using Reacao.Codes.Design;
using Reacao.Core.Model;

namespace Reacao.Codes.Tests.Concrete;

/// <summary>
/// Situação de incêndio (ABNT NBR 15200:2024; nas vigas, lajes e no método analítico as tabelas são as de 2012, as dos trabalhos citados). Edifício residencial de três pavimentos da monografia de Camila (UFMG, 2022,
/// "TCC - Camila", repositorio.ufmg.br/handle/1843/48512), itens 7.2 a 7.4, p. 39 a 42; e o pilar P5 de Almeida (UFU, 2018,
/// repositorio.ufu.br/handle/123456789/21887), p. 49 e 50.
/// </summary>
public sealed class FireDesignTests
{
    [Theory] // Tabela 16, p. 42: c1 mínimo por interpolação, TRRF de 30 min.
    [InlineData(0.15, true, 12.4)]  // V1 e V6
    [InlineData(0.12, true, 13.5)]  // V2 e V7
    [InlineData(0.20, false, 15.0)] // V3 e V8
    [InlineData(0.15, false, 16.3)] // V4 e V5
    [InlineData(0.12, false, 20.0)] // V9
    public void Beam_axis_distance_follows_the_published_building(double b, bool continuous, double c1)
    {
        Assert.Equal(c1, FireDesign.Beam(30, b, continuous, singleLayer: false).C1 * 1000, 0.051);
        // Barra de canto de camada única em viga estreita: mais 10 mm.
        var corner = FireDesign.Beam(30, b, continuous, singleLayer: true).C1 * 1000 - c1;
        Assert.Equal(continuous || b <= 0.16 ? 10 : 0, corner, 0.051);
    }

    [Theory] // P. 39 e 40: até que tempo cada laje de 10 cm atende (a altura limita a 90 min; o c1, ao tempo da coluna).
    [InlineData(1.4, 22.5, 120)] // L1
    [InlineData(2.4, 24.0, 60)]  // L2
    [InlineData(1.1, 22.5, 120)] // L3
    [InlineData(2.0, 22.5, 90)]  // L4
    public void Slab_time_follows_the_published_building(double ratio, double c1, int minutes)
    {
        Assert.Equal(minutes, FireDesign.Times.Last(t => FireDesign.Slab(t, FireSlab.TwoWay, ratio).C1 * 1000 <= c1));
        Assert.Equal(90, FireDesign.Times.Last(t => FireDesign.Slab(t, FireSlab.TwoWay, ratio).Height <= 0.10));
    }

    [Fact]
    public void Column_time_follows_the_published_terms()
    {
        // P5, 15 × 30, c1 = 40 mm, ℓe,fi = 3 m, Rμ = 76,9 e 70,1: Ra = 16, Rl = 19,2, Rb = 0 (o autor zerou, porque b' = 180
        // não chega a 190) e Rn = 0 dão 106 e 95 min. Aqui o pilar sai fora do alcance do método, em vez de um tempo.
        foreach (var (rMu, minutes) in new[] { (76.9, 106), (70.1, 95) })
        {
            var r = FireDesign.Column(1 - rMu / 83, 0.040, 3, 0.045, 0.15, 0.30, 4, 0.007 * 0.045, 0);
            Assert.Equal((rMu, 16.0, 19.2, 0.0), (Math.Round(r.Rmu, 1), Math.Round(r.Ra, 1), Math.Round(r.Rl, 1), r.Rn));
            Assert.Equal(minutes, 120 * Math.Pow((r.Rmu + r.Ra + r.Rl) / 120, 1.8), 0.5);
            Assert.Contains("190", r.OutOfRange);
        }

        // 30 × 40 com 8 barras: b' = 2·1200/70 = 34,3 cm. 41,5 + 9,6 + 19,2 + 30,9 + 12 = 113,2: TRF = 120·0,943^1,8 = 108 min.
        var ok = FireDesign.Column(0.5, 0.036, 3, 0.12, 0.30, 0.40, 8, 0.0016, 0.02);
        Assert.Null(ok.OutOfRange);
        Assert.Equal(108, ok.Minutes, 0.5);
        Assert.NotNull(FireDesign.Column(0.5, 0.036, 3, 0.12, 0.30, 0.40, 8, 0.0016, 0.05).OutOfRange); // e > 0,15·b
        Assert.NotNull(FireDesign.Column(0.5, 0.036, 6.5, 0.12, 0.30, 0.40, 8, 0.0016, 0.02).OutOfRange);
    }

    private sealed class Forces(SectionForces[] stations) : IDesignForces
    {
        public IReadOnlyList<DesignCombination> Combinations { get; } = [new("ELU", true)];
        public IReadOnlyList<SectionForces> Stations(int memberId, string combination) => stations;
    }

    private static MemberCheckResult Check(MemberRole role, double b, double h, string? minutes, double height, params SectionForces[] stations) =>
        CheckSaved(null, role, b, h, minutes, height, stations);

    private static MemberCheckResult CheckSaved(BarSet? saved, MemberRole role, double b, double h, string? minutes, double height, SectionForces[] stations)
    {
        var m = new StructuralModel();
        m.SetDesignCriterion(new DesignCriterion("Concreto", MaterialKind.CastInPlaceConcrete, new MemberDesign { Role = role })
        { Options = minutes is null ? new Dictionary<string, string>() : new Dictionary<string, string> { [ConcreteCriteriaKeys.FireMinutes] = minutes } });
        var (start, end) = (m.AddNode(1, 0, 0, 0), role == MemberRole.Column ? m.AddNode(2, 0, 0, height) : m.AddNode(2, height, 0, 0));
        m.AddSupport(Support.Fixed(start));
        m.AddSupport(Support.Fixed(end));
        m.AddMember(new Member(1, start, end, new RectangleSection(b, h).ToCoreSection(), Reacao.Catalogs.Materials.Concrete.FromFck(30).ToCoreMaterial())
        { Design = new MemberDesign { Role = role }, Criterion = new CriterionLink("Concreto") });
        if (saved is not null)
            m.Reinforcements = [new MemberReinforcement(1) { Longitudinal = saved }];
        return Assert.Single(new ConcreteMemberDesigner().Check(m, new Forces(stations)));
    }

    private static double S(MemberCheck c, string name) => c.Trail.Symbols.Single(x => x.Name == name).Value;

    [Fact]
    public void Beam_is_checked_only_with_the_time_in_the_criterion_and_by_its_own_continuity()
    {
        SectionForces[] simple = [new(0, 0, 0, 60, 0, 0, 0), new(2.5, 0, 0, 0, 0, 75, 0), new(5, 0, 0, -60, 0, 0, 0)];
        SectionForces[] framed = [new(0, 0, 0, 60, 0, -50, 0), new(2.5, 0, 0, 0, 0, 40, 0), new(5, 0, 0, -60, 0, -50, 0)];
        Assert.DoesNotContain(Check(MemberRole.Beam, 0.15, 0.50, null, 5, simple).Checks, c => c.Id == "INCENDIO");
        // CAA II: c1 = 30 + 5 + φ/2. Com 60 min e 15 cm, a biapoiada pede perto de 46 mm (com a barra de canto) e a contínua, perto de 30.
        var one = Check(MemberRole.Beam, 0.15, 0.50, "60", 5, simple).Checks.Single(c => c.Id == "INCENDIO");
        var many = Check(MemberRole.Beam, 0.15, 0.50, "60", 5, framed).Checks.Single(c => c.Id == "INCENDIO");
        Assert.True(!one.Ok && many.Ok); // sem o alívio pela sobra de armadura, que em 2024 não vale para vigas
        Assert.False(Check(MemberRole.Beam, 0.15, 0.50, "90", 5, simple).Checks.Single(c => c.Id == "INCENDIO").Ok); // 57 mm mais o canto
        Assert.Equal(36.25 + 10, S(one, "c1,mín"), 0.01);
        Assert.Equal(19.43 + 10, S(many, "c1,mín"), 0.01);
        Assert.True(Check(MemberRole.Beam, 0.10, 0.50, "60", 5, framed).Checks.Single(c => c.Id == "INCENDIO") is { Ok: false } narrow && S(narrow, "bmín") == 120);
    }

    [Fact]
    public void Column_time_falls_with_the_load_and_what_the_method_does_not_cover_stays_pending()
    {
        MemberCheckResult Column(double b, double h, double n, double my = 0) =>
            Check(MemberRole.Column, b, h, "60", 3, new(0, -n, 0, 0, 0, my, 0), new(3, -n, 0, 0, 0, my, 0));
        var (light, heavy) = (Column(0.30, 0.30, 600).Checks.Single(c => c.Id == "INCENDIO"), Column(0.30, 0.30, 1200).Checks.Single(c => c.Id == "INCENDIO"));
        // Mesmas barras mínimas e momento mínimo proporcional à normal: μ dobra com a carga.
        Assert.Equal(2 * S(light, "μfi"), S(heavy, "μfi"), 0.002);
        // Ordem de grandeza por fora: μ = 0,7·600/(NRd com e mínima) com NRd entre 0,6 e 1,0 de 0,85·fcd·Ac + As·fyd ≈ 2000 kN.
        Assert.InRange(S(light, "μfi"), 0.7 * 600 / 2000, 0.7 * 600 / 1200);
        Assert.True(light.Ok && S(light, "TRF") > S(heavy, "TRF"));
        Assert.Equal(S(light, "TRF"), 120 * Math.Pow((S(light, "Rμ") + S(light, "Ra") + S(light, "Rl") + S(light, "Rb") + S(light, "Rn")) / 120, 1.8), 9);

        foreach (var (r, why) in new[] { (Column(0.30, 0.30, 600, 120), "Anexo E"), (Column(0.30, 0.30, -50), "tração") })
        {
            Assert.DoesNotContain(r.Checks, c => c.Id == "INCENDIO");
            Assert.Contains(r.Notes, n => PendingChecks.IsPending(n) && n.Id == PendingChecks.Fire && n.Message.Contains(why));
        }

        // 14 cm: menos que os 15 cm da menor linha do Anexo E, então reprova em vez de ficar pendente.
        Assert.True(Column(0.14, 0.30, 200).Checks.Single(c => c.Id == "INCENDIO") is { Ok: false } slim && S(slim, "bmín") >= 150);
        Assert.True(Column(0.14, 0.30, 200, 40).Checks.Single(c => c.Id == "INCENDIO") is { Ok: false } bent && S(bent, "bmín") >= 150); // e > 0,5·b
    }

    // NBR 15200:2024, Tabela 13 (duas ou mais faces), nos valores da tabela e no meio deles.
    [Theory]
    [InlineData(60, 0.20, 120, 10)]
    [InlineData(120, 0.70, 220, 35)]
    [InlineData(120, 0.525, 190, 30)]
    public void Wall_column_follows_table_13(int minutes, double mu, double b, double c1)
    {
        var r = FireDesign.Wall(minutes, mu, 20);
        Assert.Equal((b, c1, null), (Math.Round(r.Width * 1000, 6), Math.Round(r.C1 * 1000, 6), r.Problem));
        Assert.NotNull(FireDesign.Wall(minutes, 0.75, 20).Problem);
        Assert.NotNull(FireDesign.Wall(minutes, mu, 41).Problem);
    }

    // NBR 15200:2024, Anexo E: (ω, νfi, λfi, e em mm, b e c1 em mm) e a largura mínima, à mão a partir das células citadas.
    [Theory]
    [InlineData(60, 0.1, 0.5, 50, 10, 300, 25, 250)]    // E.1: 250/25
    [InlineData(60, 0.1, 0.5, 60, 10, 300, 32.5, 275)]  // E.1: 250/40 e 300/25, no meio
    [InlineData(60, 0.1, 0.5, 55, 10, 300, 25, 275)]    // E.1: entre 250/25 (λ 50) e 300/25 (λ 60)
    [InlineData(60, 0.3, 0.5, 50, 10, 300, 25, 250)]    // entre E.1 (250/25) e E.4 (200/40:250/25)
    [InlineData(120, 0.5, 0.3, 40, 75, 300, 25, 550)]   // E.5: 350/50:550/25, e = 0,25·b
    [InlineData(120, 0.5, 0.3, 40, 42.5, 300, 25, 400)] // entre E.4 (250/25) e E.5 (550/25), e no meio de 10 e 75 mm
    [InlineData(30, 1.0, 0.7, 30, 150, 300, 30, 500)]   // E.9: 500/30:550/25
    [InlineData(90, 0.1, 0.7, 60, 10, 400, 25, 550)]    // E.1: 450/50 e 55/25 impresso, 550/25
    public void General_table_interpolates_annex_e(int minutes, double omega, double nu, double lambda, double e, double b, double c1, double width)
    {
        var r = FireDesign.General(minutes, omega, nu, lambda, e / 1000, b / 1000, c1 / 1000);
        Assert.Null(r.Problem);
        Assert.Equal(width, r.Width * 1000, 1e-6);
    }

    [Fact]
    public void General_table_refuses_what_is_outside_its_limits()
    {
        ColumnFireTable At(double omega = 0.5, double nu = 0.3, double lambda = 40, double e = 0.02, double b = 0.3) => FireDesign.General(60, omega, nu, lambda, e, b, 0.04);
        Assert.Null(At().Problem);
        Assert.All(new[] { At(omega: 0.05), At(omega: 1.2), At(nu: 0.8), At(lambda: 85), At(e: 0.16), At(omega: 0.1, nu: 0.7, lambda: 80, e: 0.15) }, r => Assert.NotNull(r.Problem));
        // Com mais carga, esbeltez, excentricidade ou tempo, a largura pedida não diminui (c1 de 25 mm, dentro das tabelas).
        Assert.True(At(nu: 0.5).Width >= At().Width && At(lambda: 60).Width >= At().Width && At(e: 0.06).Width >= At().Width);
    }

    [Fact]
    public void Thin_eccentric_and_wall_columns_leave_the_pending_list_through_the_2024_tables()
    {
        MemberCheck Fire(double b, double h, double n, double my, BarSet bars) =>
            CheckSaved(bars, MemberRole.Column, b, h, "30", 3, [new(0, -n, 0, 0, 0, my, 0), new(3, -n, 0, 0, 0, my, 0)]).Checks.Single(c => c.Id == "INCENDIO");
        // 15 × 40, b' = 1,2·15 = 18 cm, abaixo de 19: ω = 4,91·43,5/(600·2,143) = 0,166 com 4 φ 12,5; λ = 3/(0,15/√12) = 69,3.
        var thin = Fire(0.15, 0.40, 200, 0, new BarSet(4, 0.0125));
        Assert.Equal("Anexo E", thin.Reference.Item);
        Assert.Equal(69.3, S(thin, "λfi"), 0.05);
        Assert.Equal(4 * Math.PI * 0.0125 * 0.0125 / 4 * 434783 / (0.060 * 30000 / 1.4), S(thin, "ω"), 0.001);
        Assert.Equal(15 + 0.03 * 150, S(thin, "e"), 0.01); // a mínima, sem momento na análise
        // 30 × 30 com e = 10 cm, acima de 0,15·b.
        Assert.Equal("Anexo E", Fire(0.30, 0.30, 600, 60, new BarSet(8, 0.016)).Reference.Item);
        // 20 × 120: Tabela 13, 30 min, 120/10.
        var wall = Fire(0.20, 1.20, 600, 0, new BarSet(16, 0.0125));
        Assert.Equal(("8.2.4, Tabela 13", 120.0, true), (wall.Reference.Item, S(wall, "bmín"), wall.Ok));
    }

    // NRd leva as barras gravadas, não as mínimas: 30 × 30 com 8 φ 20 (25,1 cm²) contra 6 φ 10, as automáticas com TRRF. μ = 0,7·Nd/NRd cai mais que
    // os 10 % que a menor parcela possível do aço já dá: (25,1 − 4,7)·fyd·½ sobre 0,85·fcd·Ac + As·fyd, uns 400 em 2000 kN.
    [Fact]
    public void Column_time_uses_the_saved_bars()
    {
        SectionForces[] stations = [new(0, -900, 0, 0, 0, 0, 0), new(3, -900, 0, 0, 0, 0, 0)];
        double Mu(BarSet? saved) => S(CheckSaved(saved, MemberRole.Column, 0.30, 0.30, "60", 3, stations).Checks.Single(c => c.Id == "INCENDIO"), "μfi");
        Assert.Equal(Mu(null), Mu(new BarSet(6, 0.010)), 9);
        Assert.True(Mu(new BarSet(8, 0.020)) < 0.9 * Mu(null));
    }

    // 8.2.2 e Figura 9: 5 φ 12,5 em cima, 90 min. A k-ésima barra é pedida até As(0)·(1 − 2,5·x/ℓ) cair a k − 1 barras, mais ℓb.
    [Fact]
    public void Top_bars_reach_further_from_90_minutes_on()
    {
        var concrete = new ConcreteDesignParameters(30);
        const double L = 6;
        Reacao.Codes.Concrete.Detailing.BeamEnvelopePoint[] envelope = [.. Enumerable.Range(0, 61).Select(i => i * L / 60).Select(x =>
            new Reacao.Codes.Concrete.Detailing.BeamEnvelopePoint(x, 0, Math.Min(0, -100 + 400 * Math.Min(x, L - x) / L * 1.5), 80))];
        IReadOnlyList<Reacao.Codes.Concrete.Detailing.DetailedBar> Top(bool fire) => [.. Reacao.Codes.Concrete.Detailing.BeamDetailing.Detail(L, 0.20, 0.50, 0.03, envelope,
            new(2, 0.0125), new(5, 0.0125), new(0.005, 0.15), concrete, splitNegatives: 0.1, fireNegatives: fire).Bars.Where(b => !b.Bottom)];
        var lb = Reacao.Codes.Concrete.Detailing.Anchorage.Basic(0.0125, concrete, goodBond: false);
        double Area(IReadOnlyList<Reacao.Codes.Concrete.Detailing.DetailedBar> bars, double x) => bars.Where(b => b.Start <= x && b.End >= x).Sum(b => b.Quantity) * Math.PI * 0.0125 * 0.0125 / 4;
        var d = 0.50 - 0.03 - 0.005 - 0.00625;
        var at0 = 100 / (0.9 * d * 434783); // As de 100 kN·m com z = 0,9·d, a hipótese do corte das barras
        var (cold, hot) = (Top(false), Top(true));
        var sections = Enumerable.Range(0, 31).Select(i => i * 0.3 * L / 30).ToList();
        Assert.All(sections, x => Assert.True(Area(hot, x + lb) >= at0 * (1 - 2.5 * x / L) - 1e-9, $"x = {x}"));
        Assert.Contains(sections, x => Area(cold, x + lb) < at0 * (1 - 2.5 * x / L));
    }

    [Fact]
    public void Concrete_above_c50_is_outside_the_code()
    {
        var m = new StructuralModel();
        m.SetDesignCriterion(new DesignCriterion("Concreto", MaterialKind.CastInPlaceConcrete, new MemberDesign { Role = MemberRole.Beam })
        { Options = new Dictionary<string, string> { [ConcreteCriteriaKeys.FireMinutes] = "60" } });
        var (a, b) = (m.AddNode(1, 0, 0, 0), m.AddNode(2, 5, 0, 0));
        m.AddMember(new Member(1, a, b, new RectangleSection(0.20, 0.50).ToCoreSection(), Reacao.Catalogs.Materials.Concrete.FromFck(60).ToCoreMaterial())
        { Design = new MemberDesign { Role = MemberRole.Beam }, Criterion = new CriterionLink("Concreto") });
        var r = Assert.Single(new ConcreteMemberDesigner().Check(m, new Forces([new(0, 0, 0, 60, 0, 0, 0), new(2.5, 0, 0, 0, 0, 75, 0), new(5, 0, 0, -60, 0, 0, 0)])));
        Assert.DoesNotContain(r.Checks, c => c.Id == "INCENDIO");
        Assert.Contains(r.Notes, n => n.Id == PendingChecks.Fire && n.Message.Contains("C50"));
    }

    [Fact]
    public void Time_outside_the_tables_is_refused()
    {
        Assert.Throws<FormatException>(() => ConcreteCriteria.FromOptions(new Dictionary<string, string> { [ConcreteCriteriaKeys.FireMinutes] = "45" }));
        Assert.Equal(120, ConcreteCriteria.FromOptions(new Dictionary<string, string> { [ConcreteCriteriaKeys.FireMinutes] = "120" }).FireMinutes);
    }
}
