using Reacao.Codes.Concrete;
using Reacao.Codes.Concrete.Beams;
using Reacao.Codes.Concrete.Detailing;

namespace Reacao.Codes.Tests.Concrete;

/// <summary>
/// Detalhamento de viga biapoiada de 6 m com 20 kN/m de cálculo (M = qL²/8 = 90 kN·m, V = qL/2 = 60 kN; Martha,
/// Análise de Estruturas, 2. ed., 2017, cap. 3), 20 × 50, C30, cobrimento 3 cm. Itens da ABNT NBR 6118:2023 citados
/// em cada conta.
/// </summary>
public class BeamDetailingTests
{
    private const double L = 6, Q = 20;

    private static IReadOnlyList<BeamEnvelopePoint> Envelope() =>
        Enumerable.Range(0, 25).Select(i => L * i / 24).Select(x => new BeamEnvelopePoint(x, Q * x * (L - x) / 2, 0, Q * (L / 2 - x))).ToList();

    private static BeamDetailingResult Detail(AdoptedBars bottom, AdoptedStirrups? stirrups = null) =>
        BeamDetailing.Detail(L, 0.20, 0.50, 0.03, Envelope(), bottom, null, stirrups ?? new(0.005, 0.15), new ConcreteDesignParameters(30));

    /// <summary>
    /// NBR 6118:2023, 18.3.2.4: a_ℓ/d·Vd sai da biela que nasce embaixo, no apoio que empurra a viga para cima. Conta à mão no balancim com
    /// V constante: apoiada no início, M(a_ℓ) = V·a_ℓ traciona embaixo; puxada para baixo ali, M(a_ℓ) = −V·a_ℓ traciona em cima.
    /// </summary>
    [Theory]
    [InlineData(1)]
    [InlineData(-1)]
    public void End_anchorage_takes_only_the_shear_that_presses_the_beam_on_the_support(int sign)
    {
        Reacao.Codes.Design.SectionForces At(double x) => new(x, 0, 0, sign * (x < L / 2 ? 250 : -250), 0, sign * 250 * Math.Min(x, L - x), 0);
        var envelope = BeamDetailing.Envelope([[.. Enumerable.Range(0, 21).Select(i => At(i * L / 20))]]);
        Assert.Equal(sign > 0 ? (250, 0) : (0, 250), envelope[0].Bearing);
        Assert.Equal(sign > 0 ? (0, 250) : (250, 0), envelope[^1].Bearing);

        var r = BeamDetailing.Detail(L, 0.20, 0.50, 0.03, envelope, new AdoptedBars(4, 0.016), new AdoptedBars(4, 0.016), new(0.005, 0.10), new ConcreteDesignParameters(30),
            new EndSupport(0.20, 0.20), new EndSupport(0.20, 0.20));
        var need = r.Checks.Single(c => c.Id == "ANCORAGEM_APOIO").Required;
        var least = Math.Max(0.10, Math.Max(0.3 * Anchorage.Basic(0.016, new ConcreteDesignParameters(30)), 10 * 0.016)); // ℓb,mín, 9.4.2.5
        if (sign > 0)
            Assert.True(need > 1.3 * least, $"{need}");
        else
            Assert.Equal(least, need, 3);
    }

    [Fact]
    public void Bottom_bars_run_uncut_when_asked()
    {
        // 90 kN·m no meio do vão: com 4 φ 16, parte das barras para onde o diagrama deixa de pedir (18.3.2.3).
        BeamDetailingResult Run(bool full) => BeamDetailing.Detail(L, 0.20, 0.50, 0.03, Envelope(), new AdoptedBars(4, 0.016), null,
            new(0.005, 0.15), new ConcreteDesignParameters(30), fullBottom: full);
        Assert.Contains(Run(false).Bars, b => b.Bottom && b.Role == "cortada");
        var bar = Assert.Single(Run(true).Bars, b => b.Bottom);
        Assert.Equal((4, true, true), (bar.Quantity, bar.HookStart, bar.HookEnd));
    }

    [Fact]
    public void Bars_reach_the_far_face_of_the_end_column_and_the_anchorage_is_compared_with_it()
    {
        // Pilar 45 cm na direção da viga, centrado no nó, nas duas pontas: a barra corrida vai de −0,225 + 0,03 + 0,008 =
        // −0,187 m a 6,187 m (a perna do gancho com a face de fora no cobrimento, 7.4.7) e o trecho reto dentro do pilar é
        // 0,45 − 0,038 = 0,412 m (18.3.2.4.1).
        var column = new EndSupport(0.225, 0.225);
        var r = BeamDetailing.Detail(L, 0.20, 0.50, 0.03, Envelope(), new AdoptedBars(4, 0.016), null, new(0.005, 0.15),
            new ConcreteDesignParameters(30), column, column);
        var corrida = r.Bars.First(b => b.Bottom);
        Assert.Equal(-0.187, corrida.Start, 9);
        Assert.Equal(6.187, corrida.End, 9);
        Assert.Equal(6.374 + 2 * BeamDetailing.HookExtra(0.016), corrida.Length, 9);
        var anchorage = r.Checks.Single(c => c.Id == "ANCORAGEM_APOIO");
        Assert.Equal(0.412, anchorage.Provided, 9);
        Assert.True(anchorage.Ok);

        // Pilar de 20 cm com inserção na face (nó na face de fora): só 16 cm de trecho reto, abaixo do mínimo
        // 0,3·ℓb = 20 cm das φ20 (9.4.2.5): elas não contam, e a força vai toda para grampos. Ela é a maior entre (a_ℓ/d)·Vd = 60 kN
        // (18.3.2.4-b) e a da flexão na face de dentro (18.3.2.4-a), com o diagrama decalado: em x = 0,20 + 0,455 m, a corda da
        // parábola dá M = 34,9 kN·m, ou 34,9/(0,9·0,455·43,48) = 1,96 cm². Três φ12,5 (7,36 cm², 0,7·ℓb = 29,2 cm) mobilizam
        // 7,36·0,1438/0,292 = 3,63 cm². Ficam acima das barras de baixo, a 0,4 + 3,25·i cm do centro delas, e o desenho ainda pode subir
        // cada um 5 cm: 8,6, 16,9 e 25,1 cm a menos nos 41,0 cm de z, ou 0,588 da força (equilíbrio de momentos), 2,13 cm².
        var thin = BeamDetailing.Detail(L, 0.20, 0.50, 0.03, Envelope(), new AdoptedBars(2, 0.020), null, new(0.005, 0.15),
            new ConcreteDesignParameters(30), new EndSupport(0, 0.20), new EndSupport(0, 0.20));
        var tight = thin.Checks.Single(c => c.Id == "ANCORAGEM_APOIO");
        Assert.Equal(0.16, tight.Provided, 9);
        Assert.True(tight.Ok);
        Assert.Equal(1.96 / 2.13, tight.Required / tight.Provided, 2);
        Assert.Equal([(true, 3, 0.0125), (false, 3, 0.0125)], thin.Hairpins.Select(p => (p.AtStart, p.Count, p.Diameter)));
        Assert.Empty(r.Hairpins);
        Assert.Equal(0.04, thin.Bars.First(b => b.Bottom).Start, 9);
    }

    [Fact]
    public void Anchorage_at_an_end_column_uses_the_shear_of_that_end()
    {
        // Balanço apoiado: V = 30 kN na ponta com pilar e 150 kN na outra, que não tem pilar. NBR 6118:2023, 18.3.2.4-b: a
        // força a ancorar é (a_ℓ/d)·Vd do próprio apoio (o momento é pequeno e não manda). Trocar os lados dá a mesma conta; com pilar nos dois, vale o pior.
        var points = Enumerable.Range(0, 25).Select(i => L * i / 24).Select(x => new BeamEnvelopePoint(x, 10, 0, 30 + 120 * x / L)).ToList();
        var mirror = points.Select(p => p with { X = L - p.X }).OrderBy(p => p.X).ToList();
        var column = new EndSupport(0.125, 0.25);
        Reacao.Codes.Concrete.Detailing.DetailingCheck Run(IReadOnlyList<BeamEnvelopePoint> e, EndSupport a, EndSupport b) => BeamDetailing.Detail(L, 0.20, 0.50, 0.03, e,
            new AdoptedBars(3, 0.010), null, new(0.005, 0.10), new ConcreteDesignParameters(30), a, b).Checks.Single(c => c.Id == "ANCORAGEM_APOIO");
        var light = Run(points, column, default);
        var heavy = Run(points, default, column);
        Assert.True(light.Required < heavy.Required);
        Assert.Equal(light.Required, Run(mirror, default, column).Required, 9);
        Assert.Equal(heavy.Required, Run(points, column, column).Required, 9);
    }

    [Fact]
    public void Axial_tension_lengthens_the_cut_bar_and_is_anchored_at_the_end_support()
    {
        // NBR 6118:2023, 17.2.2 e 18.3.2.4-b: com tração N, a face de baixo pede My + N·(h/2 − 0,1·d) no lugar de My (equilíbrio em torno das barras de cima,
        // z = 0,9·d), e o apoio extremo ancora (a_ℓ/d)·Vd + Nd. Viga de ThirdBarIsCut..., M = 60x − 10x², com N = 60 kN.
        const double n = 60;
        var d = 0.5 - 0.03 - 0.005 - 0.016 / 2;
        var arm = 0.25 - 0.1 * d;
        BeamDetailingResult Run(double pull) => BeamDetailing.Detail(L, 0.20, 0.50, 0.03, BeamDetailing.Envelope(
                [[.. Enumerable.Range(0, 241).Select(i => L * i / 240).Select(x => new Reacao.Codes.Design.SectionForces(x, pull, 0, Q * (L / 2 - x), 0, Q * x * (L - x) / 2, 0))]], arm: arm),
            new AdoptedBars(3, 0.016), null, new(0.005, 0.15), new ConcreteDesignParameters(30), new EndSupport(0.20, 0.20), new EndSupport(0.20, 0.20), fullBottom: false);
        double Cut(double pull) => Run(pull).Bars.Single(b => b.Role == "cortada").Start;
        var cap = 2 * Math.PI * 0.016 * 0.016 / 4 * 500_000 / 1.15 * 0.9 * d;
        double At(double pull) => (60 - Math.Sqrt(3600 - 40 * (cap - pull * arm))) / 20 - d - 10 * 0.016;
        Assert.Equal(At(n), Cut(n), 0.02);
        Assert.True(Cut(n) < Cut(0) - 0.05);

        // No meio do vão o que a tração acrescenta embaixo é N·(h/2 − 0,1·d), e em cima nada, com M = 90 kN·m; no apoio, sem momento, o mesmo nas duas faces.
        var points = BeamDetailing.Envelope([[new(0, n, 0, 60, 0, 0, 0), new(3, n, 0, 0, 0, 90, 0)]], arm: arm);
        Assert.Equal((n, n * arm, n * arm), (points[0].Pull, points[0].BottomPull, points[0].TopPull));
        Assert.Equal(n * arm, points[1].BottomPull, 9);
        Assert.Equal(0, points[1].TopPull, 9);

        // Ancoragem no apoio, com V = 60 kN e a_ℓ = d: 120 kN em vez de 60 em duas φ 16, quando a força manda.
        DetailingCheck Held(double pull) => Run(pull).Checks.Single(c => c.Id == "ANCORAGEM_APOIO");
        var full = 0.7 * Anchorage.Basic(0.016, new ConcreteDesignParameters(30)) / (2 * Math.PI * 0.016 * 0.016 / 4 * 500_000 / 1.15);
        Assert.Equal(Math.Max(full * (60 + n), Held(0).Required), Held(n).Required, 1e-6);
    }

    [Fact]
    public void Bars_pushed_to_the_second_layer_are_compared_with_their_own_depth()
    {
        // Viga de 50 cm, 4 φ 16: 1ª camada a 4,3 cm da face e duas barras que desceram à 2ª, a 8,7 cm. Σ As,i·d_i = 2·2,011·(45,7 + 41,3) = 349,8 cm³.
        Assert.Equal(349.8e-6, ConcreteMemberDesigner.Given([(0.016, 0.043), (0.016, 0.043), (0.016, 0.087), (0.016, 0.087)], 0.50), 1e-7);
    }

    [Fact]
    public void Bottom_anchorage_takes_more_bars_then_hairpins_and_then_fails()
    {
        // Pilar de 20 cm e 4 φ 8, duas no apoio: ancoram 1,01·0,166/0,187 = 0,89 cm² (0,7·ℓb = 0,187 m). Com V = 30 kN a biela
        // pede 30/43,48 = 0,69 cm² (18.3.2.4-b) e nada falta; com 60 kN, 1,38 cm², as quatro barras vão ao apoio (1,78 cm²), sem
        // grampo, como no detalhamento usual (Carvalho e Figueiredo Filho, Cálculo e detalhamento de estruturas usuais de concreto
        // armado, p. 237); com 110 kN, 2,53 cm², nem as quatro bastam: dois grampos por apoio; com 290 kN, 4,6 cm²,
        // três não chegam, porque têm menos braço que as barras de baixo, e as outras duas vão ao apoio com eles (só uma deixaria outra
        // sozinha para cortar, fora do canto do estribo); com 600 kN, nada resolve.
        BeamDetailingResult Run(double v, params double[]? list) => BeamDetailing.Detail(L, 0.20, 0.50, 0.03, Envelope().Select(p => p with { MPositive = p.MPositive * 0.4, V = v }).ToList(),
            new AdoptedBars(4, 0.008), null, new(0.005, 0.10), new ConcreteDesignParameters(30), new EndSupport(0.10, 0.10), new EndSupport(0.10, 0.10), pinDiameters: list is { Length: > 0 } ? list : null);
        (int Bars, int Pins, bool Ok) At(double v) => Run(v) is var r ? (r.Bars.Where(x => x.Bottom && x.HookStart).Sum(x => x.Quantity), r.Hairpins.Where(p => p.AtStart).Sum(p => p.Count),
            r.Checks.Single(c => c.Id == "ANCORAGEM_APOIO").Ok) : default;
        Assert.Equal((2, 0, true), At(30));
        Assert.Equal((4, 0, true), At(60));
        Assert.Equal((2, 2, true), At(110));
        Assert.Equal((4, 3, true), At(290));
        Assert.False(At(600).Ok);

        // Com a lista do critério, o grampo sai dela, mesmo com um a mais; onde nenhuma resolve, valem as outras bitolas.
        Assert.All(Run(110, 0.010).Hairpins, p => Assert.Equal((3, 0.010), (p.Count, p.Diameter)));
        Assert.All(Run(290, 0.008).Hairpins, p => Assert.Equal((3, 0.0125), (p.Count, p.Diameter)));
    }

    [Fact]
    public void Top_bars_at_an_end_column_bend_down_the_joint_to_complete_the_anchorage()
    {
        // Biengastada de 6 m com 20 kN/m: M = qL²/12 = 60 kN·m nos apoios (Martha, Análise de Estruturas, 2. ed., 2017,
        // cap. 8). Pilar de 25 cm centrado no nó: a barra de cima entra 0,25 − 0,03 − 0,0125 − D/2 reta até o começo da dobra (o arco
        // conta à parte). O gancho não basta e a perna entra na conta: a barra dobra tracionada no nó de pórtico, com
        // D = 15φ·σs/fyd ≥ 5φ no CA-50 (NBR 6118:2023, 18.2.2 e Tabela 9.1), e não com o pino do gancho.
        var envelope = Enumerable.Range(0, 25).Select(i => L * i / 24)
            .Select(x => (x, m: Q * x * (L - x) / 2 - Q * L * L / 12))
            .Select(p => new BeamEnvelopePoint(p.x, Math.Max(0, p.m), Math.Min(0, p.m), Math.Abs(Q * (L / 2 - p.x)))).ToList();
        var column = new EndSupport(0.125, 0.125);
        BeamDetailingResult Run(double h, int top, EndSupport at) => BeamDetailing.Detail(L, 0.20, h, 0.03, envelope, new AdoptedBars(3, 0.016),
            new AdoptedBars(top, 0.0125), new(0.005, 0.10), new ConcreteDesignParameters(30), at, at);

        // ℓb (9.4.2.4) com má aderência (barra a mais de 30 cm do fundo, 9.3.1): fbd = 2,25·0,7·fctd (9.3.2.1).
        var fctd = 0.7 * 0.3 * Math.Pow(30, 2.0 / 3) / 1.4 * 1000;
        var lb = 0.0125 / 4 * (500_000 / 1.15) / (2.25 * 0.7 * fctd);
        double Need(double h, int top)
        {
            var d = h - 0.03 - 0.005 - 0.0125 / 2;
            var asCalc = 60 / (0.9 * d * 500_000 / 1.15);
            return Math.Max(lb * asCalc / (top * Math.PI * 0.0125 * 0.0125 / 4), 0.3 * lb); // ℓb,nec, α = 1 (9.4.2.5)
        }

        var pin = 15 * 0.0125 * Need(0.50, 3) / lb;
        Assert.InRange(pin, 5 * 0.0125 + 0.05, 15 * 0.0125);
        var arc = Math.PI / 4 * (pin + 0.0125);

        var r = Run(0.50, 3, column);
        var reaching = r.Bars.Where(b => !b.Bottom && b.HookStart).ToList();
        Assert.Equal(3, reaching.Sum(b => b.Quantity));
        var leg = Need(0.50, 3) - (0.25 - 0.03 - 0.0125 - pin / 2) - arc;
        Assert.All(reaching, b => Assert.Equal(pin, b.Bend, 9));
        Assert.All(r.Checks.Where(c => c.Id == "DOBRA_NO_PORTICO"), c => Assert.True(c.Ok && Math.Abs(c.Required - pin) < 1e-9));
        Assert.Equal(2, r.Checks.Count(c => c.Id == "DOBRA_NO_PORTICO"));
        Assert.True(leg > 8 * 0.0125);
        Assert.All(reaching, b => Assert.Equal(leg, b.LegStart, 6));
        Assert.All(r.Bars.Where(b => !b.Bottom && b.HookEnd), b => Assert.Equal(leg, b.LegEnd, 6));
        var porta = reaching.First();
        Assert.Equal(porta.End - porta.Start + 2 * (arc + leg), porta.Length, 6);
        var check = r.Checks.First(c => c.Id == "ANCORAGEM_APOIO_SUPERIOR");
        Assert.Equal(Need(0.50, 3), check.Required, 6);
        Assert.True(check.Ok);

        // Viga de 40 cm num pilar de 15 cm com o nó na face de fora: a perna pedida passa da altura do nó (da barra de cima
        // até a de baixo) e a verificação aponta.
        var low = Run(0.40, 4, new EndSupport(0, 0.15)).Checks.First(c => c.Id == "ANCORAGEM_APOIO_SUPERIOR");
        Assert.Equal(Need(0.40, 4), low.Required, 6);
        Assert.False(low.Ok);

        // As mesmas barras em duas camadas (8 φ 12,5 em 20 cm, 4 por camada) dobram no mesmo plano a menos de duas vezes a distância mínima: o
        // pino dobra (18.2.2).
        var both = Run(0.35, 8, column);
        var arriving = both.Bars.Where(b => !b.Bottom && b.HookStart).Sum(b => b.Quantity);
        Assert.True(arriving > 4, $"{arriving}");
        var twice = both.Checks.First(c => c.Id == "DOBRA_NO_PORTICO").Required;
        Assert.InRange(twice, 2 * 5 * 0.0125, 2 * 15 * 0.0125);
        Assert.Equal(twice, both.Bars.First(b => !b.Bottom && b.HookStart).Bend, 9);

        // Pilar de 80 cm: o trecho reto passa de ℓb,nec do gancho, a barra ancora como gancho e o pino é o da Tabela 9.1.
        var wide = Run(0.50, 3, new EndSupport(0.40, 0.40));
        Assert.All(wide.Bars.Where(b => !b.Bottom), b => Assert.Equal(5 * 0.0125, b.Bend, 9));
        Assert.DoesNotContain(wide.Checks, c => c.Id == "DOBRA_NO_PORTICO");
        // Pilar de 10 cm: cabem 2·(0,10 − 0,03 − 0,0125) = 11,5 cm de pino, menos que os 15φ·σs/fyd pedidos.
        var thin = Run(0.50, 3, new EndSupport(0.05, 0.05)).Checks.First(c => c.Id == "DOBRA_NO_PORTICO");
        Assert.Equal(0.115, thin.Provided, 9);
        Assert.False(thin.Ok);
    }

    [Theory]
    // NBR 6118:2023, Tabela 9.2, CA-50 (o fio de 5 mm é CA-60, com o mesmo 3φt).
    [InlineData(0.005, 3)]
    [InlineData(0.010, 3)]
    [InlineData(0.0125, 5)]
    [InlineData(0.016, 5)]
    [InlineData(0.020, 8)]
    public void Stirrup_mandrel_follows_table_9_2(double phi, double times) => Assert.Equal(times * phi, BeamDetailing.StirrupMandrel(phi), 9);

    [Theory]
    // NBR 6118:2023, 18.2.2: 15φ no CA-50 e 18φ no CA-60 com a barra em fyd, na proporção da tensão abaixo dela e nunca menos que o do gancho (Tabela 9.1).
    [InlineData(0.016, 1.0, 15)]
    [InlineData(0.016, 0.6, 9)]
    [InlineData(0.016, 0.2, 5)]
    [InlineData(0.020, 0.4, 8)]
    [InlineData(0.005, 1.0, 18)]
    public void Bars_bent_in_a_frame_joint_follow_18_2_2(double phi, double stress, double times) => Assert.Equal(times * phi, BeamDetailing.FrameBend(phi, stress), 9);

    [Fact]
    public void ThirdBarIsCutWhereTheShiftedDiagramNoLongerNeedsIt()
    {
        var r = Detail(new AdoptedBars(3, 0.016));
        var d = 0.5 - 0.03 - 0.005 - 0.008;
        // |V| ≤ Vc = 0,6·fctd·bw·d ≈ 80 kN (17.4.2.2-b): a_ℓ = d (17.4.2.2-c).
        Assert.Equal(d, r.Shift, 9);
        Assert.True(r.Ok);

        // Duas barras chegam aos apoios (1/3 de 3, no mínimo 2; 18.3.2.4-c) com ganchos de 90° (8φ e pino de 5φ, Tabela 9.1).
        var support = r.Bars[0];
        Assert.Equal((2, true, true), (support.Quantity, support.HookStart, support.HookEnd));
        Assert.Equal(L - 0.076 + 2 * (Math.PI / 4 * 6 * 0.016 + 8 * 0.016), support.Length, 9);

        // A terceira é necessária onde M decalado > 2 barras: 60x − 10x² = 2·As1·fyd·0,9d.
        var cap = 2 * Math.PI * 0.016 * 0.016 / 4 * 500_000 / 1.15 * 0.9 * d;
        var x1 = (60 - Math.Sqrt(3600 - 40 * cap)) / 20;
        // Fbd = 2,25·fctd (CA-50, boa aderência); ℓb = φ/4·fyd/fbd; nunca chega à capacidade das três: ℓb a partir do meio.
        var lb = Anchorage.Basic(0.016, new ConcreteDesignParameters(30));
        var cut = r.Bars.Single(b => b.Role == "cortada");
        Assert.Equal(Math.Min(x1 - d - 10 * 0.016, L / 2 - lb), cut.Start, 0.02);
        Assert.Equal(L - cut.Start, cut.End, 0.02);
        Assert.False(cut.HookStart || cut.HookEnd);

        // Estribos: φ 5 c/ 15 (2,62 cm²/m) ≥ mínima 0,2·fctm/fywk·bw; smáx = 0,6d (V ≤ 0,67·VRd2); 40 estribos de 1,24 m (9.4.6.1).
        Assert.Equal(40, r.StirrupCount);
        Assert.Equal(2 * (0.135 + 0.435) + 0.10, r.StirrupLength, 9);
        Assert.Equal(0.6 * d, r.Checks.Single(c => c.Id == "ESPACAMENTO").Required, 9);
        Assert.Equal(4, r.Schedule(new(0.005, 0.15)).Count);
    }

    [Fact]
    public void ShortSteelOrWideStirrupsFail()
    {
        var r = Detail(new AdoptedBars(2, 0.0125), new AdoptedStirrups(0.005, 0.30));
        Assert.False(r.Checks.Single(c => c.Id == "AS_INFERIOR").Ok);
        Assert.False(r.Checks.Single(c => c.Id == "ESPACAMENTO").Ok);
        Assert.False(r.Ok);
    }
}

/// <summary>Fachada do detalhamento: escolhe as armaduras pela envoltória e respeita a biblioteca de bitolas do critério.</summary>
public class ConcreteBeamDetailTests
{
    private sealed class Forces(Reacao.Codes.Design.SectionForces[] stations) : Reacao.Codes.Design.IDesignForces
    {
        public IReadOnlyList<Reacao.Codes.Design.DesignCombination> Combinations { get; } = [new("ELU", true)];
        public IReadOnlyList<Reacao.Codes.Design.SectionForces> Stations(int memberId, string combination) => stations;
    }

    private static (Reacao.Core.Model.StructuralModel Model, Forces Forces) Beam(Dictionary<string, string>? options = null,
        Reacao.Core.Model.SectionPlacement? placement = null)
    {
        var m = new Reacao.Core.Model.StructuralModel();
        m.AddNode(1, 0, 0, 0);
        m.AddNode(2, 6, 0, 0);
        if (options is not null)
            m.SetDesignCriterion(new Reacao.Core.Model.DesignCriterion("Concreto, viga", Reacao.Core.Model.MaterialKind.CastInPlaceConcrete,
                new Reacao.Core.Model.MemberDesign { Role = Reacao.Core.Model.MemberRole.Beam }) { Options = options });
        m.AddMember(new Reacao.Core.Model.Member(1, m.GetNode(1), m.GetNode(2),
            Reacao.Catalogs.CoreAdapters.ToCoreSection(new Reacao.Catalogs.Sections.RectangleSection(0.20, 0.50)),
            Reacao.Catalogs.CoreAdapters.ToCoreMaterial(Reacao.Catalogs.Materials.Concrete.FromFck(30)))
        {
            Design = new Reacao.Core.Model.MemberDesign { Role = Reacao.Core.Model.MemberRole.Beam },
            Criterion = options is null ? null : new Reacao.Core.Model.CriterionLink("Concreto, viga"),
            Placement = placement,
        });
        // q = 20 kN/m de cálculo em 6 m: M = 10x(6 − x), V = 20(3 − x) (My positivo traciona embaixo).
        var stations = Enumerable.Range(0, 13).Select(i => 0.5 * i).Select(x => new Reacao.Codes.Design.SectionForces(x, 0, 0, 20 * (3 - x), 0, 10 * x * (6 - x), 0)).ToArray();
        return (m, new Forces(stations));
    }

    [Fact]
    public void ChoosesBarsAndStirrupsThatPass()
    {
        var (model, forces) = Beam();
        var r = ConcreteMemberDesigner.DetailBeam(model, 1, forces)!;
        Assert.True(r.Result.Ok, string.Join("; ", r.Result.Checks.Where(c => !c.Ok).Select(c => c.Id)));
        Assert.Null(r.Top);
        Assert.Equal(0.03, r.Cover, 9);
        Assert.Equal(90, r.Envelope.Max(p => p.MPositive), 9);
        Assert.True(r.Stirrups.Spacing <= 0.6 * (0.5 - 0.03 - 0.005 - 0.01) + 1e-9);
    }

    [Fact]
    public void EditedBarsAndTheBarLibraryAreUsed()
    {
        var (model, forces) = Beam(new() { [ConcreteCriteriaKeys.BarDiameters] = "20" });
        Assert.Equal(0.020, ConcreteMemberDesigner.DetailBeam(model, 1, forces)!.Bottom.Diameter, 9);
        var edited = ConcreteMemberDesigner.DetailBeam(model, 1, forces, bottom: new AdoptedBars(2, 0.010))!;
        Assert.Equal(new AdoptedBars(2, 0.010), edited.Bottom);
        Assert.False(edited.Result.Checks.Single(c => c.Id == "AS_INFERIOR").Ok);
    }

    [Fact]
    public void ModelQuantitiesUseSavedReinforcement()
    {
        // Viga 20 × 50 × 6 m: volume 0,6 m³; fôrma de fundo e lados (0,2 + 2·0,5)·6 = 7,2 m².
        var (model, forces) = Beam();
        var auto = ConcreteMemberDesigner.Quantities(model, forces);
        var row = Assert.Single(auto.Members);
        Assert.Equal(0.6, row.Volume, 9);
        Assert.Equal(7.2, row.Formwork, 9);
        // A lista de ferros sai das mesmas barras que vão para o Revit: comprimento e massa totais iguais aos da geometria.
        var rebars = ConcreteMemberDesigner.BeamRebars(model, 1, forces)!;
        var length = rebars.Bars.Sum(b => Math.Max(1, b.Count) * ConcreteMemberDesigner.BarLength(b));
        var mass = rebars.Bars.Sum(b => Math.Max(1, b.Count) * ConcreteMemberDesigner.BarLength(b) * Math.PI * b.Diameter * b.Diameter / 4 * 7850);
        Assert.Equal(length, row.Marks.Sum(m => m.TotalLength), 2);
        Assert.Equal(mass, auto.SteelMass, 1);
        Assert.Equal(rebars.Bars.Sum(b => Math.Max(1, b.Count)), row.Marks.Sum(m => m.Quantity));
        Assert.Equal(auto.SteelMass / 0.6, auto.Rate, 9);

        // Armadura gravada no arquivo (formato 26) entra no lugar da automática.
        model.Reinforcements = [new Reacao.Core.Model.MemberReinforcement(1) { Bottom = new Reacao.Core.Model.BarSet(4, 0.016) }];
        var saved = ConcreteMemberDesigner.Quantities(model, forces);
        Assert.Contains(saved.Summary, l => Math.Abs(l.Diameter - 0.016) < 1e-9);
    }

    [Fact]
    public void Stirrups_denser_than_the_shear_needs_keep_their_count_inside_the_beam()
    {
        // Detalhe com estribos mais juntos do que o cortante pede em toda a viga (no prédio de Paiva, pelo d menor das
        // vigas cruzadas): nenhuma faixa pede o passo da ponta, e a viga fica com o passo e a contagem do detalhamento.
        // Antes saía uma faixa só com o passo do meio e a contagem da ponta: 15 c/21 em 2,78 m, o último 16 cm além do nó.
        var (model, forces) = Beam();
        var detail = ConcreteMemberDesigner.DetailBeam(model, 1, forces, stirrups: new AdoptedStirrups(0.005, 0.07))!;
        Assert.Equal([(0.0, 6.0, 0.07)], ConcreteMemberDesigner.StirrupBands(detail, 6, new ConcreteDesignParameters(30)));
    }

    [Fact]
    public void Ribbed_slab_steel_enters_the_quantities()
    {
        // Nervurada com a nervura calculada: o quantitativo leva as barras de RibbedRebars (as mesmas do Revit); sem a
        // armadura dela, a laje fica sem barras (fora do total, como antes).
        var (model, forces) = Beam();
        var c30 = Reacao.Catalogs.CoreAdapters.ToCoreMaterial(Reacao.Catalogs.Materials.Concrete.FromFck(30));
        Reacao.Core.Model.Vector3 V(double x, double y) => new(x, y, 3);
        model.SetPlate(new Reacao.Core.Model.Plate(1, [V(0, 0), V(4, 0), V(4, 5), V(0, 5)], 0.30, c30, 0.5)
        {
            System = new Reacao.Core.Model.SlabSystem(Reacao.Core.Model.SlabType.Ribbed) { Direction = new(1, 0, 0), RibSpacing = 0.5, RibWidth = 0.1, TotalHeight = 0.3, Topping = 0.05 },
        });
        Assert.Empty(Assert.Single(ConcreteMemberDesigner.Quantities(model, forces).Slabs).Marks);
        var q = ConcreteMemberDesigner.Quantities(model, forces, ribbedSteel: new Dictionary<int, RibSteelNeed> { [1] = new(1.2e-4, 0) });
        var expected = ConcreteMemberDesigner.ScheduleOf(ConcreteMemberDesigner.RibbedRebars(model, 1, 1.2e-4, 0)!);
        Assert.NotEmpty(expected);
        Assert.Equal(expected, Assert.Single(q.Slabs).Marks);
    }

    [Fact]
    public void ModelQuantitiesIncludeSlabsAndFoundations()
    {
        var (model, forces) = Beam();
        var c30 = Reacao.Catalogs.CoreAdapters.ToCoreMaterial(Reacao.Catalogs.Materials.Concrete.FromFck(30));
        Reacao.Core.Model.Vector3 V(double x, double y) => new(x, y, 3);
        // Laje 4 × 5 com abertura 1 × 1 e 12 cm: (20 − 1)·0,12 = 2,28 m³ e 19 m² de fôrma.
        model.SetPlate(new Reacao.Core.Model.Plate(1, [V(0, 0), V(4, 0), V(4, 5), V(0, 5)], 0.12, c30, 0.5)
            { Openings = [[V(1, 1), V(2, 1), V(2, 2), V(1, 2)]] });
        // Sapata 2 × 1,5 × 0,5 com cobrimento 5 cm: 1,5 m³, fôrma 2·(2 + 1,5)·0,5 = 3,5 m²;
        // 10 φ 12,5 em "a" e 8 φ 12,5 em "b", como vão para o Revit: face a face menos cobrimentos e φ, mais dois ganchos
        // de 90° de perna D/2 + φ/2 + 8φ (D = 5φ, Tabela 9.1).
        model.Foundations = [new Reacao.Core.Model.Foundation(1, Reacao.Core.Model.FoundationKind.Footing, [new(1, 0.2, 0.2)], 2, 1.5, 0.5, 0.05, 30_000)
            { Bars = [new("a", 0.0125, 10), new("b", 0.0125, 8)] }];

        var q = ConcreteMemberDesigner.Quantities(model, forces);
        var slab = Assert.Single(q.Slabs);
        Assert.Equal(2.28, slab.Volume, 9);
        Assert.Equal(19, slab.Formwork, 9);
        var footing = Assert.Single(q.Foundations);
        Assert.Equal(1.5, footing.Volume, 9);
        Assert.Equal(3.5, footing.Formwork, 9);
        var leg = 2.5 * 0.0125 + 0.0125 / 2 + 8 * 0.0125;
        Assert.Equal([Math.Round(1.9 - 0.0125 + 2 * leg, 3), Math.Round(1.4 - 0.0125 + 2 * leg, 3)], footing.Marks.Select(m => m.Length));
        Assert.Equal([10, 8], footing.Marks.Select(m => m.Quantity));
        Assert.Equal(0.6 + 2.28 + 1.5, q.Volume, 9);
        Assert.Equal(q.Members[0].SteelMass + footing.SteelMass + slab.SteelMass, q.SteelMass, 9);

        // Taxa por tipo de peça, kg/m³, com aviso fora da faixa usual (indicativa).
        var beams = q.Rates.Single(r => r.Kind == "Vigas");
        Assert.Equal(q.Members[0].SteelMass / 0.6, beams.Rate, 9);
        var feet = q.Rates.Single(r => r.Kind == "Fundações");
        Assert.Equal(footing.SteelMass / 1.5, feet.Rate, 9);
        Assert.Equal(feet.Rate < 25 || feet.Rate > 100, feet.Unusual);
        var strict = q with { Ranges = new Dictionary<string, (double, double)> { ["Vigas"] = (0, 1) } };
        Assert.True(strict.Rates.Single(r => r.Kind == "Vigas").Unusual);

        // Laje sem armadura gravada: sem barras, a não ser que venha a armadura exigida (a malha automática da tela).
        Assert.Empty(slab.Marks);
        var need = (1.5e-4, 1.5e-4, 0.0, 0.0);
        var auto = Assert.Single(ConcreteMemberDesigner.Quantities(model, forces, slabSteel: new Dictionary<int, (double, double, double, double)> { [1] = need }).Slabs);
        Assert.Equal(ConcreteMemberDesigner.ScheduleOf(ConcreteMemberDesigner.SlabRebars(model, 1, need)!).Sum(m => m.Mass), auto.SteelMass, 9);
        Assert.True(auto.SteelMass > 0);
    }

    [Fact]
    public void BeamRebarsFollowTheDetailingInGlobalCoordinates()
    {
        // Geometria para o Revit: uma polilinha por barra, na face de baixo a c + φt + φ/2 da face (seção 20 × 50 centrada
        // no eixo, em z = 0), gancho de 90° como perna de D/2 + φ/2 + 8φ (Tabela 9.1, 9.4.2.3) e estribos (b − 2c − φt) ×
        // (h − 2c − φt) repetidos ao longo de x.
        var (model, forces) = Beam();
        var detail = ConcreteMemberDesigner.DetailBeam(model, 1, forces)!;
        var r = ConcreteMemberDesigner.BeamRebars(model, 1, forces)!;
        var bars = r.Bars.Where(b => b.Kind == Reacao.Codes.Concrete.RebarKind.Longitudinal).ToList();
        Assert.Equal(detail.Result.Bars.Sum(b => b.Quantity), bars.Count);
        var t = detail.Stirrups.Diameter;
        foreach (var bar in bars)
        {
            var source = detail.Result.Bars.First(b => b.Mark == bar.Mark);
            var straight = bar.Points.Skip(source.HookStart ? 1 : 0).Take(2).ToList();
            Assert.Equal(source.End - source.Start, (straight[1] - straight[0]).Length, 9);
            // Camada 1 junto à face; a 2 uma barra e um espaçamento livre (18.3.2.2) acima.
            if (source.Bottom)
                Assert.Equal(-0.25 + r.Cover + t + bar.Diameter / 2 + (bar.Layer - 1) * (bar.Diameter + Math.Max(Math.Max(0.020, bar.Diameter), 1.2 * 0.019)),
                    straight[0].Z, 9);
            if (source.HookStart)
                Assert.Equal(BeamDetailing.MandrelDiameter(bar.Diameter) / 2 + bar.Diameter / 2 + 8 * bar.Diameter,
                    (bar.Points[1] - bar.Points[0]).Length, 9);
        }

        // Seção olhando todas as marcas (pedido do Revit): duas barras que se sobrepõem no comprimento nunca ocupam a mesma
        // posição. Aqui 2 N1 + N2 + N3 de φ 12,5 embaixo, e na largura de 20 cm cabem 4 por camada (cobrimento 3 cm,
        // estribo 5 mm, espaçamento livre 1,2·19 mm = 2,28 cm: 4·1,25 + 3·2,28 = 11,8 ≤ 13 cm).
        foreach (var (p, q) in bars.SelectMany((p, i) => bars.Skip(i + 1).Select(q => (p, q))))
        {
            var (pa, pb, qa, qb) = (p.Points.Min(x => x.X), p.Points.Max(x => x.X), q.Points.Min(x => x.X), q.Points.Max(x => x.X));
            if (pa < qb && qa < pb)
                Assert.NotEqual(Seat(p), Seat(q));
        }
        Assert.All(bars, b => Assert.Equal(1, b.Layer));

        var s = r.Bars.Single(b => b.Kind == Reacao.Codes.Concrete.RebarKind.Stirrup);
        var sides = Enumerable.Range(0, 4).Select(i => (s.Points[(i + 1) % 4] - s.Points[i]).Length).Order().ToList();
        Assert.Equal(0.20 - 2 * r.Cover - t, sides[0], 9);
        Assert.Equal(0.50 - 2 * r.Cover - t, sides[3], 9);
        Assert.Equal((detail.Result.StirrupCount, detail.Stirrups.Spacing, 1.0), (s.Count, s.Spacing, s.Direction.X));
    }

    // Posição da barra na seção (y, z): o trecho reto tem dois pontos na mesma cota; os ganchos saem dela.
    private static (double Y, double Z) Seat(Reacao.Codes.Concrete.RebarPlacement b) =>
        (Math.Round(b.Points[0].Y, 6), b.Points.GroupBy(p => Math.Round(p.Z, 6)).First(g => g.Count() >= 2).Key);

    [Fact]
    public void BeamBarsThatDoNotFitGoToTheSecondLayerWithoutSharingAPlace()
    {
        // 6 φ 16 embaixo em 20 cm: cabem 3 por camada (3·1,6 + 2·2,28 = 9,4 ≤ 13 cm; 4 dariam 13,2 cm). No meio do vão as
        // seis estão juntas: três na camada 1, junto à face, e três na 2, um φ e uma folga acima; nunca duas no mesmo lugar.
        var (model, forces) = Beam();
        model.Reinforcements = [new Reacao.Core.Model.MemberReinforcement(1) { Bottom = new Reacao.Core.Model.BarSet(6, 0.016) }];
        var r = ConcreteMemberDesigner.BeamRebars(model, 1, forces)!;
        var bottom = r.Bars.Where(b => b.Kind == Reacao.Codes.Concrete.RebarKind.Longitudinal && b.Diameter == 0.016).ToList();
        var middle = bottom.Where(b => b.Points.Min(p => p.X) < 3 && b.Points.Max(p => p.X) > 3).ToList();
        Assert.Equal(6, middle.Count);
        Assert.Equal([3, 3], middle.GroupBy(b => b.Layer).OrderBy(g => g.Key).Select(g => g.Count()));
        Assert.Equal(6, middle.Select(Seat).Distinct().Count());
        var z1 = Seat(middle.First(b => b.Layer == 1)).Z;
        Assert.Equal(0.016 + 0.0228, Seat(middle.First(b => b.Layer == 2)).Z - z1, 9);
    }

    [Fact]
    public void BeamRebarsFollowTheInsertionPoint()
    {
        // Viga alinhada pelo topo (ponto 8) com o nó em z = 0: o concreto vai de −0,50 a 0, e as barras de baixo ficam
        // 0,25 m abaixo de onde ficariam com a seção centrada.
        var (centered, forces) = Beam();
        var (top, _) = Beam(placement: new Reacao.Core.Model.SectionPlacement { Point = Reacao.Core.Model.InsertionPoint.TopCenter });
        var a = ConcreteMemberDesigner.BeamRebars(centered, 1, forces)!;
        var b = ConcreteMemberDesigner.BeamRebars(top, 1, forces)!;
        Assert.All(b.Bars.SelectMany(x => x.Points), p => Assert.InRange(p.Z, -0.50, 0));
        Assert.Equal(a.Bars[0].Points[^1].Z - 0.25, b.Bars[0].Points[^1].Z, 9);
    }

    [Fact]
    public void BeamRebarsSplitTheStirrupsInBandsByTheShear()
    {
        // Mesma viga com 3 vezes a carga (V = 60(3 − x)): o meio pede menos estribo que as pontas. Cada faixa atende o
        // maior cortante dela pelo modelo I (17.4.2.2) e as faixas cobrem a viga inteira.
        var (model, _) = Beam();
        var forces = new Forces(Enumerable.Range(0, 13).Select(i => 0.5 * i)
            .Select(x => new Reacao.Codes.Design.SectionForces(x, 0, 0, 60 * (3 - x), 0, 30 * x * (6 - x), 0)).ToArray());
        var detail = ConcreteMemberDesigner.DetailBeam(model, 1, forces)!;
        var bands = ConcreteMemberDesigner.StirrupBands(detail, 6, new ConcreteDesignParameters(30));
        Assert.Equal(3, bands.Count);
        Assert.Equal((0.0, 6.0), (bands[0].From, bands[^1].To));
        Assert.Equal(bands[0].To, bands[1].From, 12);
        Assert.Equal(detail.Stirrups.Spacing, bands[0].Spacing, 12);
        Assert.True(bands[1].Spacing > bands[0].Spacing);
        var t = detail.Stirrups.Diameter;
        var d = 0.50 - detail.Cover - t - 0.01;
        foreach (var (from, to, s) in bands)
        {
            var v = detail.Envelope.Where(p => p.X >= from - 1e-9 && p.X <= to + 1e-9).Max(p => Math.Abs(p.V));
            var need = Reacao.Codes.Concrete.Beams.BeamShear.ModelI(0.20, d, v, new ConcreteDesignParameters(30)).AswPerS;
            Assert.True(2 * Math.PI * t * t / 4 / s >= need - 1e-9, $"{from}-{to} s={s}");
        }

        var stirrups = ConcreteMemberDesigner.BeamRebars(model, 1, forces)!.Bars.Where(b => b.Kind == Reacao.Codes.Concrete.RebarKind.Stirrup).ToList();
        Assert.Equal(bands.Select(b => b.Spacing), stirrups.Select(b => b.Spacing));
        Assert.All(stirrups, b => Assert.Equal(stirrups[0].Mark, b.Mark));
    }

    private sealed class SpanForces(Func<int, double, (double V, double M)> at, Func<int, double>? span = null) : Reacao.Codes.Design.IDesignForces
    {
        public IReadOnlyList<Reacao.Codes.Design.DesignCombination> Combinations { get; } = [new("ELU", true)];
        public IReadOnlyList<Reacao.Codes.Design.SectionForces> Stations(int memberId, string combination) =>
            [.. Enumerable.Range(0, 25).Select(i => (span?.Invoke(memberId) ?? 6) / 24 * i).Select(x => at(memberId, x) is var (v, mo) ? new Reacao.Codes.Design.SectionForces(x, 0, 0, v, Twist, mo, 0) : null!)];

        public double Twist { get; init; }
    }

    [Fact]
    public void InnerSupportNegativeSteelIsOneBarThroughBothSpans()
    {
        // Viga contínua de dois vãos de 6 m, 20 × 50, q = 20 kN/m de cálculo: R = 3qL/8 = 45 kN, M(x) = 45x − 10x² no
        // vão 1 e o espelho no vão 2; −90 kN·m no apoio (Martha, Análise de Estruturas, 2. ed., 2017, viga contínua).
        // Pedido do Revit (referência do Eberick): a negativa do apoio é uma barra só, do vão 1 até onde a do vão 2 iria.
        var m = new Reacao.Core.Model.StructuralModel();
        m.AddNode(1, 0, 0, 0);
        m.AddNode(2, 6, 0, 0);
        m.AddNode(3, 12, 0, 0);
        Reacao.Core.Model.Member Span(int id, int a, int b) => new(id, m.GetNode(a), m.GetNode(b),
            Reacao.Catalogs.CoreAdapters.ToCoreSection(new Reacao.Catalogs.Sections.RectangleSection(0.20, 0.50)),
            Reacao.Catalogs.CoreAdapters.ToCoreMaterial(Reacao.Catalogs.Materials.Concrete.FromFck(30)))
        { Design = new Reacao.Core.Model.MemberDesign { Role = Reacao.Core.Model.MemberRole.Beam } };
        m.AddMember(Span(1, 1, 2));
        m.AddMember(Span(2, 2, 3));
        var forces = new SpanForces((id, x) => id == 1 ? (45 - 20 * x, 45 * x - 10 * x * x) : (75 - 20 * x, 45 * (6 - x) - 10 * (6 - x) * (6 - x)));
        var top1 = ConcreteMemberDesigner.BeamRebars(m, 1, forces)!.Bars.Where(b => b.Kind == Reacao.Codes.Concrete.RebarKind.Longitudinal && Seat(b).Z > 0).ToList();
        var top2 = ConcreteMemberDesigner.BeamRebars(m, 2, forces)!.Bars.Where(b => b.Kind == Reacao.Codes.Concrete.RebarKind.Longitudinal && Seat(b).Z > 0).ToList();
        var detail1 = ConcreteMemberDesigner.DetailBeam(m, 1, forces)!;
        var detail2 = ConcreteMemberDesigner.DetailBeam(m, 2, forces)!;

        // Sobre o apoio, só as barras de cima que o vão 1 leva até ele (nada dobrado pelo vão 2).
        static bool Crosses(Reacao.Codes.Concrete.RebarPlacement b, double x) => b.Points.Min(p => p.X) < x - 1e-9 && b.Points.Max(p => p.X) > x + 1e-9;
        var atSupport = top1.Concat(top2).Count(b => Crosses(b, 6));
        Assert.Equal(detail1.Result.Bars.Where(b => !b.Bottom && b.HookEnd).Sum(b => b.Quantity), atSupport);
        Assert.DoesNotContain(top2, b => Crosses(b, 6));
        // A do vão 1 vai até a ponta da barra de cima do vão 2 que ela substitui, com o gancho dela se houver.
        var far = detail2.Result.Bars.Where(b => !b.Bottom && b.HookStart).Max(b => b.End);
        Assert.Contains(top1, b => Math.Abs(b.Points.Max(p => p.X) - (6 + far)) < 1e-9);
        // Nenhuma barra de cima dos dois vãos no mesmo lugar onde se sobrepõem.
        foreach (var p in top1)
            foreach (var q in top2.Where(q => q.Points.Min(x => x.X) < p.Points.Max(x => x.X) - 1e-9 && p.Points.Min(x => x.X) < q.Points.Max(x => x.X) - 1e-9))
                Assert.NotEqual(Seat(p), Seat(q));
    }

    [Fact]
    public void ShortSpansInARowKeepTheClearSpacingInTheLapsAndPastTheColumnBars()
    {
        // Balanço de 1,40 m e vãos de 1,80, 2,90 e 3,30 m, 20 × 60, sobre pilares 50 × 20 com 8 φ 12,5: as negativas de cada viga
        // passam por cima das vizinhas, e emendadas não cabem na largura. NBR 6118:2023, 18.3.2.2: folga livre de
        // máx(20 mm, φ, 1,2 dmáx) na largura, também nas emendas; barra comercial de 12 m.
        var m = new Reacao.Core.Model.StructuralModel();
        var concrete = Reacao.Catalogs.CoreAdapters.ToCoreMaterial(Reacao.Catalogs.Materials.Concrete.FromFck(30));
        Reacao.Core.Model.Section Rect(double b, double h) => Reacao.Catalogs.CoreAdapters.ToCoreSection(new Reacao.Catalogs.Sections.RectangleSection(b, h));
        double[] xs = [-1.4, 0, 1.8, 4.7, 8.0];
        for (var i = 0; i < xs.Length; i++)
            m.AddNode(i + 1, xs[i], 0, 0);
        for (var i = 1; i < xs.Length; i++)
        {
            m.AddMember(new(i, m.GetNode(i), m.GetNode(i + 1), Rect(0.20, 0.60), concrete) { Design = new() { Role = Reacao.Core.Model.MemberRole.Beam } });
            m.AddNode(10 + i, xs[i], 0, -3);
            m.AddMember(new(10 + i, m.GetNode(10 + i), m.GetNode(i + 1), Rect(0.50, 0.20), concrete) { Design = new() { Role = Reacao.Core.Model.MemberRole.Column } });
        }

        (int Count, double Phi)[] top = [(2, 0.0125), (3, 0.016), (3, 0.016), (4, 0.0125)];
        m.Reinforcements =
        [
            .. top.Select((t, i) => new Reacao.Core.Model.MemberReinforcement(i + 1) { Top = new Reacao.Core.Model.BarSet(t.Count, t.Phi) }),
            .. Enumerable.Range(11, 4).Select(i => new Reacao.Core.Model.MemberReinforcement(i) { Longitudinal = new Reacao.Core.Model.BarSet(8, 0.0125) }),
        ];
        // −60 kN·m nos pilares e zero na ponta do balanço, com 30 no meio dos vãos.
        var forces = new SpanForces((id, x) => id switch
        {
            1 => (-60 / 1.4, -60 * x / 1.4),
            > 1 and < 5 when xs[id] - xs[id - 1] is var l => (360 / l * (1 - 2 * x / l), -60 + 360 * x / l * (1 - x / l)),
            _ => (0, 0),
        }, id => id < 5 ? xs[id] - xs[id - 1] : 3);

        Assert.Empty(ConcreteMemberDesigner.SpacingIssues(m, forces).Select(i => i.Message));
        static bool Long(Reacao.Codes.Concrete.RebarPlacement b) => b.Kind == Reacao.Codes.Concrete.RebarKind.Longitudinal;
        var beams = Enumerable.Range(1, 4).SelectMany(id => ConcreteMemberDesigner.BeamRebars(m, id, forces)!.Bars.Where(Long)).ToList();
        var columns = Enumerable.Range(11, 4).SelectMany(id => ConcreteMemberDesigner.ColumnRebars(m, id, forces)!.Bars.Where(Long)).ToList();
        foreach (var b in beams)
        {
            // O trecho deitado da barra contra o trecho em pé das do pilar: nenhuma ocupa o lugar da outra.
            var (p0, p1) = b.Points.Zip(b.Points.Skip(1)).First(s => Math.Abs(s.First.X - s.Second.X) > 0.1);
            var (x0, x1) = (Math.Min(p0.X, p1.X), Math.Max(p0.X, p1.X));
            Assert.True(b.Points.Zip(b.Points.Skip(1)).Sum(p => (p.Second - p.First).Length) <= 12 + 1e-9);
            foreach (var c in columns)
                foreach (var (p, q) in c.Points.Zip(c.Points.Skip(1)).Where(s => Math.Abs(s.First.X - s.Second.X) < 1e-6 && Math.Abs(s.First.Y - s.Second.Y) < 1e-6))
                    if (p.X > x0 && p.X < x1 && Math.Min(p.Z, q.Z) < p0.Z && Math.Max(p.Z, q.Z) > p0.Z)
                        Assert.True(Math.Abs(p.Y - p0.Y) >= (b.Diameter + c.Diameter) / 2 - 1e-3, $"{b.Mark} em y = {p0.Y} sobre a barra do pilar em {p.Y}");
        }

        // Sobre cada pilar continua a área da viga mais armada das duas: a barra única não some com nenhuma.
        for (var i = 1; i < 4; i++)
        {
            var need = Math.Max(top[i - 1].Count * top[i - 1].Phi * top[i - 1].Phi, top[i].Count * top[i].Phi * top[i].Phi);
            Assert.True(beams.Where(b => b.Points.Max(p => p.Z) > 0.2 && b.Points.Min(p => p.X) < xs[i] && b.Points.Max(p => p.X) > xs[i]).Sum(b => b.Diameter * b.Diameter) >= need - 1e-9);
        }
    }

    [Fact]
    public void ColumnBarLappedWithTheUpperOneStaysOutOfTheBeamBand()
    {
        // O pilar 45 × 45 de 8 barras do teste abaixo, com outro igual em cima e a viga 20 × 50 no nó. A barra do meio da face
        // sai da faixa da viga (0,07125 m do eixo) nos dois lances; a do lance de baixo se dobra para encostar na de cima
        // perpendicular à face, sem andar ao longo dela: na diagonal para o centro ela voltava para a faixa no nó.
        var m = new Reacao.Core.Model.StructuralModel();
        var concrete = Reacao.Catalogs.CoreAdapters.ToCoreMaterial(Reacao.Catalogs.Materials.Concrete.FromFck(30));
        Reacao.Core.Model.Section Rect(double b, double h) => Reacao.Catalogs.CoreAdapters.ToCoreSection(new Reacao.Catalogs.Sections.RectangleSection(b, h));
        m.AddNode(1, 0, 0, 0);
        m.AddNode(2, 6, 0, 0);
        m.AddNode(3, 0, 0, -3);
        m.AddNode(4, 0, 0, 3);
        m.AddMember(new(1, m.GetNode(1), m.GetNode(2), Rect(0.20, 0.50), concrete) { Design = new() { Role = Reacao.Core.Model.MemberRole.Beam } });
        m.AddMember(new(2, m.GetNode(3), m.GetNode(1), Rect(0.45, 0.45), concrete) { Design = new() { Role = Reacao.Core.Model.MemberRole.Column } });
        m.AddMember(new(3, m.GetNode(1), m.GetNode(4), Rect(0.45, 0.45), concrete) { Design = new() { Role = Reacao.Core.Model.MemberRole.Column } });
        m.Reinforcements =
        [
            new Reacao.Core.Model.MemberReinforcement(1) { Bottom = new Reacao.Core.Model.BarSet(3, 0.016) },
            new Reacao.Core.Model.MemberReinforcement(2) { Longitudinal = new Reacao.Core.Model.BarSet(8, 0.0125) },
            new Reacao.Core.Model.MemberReinforcement(3) { Longitudinal = new Reacao.Core.Model.BarSet(8, 0.0125) },
        ];
        var forces = new SpanForces((id, x) => id == 1 ? (20 * (3 - x), 20 * x * (6 - x) / 2) : (0, 0));
        var lower = ConcreteMemberDesigner.ColumnRebars(m, 2, forces)!.Bars.Where(b => b.Mark == "N1").ToList();
        Assert.Contains(lower, b => b.Points.Count == 4); // dobra para o traspasse
        Assert.All(lower.SelectMany(b => b.Points), p => Assert.True(Math.Abs(p.Y) >= 0.07125 - 1e-6, $"barra do pilar em {p.Y} (z {p.Z})"));
    }

    [Fact]
    public void NarrowBeamBetweenColumnsKeepsTheClearSpacing()
    {
        // Viga 12 × 40 de 2,78 m com 2 φ 10 em cima e 2 φ 8 embaixo, entre pilares 20 × 50 com 8 φ 25 que seguem para cima
        // (−22 kN·m nos apoios e +6 no meio: a ancoragem de cima só deixa recuar 1 cm). Os ganchos de cima e de baixo dividem os 5 cm entre os estribos e as barras do
        // meio dos pilares ficam ao lado: só cabe com a barra do pilar à folga da faixa da viga e o gancho de baixo recuado.
        // NBR 6118:2023, 18.3.2.2: máx(20 mm, φ, 1,2 dmáx).
        var m = new Reacao.Core.Model.StructuralModel();
        var concrete = Reacao.Catalogs.CoreAdapters.ToCoreMaterial(Reacao.Catalogs.Materials.Concrete.FromFck(30));
        Reacao.Core.Model.Section Rect(double b, double h) => Reacao.Catalogs.CoreAdapters.ToCoreSection(new Reacao.Catalogs.Sections.RectangleSection(b, h));
        const double span = 2.78;
        for (var i = 0; i < 2; i++)
            for (var level = 0; level < 3; level++)
                m.AddNode(1 + 3 * i + level, 0, span * i, 3 * level);
        m.AddMember(new(1, m.GetNode(2), m.GetNode(5), Rect(0.12, 0.40), concrete) { Design = new() { Role = Reacao.Core.Model.MemberRole.Beam } });
        foreach (var (id, foot) in new[] { (2, 1), (3, 2), (4, 4), (5, 5) })
            m.AddMember(new(id, m.GetNode(foot), m.GetNode(foot + 1), Rect(0.20, 0.50), concrete) { Design = new() { Role = Reacao.Core.Model.MemberRole.Column } });
        m.Reinforcements =
        [
            new Reacao.Core.Model.MemberReinforcement(1) { Bottom = new Reacao.Core.Model.BarSet(2, 0.008), Top = new Reacao.Core.Model.BarSet(2, 0.010) },
            .. Enumerable.Range(2, 4).Select(i => new Reacao.Core.Model.MemberReinforcement(i) { Longitudinal = new Reacao.Core.Model.BarSet(8, 0.025) }),
        ];
        var forces = new SpanForces((id, x) => id == 1 ? (112 / span * (1 - 2 * x / span), -22 + 112 * x / span * (1 - x / span)) : (0, 0), id => id == 1 ? span : 3);
        Assert.Empty(ConcreteMemberDesigner.SpacingIssues(m, forces).Select(i => i.Message));
    }

    [Theory]
    [InlineData(0)]
    [InlineData(20)]
    public void AutomaticBeamBarsCarryTheTorsion(double twist)
    {
        // Viga 20 × 60 de 6 m, C30, V = 80 kN, M = +60 e −80 kN·m, com 20 kN·m de torção constante: estribo de um ramo =
        // Asw/s/2 + A90/s (17.7.2.3), Asl repartida em ue somada à flexão nas faces (17.7.1.2) e nas laterais (18.3.4, a até
        // 35 cm), como em Bastos, Torção em Vigas de Concreto Armado, UNESP, 2024, exemplo 1, p. 36-37. A armadura automática gravada atende ARMADURA_ADOTADA; antes saía só com a cortante e a flexão.
        var m = new Reacao.Core.Model.StructuralModel();
        var concrete = Reacao.Catalogs.CoreAdapters.ToCoreMaterial(Reacao.Catalogs.Materials.Concrete.FromFck(30));
        m.AddNode(1, 0, 0, 0);
        m.AddNode(2, 6, 0, 0);
        m.AddMember(new(1, m.GetNode(1), m.GetNode(2), Reacao.Catalogs.CoreAdapters.ToCoreSection(new Reacao.Catalogs.Sections.RectangleSection(0.20, 0.60)), concrete)
            { Design = new() { Role = Reacao.Core.Model.MemberRole.Beam } });
        var forces = new SpanForces((_, x) => (80 * (1 - x / 3), -80 + 140 * (1 - (x - 3) * (x - 3) / 9))) { Twist = twist };
        var d = ConcreteMemberDesigner.DetailBeam(m, 1, forces)!;
        Assert.All(d.Result.Checks.Where(c => c.Id is "ESTRIBOS" or "AS_INFERIOR" or "AS_SUPERIOR"), c => Assert.True(c.Ok, c.Id));

        var sides = ConcreteMemberDesigner.BeamRebars(m, 1, forces)!.Bars.Where(b => b.Mark == $"N{d.Result.Bars.Count + 2}").ToList();
        if (twist == 0)
        {
            Assert.Equal(default, d.Torsion);
            Assert.Empty(sides);
        }
        else
        {
            var t = BeamTorsion.Design(0.20, 0.60, d.Cover + d.Stirrups.Diameter + Math.Max(d.Bottom.Diameter, d.Top!.Diameter) / 2, twist, new ConcreteDesignParameters(30));
            Assert.Equal(t.A90PerS, d.Torsion.A90PerS, 9);
            Assert.Equal(t.Asl, 2 * (d.Torsion.Face + d.Torsion.Side), 9);
            Assert.True(sides.Count >= 2 && sides.Count % 2 == 0);
            Assert.True(sides.Sum(b => Math.PI * b.Diameter * b.Diameter / 4) / 2 >= d.Torsion.Side);
            Assert.All(ConcreteMemberDesigner.StirrupBands(d, 6, new ConcreteDesignParameters(30)),
                b => Assert.True(Math.PI * d.Stirrups.Diameter * d.Stirrups.Diameter / 4 / b.Spacing >= t.A90PerS));
        }

        m.Reinforcements = [new Reacao.Core.Model.MemberReinforcement(1) { Bottom = new(d.Bottom.Count, d.Bottom.Diameter), Top = new(d.Top!.Count, d.Top.Diameter),
            Stirrups = new(d.Stirrups.Diameter, d.Stirrups.Spacing, d.Stirrups.Legs) }];
        Assert.InRange(Assert.Single(new ConcreteMemberDesigner().Check(m, forces)).Checks.Single(c => c.Id == "ARMADURA_ADOTADA").Utilization, 0.3, 1);
    }

    [Theory]
    [InlineData(6, 2, true)]
    [InlineData(6, 4, false)]
    [InlineData(1, 2, false)]
    public void SmallTorsionIsNeglectedWithANoteExceptInShortBeams(double length, double twist, bool neglected)
    {
        // 20 × 60, C30: um quarto da torção de fissuração (ACI 318-19, 22.7.4.1), 0,75·83·√30·0,12²/1,6 = 3,07 kN·m. Viga de
        // até 2h fica com a armadura mínima de torção (NBR 6118:2023, 17.5.1.2).
        Assert.Equal(3.07, BeamTorsion.Threshold(0.20, 0.60, new ConcreteDesignParameters(30)), 2);
        var m = new Reacao.Core.Model.StructuralModel();
        var concrete = Reacao.Catalogs.CoreAdapters.ToCoreMaterial(Reacao.Catalogs.Materials.Concrete.FromFck(30));
        m.AddNode(1, 0, 0, 0);
        m.AddNode(2, length, 0, 0);
        m.AddMember(new(1, m.GetNode(1), m.GetNode(2), Reacao.Catalogs.CoreAdapters.ToCoreSection(new Reacao.Catalogs.Sections.RectangleSection(0.20, 0.60)), concrete)
            { Design = new() { Role = Reacao.Core.Model.MemberRole.Beam } });
        var forces = new SpanForces((_, x) => (20, 20 * x), _ => length) { Twist = twist };
        Assert.Equal(neglected, ConcreteMemberDesigner.DetailBeam(m, 1, forces)!.Torsion == default);
        Assert.Equal(neglected, Assert.Single(new ConcreteMemberDesigner().Check(m, forces)).Notes.Any(n => n.Id == "TORCAO_DESPREZADA"));
    }

    [Fact]
    public void SpacingOfOneBeamMatchesTheWholeModel()
    {
        // Corrida 20 + 24 + 24 + 24 cm com 28 φ 20 em cima nas pontas e 4 φ 10 nas do meio, de 8 m para que os 17 m não caibam numa barra comercial: as barras da quarta viga atravessam a terceira,
        // de 45 cm, e barras de vigas vizinhas ficam apertadas. Os avisos pedidos viga a viga são os do modelo inteiro (NBR 6118:2023, 18.3.2.2).
        var m = new Reacao.Core.Model.StructuralModel();
        var concrete = Reacao.Catalogs.CoreAdapters.ToCoreMaterial(Reacao.Catalogs.Materials.Concrete.FromFck(30));
        double[] x = [0, 8, 8.6, 9.05, 17];
        for (var i = 0; i < x.Length; i++)
            m.AddNode(i + 1, x[i], 0, 0);
        for (var i = 1; i < x.Length; i++)
            m.AddMember(new(i, m.GetNode(i), m.GetNode(i + 1), Reacao.Catalogs.CoreAdapters.ToCoreSection(new Reacao.Catalogs.Sections.RectangleSection(i == 1 ? 0.20 : 0.24, 0.50)), concrete)
                { Design = new() { Role = Reacao.Core.Model.MemberRole.Beam }, Criterion = new("Concreto, viga") });
        // Cada vão com a sua bitola: com a mesma nos quatro, as barras das vigas curtas deixam de apertar as vizinhas.
        m.SetDesignCriterion(new("Concreto, viga", Reacao.Core.Model.MaterialKind.CastInPlaceConcrete, new() { Role = Reacao.Core.Model.MemberRole.Beam })
            { Options = new Dictionary<string, string> { [ConcreteCriteriaKeys.SameDiameter] = "0" } });
        m.Reinforcements = [.. new[] { 1, 2, 3, 4 }.Select(i => new Reacao.Core.Model.MemberReinforcement(i) { Top = i is 1 or 4 ? new(28, 0.020) : new(4, 0.010), Bottom = new(i == 1 ? 3 : 4, 0.008) })];
        var forces = new SpanForces((_, _) => (20, -60), id => x[id] - x[id - 1]);
        var all = ConcreteMemberDesigner.SpacingIssues(m, forces);
        Assert.Contains(all, i => i.Member != i.OtherMember);
        foreach (var id in new[] { 1, 2, 3, 4 })
            Assert.Equal(all.Where(i => i.Member == id), ConcreteMemberDesigner.SpacingIssues(m, forces, id));
    }

    [Theory]
    [InlineData(0.50, 0.20)] // pilar no sentido da viga: as emendas das barras do meio ficam ao longo da face
    [InlineData(0.20, 0.50)]
    public void BeamBarsPassBetweenTheLappedColumnBars(double depth, double width)
    {
        // Pilares de 20 × 50 com 8 φ 25 emendadas no nó e viga 20 × 60 contínua, com 4 φ 16 em cima e barras laterais de
        // torção. A emenda para dentro tirava 2 × 2,5 cm dos 7,7 cm entre as barras de canto do pilar e fechava a passagem, e
        // a lateral, rente ao estribo da viga, ficava no lugar da barra de canto do pilar. Nenhum par entra mais que os 3 mm
        // da amarração.
        var m = new Reacao.Core.Model.StructuralModel();
        var concrete = Reacao.Catalogs.CoreAdapters.ToCoreMaterial(Reacao.Catalogs.Materials.Concrete.FromFck(30));
        Reacao.Core.Model.Section Rect(double b, double h) => Reacao.Catalogs.CoreAdapters.ToCoreSection(new Reacao.Catalogs.Sections.RectangleSection(b, h));
        for (var i = 0; i < 3; i++)
            for (var level = 0; level < 3; level++)
                m.AddNode(1 + 3 * i + level, 5 * i, 0, 3 * level);
        foreach (var i in new[] { 0, 1 })
            m.AddMember(new(1 + i, m.GetNode(2 + 3 * i), m.GetNode(5 + 3 * i), Rect(0.20, 0.60), concrete) { Design = new() { Role = Reacao.Core.Model.MemberRole.Beam } });
        for (var i = 0; i < 3; i++)
            foreach (var level in new[] { 0, 1 })
                m.AddMember(new(10 + 2 * i + level, m.GetNode(1 + 3 * i + level), m.GetNode(2 + 3 * i + level), Rect(width, depth), concrete) { Design = new() { Role = Reacao.Core.Model.MemberRole.Column } });
        m.Reinforcements =
        [
            .. Enumerable.Range(1, 2).Select(i => new Reacao.Core.Model.MemberReinforcement(i) { Bottom = new Reacao.Core.Model.BarSet(3, 0.0125), Top = new Reacao.Core.Model.BarSet(4, 0.016) }),
            .. Enumerable.Range(10, 6).Select(i => new Reacao.Core.Model.MemberReinforcement(i) { Longitudinal = new Reacao.Core.Model.BarSet(8, 0.025) }),
        ];
        var forces = new SpanForces((id, x) => id < 10 ? (120 * (1 - 2 * x / 5), -80 + 120 * x * (1 - x / 5)) : (0, 0), id => id < 10 ? 5 : 3) { Twist = 5 };

        Assert.All(new[] { 1, 2 }, id => Assert.True(ConcreteMemberDesigner.DetailBeam(m, id, forces)!.Torsion.Side > 0));
        Assert.Empty(ConcreteMemberDesigner.BarClashes(m, forces));
        Assert.DoesNotContain(ConcreteMemberDesigner.SpacingIssues(m, forces), i => i.Member != i.OtherMember);
    }

    [Fact]
    public void TorsionSideBarsRunStraightThroughTheInnerColumnAndHookAtTheEnds()
    {
        // Viga 20 × 60 de dois vãos de 8 m sobre três pilares 20 × 40, com 20 kN·m de torção: a armadura longitudinal de torção
        // ancora nos apoios (NBR 6118:2023, 17.5.1.4.1 e 18.3.4). As laterais são retas de ponta a ponta, sem desvio no pilar do
        // meio, como nas vigas de Carvalho e Figueiredo Filho (figs. 5.26 a 5.29, pp. 241 a 244), e dobram em gancho de 90° no
        // pilar de extremidade; antes fechavam em U e desviavam das barras do pilar a 1:6.
        var m = new Reacao.Core.Model.StructuralModel();
        var concrete = Reacao.Catalogs.CoreAdapters.ToCoreMaterial(Reacao.Catalogs.Materials.Concrete.FromFck(30));
        Reacao.Core.Model.Section Rect(double b, double h) => Reacao.Catalogs.CoreAdapters.ToCoreSection(new Reacao.Catalogs.Sections.RectangleSection(b, h));
        for (var i = 0; i < 3; i++)
        {
            m.AddNode(1 + i, 8 * i, 0, 0);
            m.AddNode(11 + i, 8 * i, 0, 3);
            m.AddMember(new(10 + i, m.GetNode(1 + i), m.GetNode(11 + i), Rect(0.20, 0.40), concrete) { Design = new() { Role = Reacao.Core.Model.MemberRole.Column } });
        }

        foreach (var i in new[] { 0, 1 })
            m.AddMember(new(1 + i, m.GetNode(11 + i), m.GetNode(12 + i), Rect(0.20, 0.60), concrete) { Design = new() { Role = Reacao.Core.Model.MemberRole.Beam } });
        var forces = new SpanForces((id, x) => id < 10 ? (80 * (1 - x / 4), -80 + 160 * x / 8 * (1 - x / 8) * 4 / 2) : (0, 0), id => id < 10 ? 8 : 3) { Twist = 20 };

        var d = ConcreteMemberDesigner.DetailBeam(m, 1, forces)!;
        var sides = new[] { 1, 2 }.SelectMany(id => ConcreteMemberDesigner.BeamRebars(m, id, forces)!.Bars.Where(b => b.Mark == $"N{ConcreteMemberDesigner.DetailBeam(m, id, forces)!.Result.Bars.Count + 2}")).ToList();
        Assert.All(sides, b => Assert.InRange(ConcreteMemberDesigner.BarLength(b), 0, 12));
        // Em qualquer seção, da face de fora de uma ponta à da outra, cada lateral tem a área pedida, também sobre o apoio do meio.
        foreach (var x in Enumerable.Range(0, 157).Select(i => 0.2 + i * 0.1))
            foreach (var side in new[] { -1, 1 })
            {
                var area = sides.Sum(b => b.Points.Zip(b.Points.Skip(1)).Count(s => Math.Min(s.First.X, s.Second.X) <= x && Math.Max(s.First.X, s.Second.X) >= x && s.First.Y * side > 0 && s.Second.Y * side > 0)
                    * Math.PI * b.Diameter * b.Diameter / 4);
                Assert.True(area >= d.Torsion.Side - 1e-9, $"x = {x:0.0}: {area * 1e4:0.00} < {d.Torsion.Side * 1e4:0.00} cm²");
            }

        // Um trecho reto só, no eixo da viga, e na ponta uma perna deitada de 8φ depois da dobra, a até 9 cm da face de fora do
        // pilar (20 cm do nó).
        foreach (var b in sides)
        {
            var legs = b.Points.Zip(b.Points.Skip(1)).Where(s => Math.Abs(s.First.X - s.Second.X) < 1e-9).ToList();
            Assert.Equal(b.Points.Count - 2, legs.Count);
            Assert.All(legs, s => Assert.Equal((b.BendDiameter + b.Diameter) / 2 + 8 * b.Diameter, (s.Second - s.First).Length, 9));
            Assert.All(legs, s => Assert.True(Math.Min(Math.Abs(s.First.X + 0.2), Math.Abs(s.First.X - 16.2)) < 0.09));
        }

        foreach (var end in new[] { -0.2, 16.2 })
            Assert.Equal(sides.Count(b => b.Points.Any(p => Math.Abs(p.X - end) < 0.09)), sides.Count(b => b.Points.Count(p => Math.Abs(p.X - end) < 0.09) == 2));
        // Nenhuma encosta nas barras do pilar; a dobra larga da barra de cima (18.2.2) passa pela perna da lateral mais alta e se afasta na montagem.
        Assert.DoesNotContain(ConcreteMemberDesigner.BarClashes(m, forces), c => c.Member < 10 && c.Mark == sides[0].Mark && (c.OtherMember >= 10 || c.Overlap > 0.010));

        // Estribos só entre as faces dos pilares (20 cm de cada nó), o primeiro a até meio passo da face; antes iam
        // de nó a nó e batiam nas barras do pilar (achado da montagem no Revit).
        foreach (var id in new[] { 1, 2 })
        {
            var hoops = ConcreteMemberDesigner.BeamRebars(m, id, forces)!.Bars.Where(b => b.Kind == RebarKind.Stirrup)
                .SelectMany(b => Enumerable.Range(0, b.Count).Select(i => b.Points[0].X - 8 * (id - 1) + i * b.Spacing)).ToList();
            Assert.InRange(hoops.Min(), 0.2, 0.2 + d.Stirrups.Spacing / 2 + 1e-9);
            Assert.InRange(hoops.Max(), 7.8 - d.Stirrups.Spacing / 2 - 1e-9, 7.8);
        }
    }

    [Theory]
    [InlineData(0.05, 0.05)] // cruzam a 5 cm
    [InlineData(-0.05, 0.05)] // o cruzamento fica fora do trecho: vale a ponta, √(0,05² + 0,05²)
    public void SegmentDistanceIsTheCrossingOrTheNearestEnd(double from, double height)
    {
        var d = ConcreteMemberDesigner.SegmentDistance(new(0, 0, 0), new(1, 0, 0), new(from, -1, height), new(from, 1, height));
        Assert.Equal(from < 0 ? Math.Sqrt(from * from + height * height) : height, d, 9);
    }


    // Vigas 4 e 5 (largura, para o lado off) passam pelo nó; a 1, de 20 × h, termina nele com grampos.
    [Theory]
    [InlineData(0.20, 0, 0.35, 70, 8, 0.010, 10, 1, true)] // 5 mm entre a volta do grampo e a barra da viga que passa
    [InlineData(0.20, 0, 0.40, 55, 8, 0.010, 10, 1, false)] // 3,9 mm
    [InlineData(0.12, -0.04, 0.35, 90, 6, 0.0125, 20, 20, false)] // 14,3 mm
    public void HairpinsRiseAboveBothLayersOfTheBeamThatCrosses(double width, double off, double h, double shear, int count, double phi, double hog, double sag, bool above)
    {
        // As barras de baixo da viga que passa ficam em duas camadas no pilar de 20 × 20, e a volta do grampo deita ao lado delas por mais de
        // 10 cm: NBR 6118:2023, 18.3.2.2, 20 mm livres. Subindo só 2 cm, não havia lugar.
        var m = new Reacao.Core.Model.StructuralModel();
        var concrete = Reacao.Catalogs.CoreAdapters.ToCoreMaterial(Reacao.Catalogs.Materials.Concrete.FromFck(25));
        Reacao.Core.Model.Section Rect(double b, double height) => Reacao.Catalogs.CoreAdapters.ToCoreSection(new Reacao.Catalogs.Sections.RectangleSection(b, height));
        foreach (var (id, x, y, z) in new[] { (1, 0.0, 0.0, 0.0), (2, 2.5, 0, 0), (3, 0, 0, -3.1), (4, 2.5, 0, -3.1), (5, 0, 1.9, 0), (6, 0, -4, 0), (7, 0, 0, 3), (8, 0, 1.9, -3.1), (9, 0, -4, -3.1) })
            m.AddNode(id, x, y, z);
        foreach (var (id, a, b, w, x) in new[] { (1, 1, 2, 0.20, 0.0), (4, 6, 1, width, off), (5, 1, 5, width, off) })
            m.AddMember(new(id, m.GetNode(a), m.GetNode(b), Rect(w, h), concrete) { Design = new() { Role = Reacao.Core.Model.MemberRole.Beam }, OffsetAtStart = new(x, 0, 0), OffsetAtEnd = new(x, 0, 0) });
        foreach (var (id, a, b) in new[] { (2, 3, 1), (3, 4, 2), (6, 8, 5), (7, 9, 6), (8, 1, 7) }.Take(above ? 5 : 4))
            m.AddMember(new(id, m.GetNode(a), m.GetNode(b), Rect(0.20, 0.20), concrete) { Design = new() { Role = Reacao.Core.Model.MemberRole.Column } });
        m.Reinforcements = [.. m.Members.Where(x => x.Design!.Role == Reacao.Core.Model.MemberRole.Column).Select(x => new Reacao.Core.Model.MemberReinforcement(x.Id) { Longitudinal = new Reacao.Core.Model.BarSet(count, phi) })];
        var forces = new SpanForces((id, x) => id switch
        {
            1 => (shear * (1 - x / 1.25), shear * x * (2.5 - x) / 2.5),
            4 or 5 => (5 * (1 - x), (id == 5 ? x < 0.3 : x > 3.7) ? -hog : sag),
            _ => (0, 0),
        }, id => m.GetMember(id).Length);
        Assert.NotEmpty(ConcreteMemberDesigner.DetailBeam(m, 1, forces)!.Result.Hairpins);
        Assert.Empty(ConcreteMemberDesigner.SpacingIssues(m, forces).Select(i => i.Message));
        var pins = ConcreteMemberDesigner.BeamRebars(m, 1, forces)!.Bars.Where(b => b.Kind == Reacao.Codes.Concrete.RebarKind.Longitudinal && b.Points.Count == 4 && b.Points.All(p => Math.Abs(p.Z - b.Points[0].Z) < 1e-9)).ToList();
        Assert.All(pins, p => Assert.InRange(p.Points[0].Z, -h / 2, h / 2 - 0.05));
    }

    [Theory]
    [InlineData(0.20, false, 1.0)] // pilar da largura da viga: 3,5 cm < 3φ = 4,8 cm até a lateral
    [InlineData(0.40, false, 0.7)] // 10 cm de pilar a mais de cada lado
    [InlineData(0.20, true, 0.7)] // vigas transversais dos dois lados
    public void TheHookOnlyShortensTheAnchorageWithThreeDiametersOfSideCover(double width, bool crossed, double alpha)
    {
        // NBR 6118:2023, 9.4.2.5: α = 0,7 só com cobrimento de 3φ ou mais no plano normal ao do gancho. É a mesma conferência de
        // Wight e MacGregor, Reinforced Concrete, 6ª ed., exemplo 8-5, p. 420, antes do fator 0,7 do ACI 318 (2,5 pol. ali).
        // 2 φ 16 num pilar de 60 cm na direção da viga; biela de 150 kN no apoio: 150/43,48 = 3,45 cm² (18.3.2.4-b).
        var m = new Reacao.Core.Model.StructuralModel();
        var concrete = Reacao.Catalogs.CoreAdapters.ToCoreMaterial(Reacao.Catalogs.Materials.Concrete.FromFck(30));
        Reacao.Core.Model.Section Rect(double b, double h) => Reacao.Catalogs.CoreAdapters.ToCoreSection(new Reacao.Catalogs.Sections.RectangleSection(b, h));
        foreach (var (id, x, y, z) in new[] { (1, 0.0, 0.0, 0.0), (2, 6, 0, 0), (3, 0, 0, -3), (4, 6, 0, -3), (5, 0, 4, 0), (6, 0, -4, 0), (7, 6, 4, 0), (8, 6, -4, 0) }.Take(crossed ? 8 : 4))
            m.AddNode(id, x, y, z);
        foreach (var (id, a, b) in new[] { (1, 1, 2), (4, 6, 1), (5, 1, 5), (6, 8, 2), (7, 2, 7) }.Take(crossed ? 5 : 1))
            m.AddMember(new(id, m.GetNode(a), m.GetNode(b), Rect(id == 1 ? 0.20 : 0.60, 0.50), concrete) { Design = new() { Role = Reacao.Core.Model.MemberRole.Beam } });
        foreach (var (id, a, b) in new[] { (2, 3, 1), (3, 4, 2) })
            m.AddMember(new(id, m.GetNode(a), m.GetNode(b), Rect(width, 0.60), concrete) { Design = new() { Role = Reacao.Core.Model.MemberRole.Column } });
        var forces = new SpanForces((id, x) => id == 1 ? (150 * (1 - x / 3), 5 * x * (6 - x) / 2) : (0, 0), id => m.GetMember(id).Length);
        var check = ConcreteMemberDesigner.DetailBeam(m, 1, forces, new AdoptedBars(2, 0.016))!.Result.Checks.Single(c => c.Id == "ANCORAGEM_APOIO");
        var lb = Reacao.Codes.Concrete.Detailing.Anchorage.Basic(0.016, new ConcreteDesignParameters(30));
        Assert.Equal(alpha * lb * 150 * 1.15 / 500_000 / (2 * Math.PI * 0.008 * 0.008), check.Required, 3);
    }

    [Theory]
    [InlineData(0.50, true, false)] // A viga de apoio cobre a altura desta.
    [InlineData(0.35, true, true)] // Mais baixa: as barras de baixo passam 15 cm sob ela.
    [InlineData(0.50, false, false)] // Canto na ponta de dois balanços: a de apoio acaba no nó, e o gancho fica na largura dela.
    public void The_end_where_the_bottom_bars_miss_the_carrier_is_pending(double height, bool continues, bool pending)
    {
        // NBR 6118:2023, 18.3.2.4.1: a ancoragem conta da face do apoio. Viga 20 × 50 de 6 m entre duas de 30 cm. Sem concreto da outra na
        // altura das barras não há o que comparar, e "atende" seria falso: a peça fica pendente. Antes saía atendida, sem o comprimento disponível.
        var m = new Reacao.Core.Model.StructuralModel();
        var concrete = Reacao.Catalogs.CoreAdapters.ToCoreMaterial(Reacao.Catalogs.Materials.Concrete.FromFck(30));
        Reacao.Core.Model.Section Rect(double b, double h) => Reacao.Catalogs.CoreAdapters.ToCoreSection(new Reacao.Catalogs.Sections.RectangleSection(b, h));
        foreach (var (id, x, y) in new[] { (1, 0.0, 0.0), (2, 6, 0), (3, 0, -4), (4, 6, -4), (5, 0, 4), (6, 6, 4) })
            m.AddNode(id, x, y, 0);
        foreach (var (id, a, b) in new[] { (1, 1, 2), (2, 3, 1), (3, 4, 2), (4, 1, 5), (5, 2, 6) }.Take(continues ? 5 : 3))
            m.AddMember(new(id, m.GetNode(a), m.GetNode(b), id == 1 ? Rect(0.20, 0.50) : Rect(0.30, height), concrete) { Design = new() { Role = Reacao.Core.Model.MemberRole.Beam } });
        // As de apoio levam a carga para longe do nó: V > 0 no fim delas.
        var forces = new SpanForces((id, x) => id == 1 ? (60 - 20 * x, 10 * x * (6 - x)) : (60, 60 * (x - 4)), id => m.GetMember(id).Length);
        var checks = ConcreteMemberDesigner.DetailBeam(m, 1, forces)!.Result.Checks.Where(c => c.Id == "ANCORAGEM_APOIO").ToList();
        Assert.Equal(pending, checks.Any(c => double.IsNaN(c.Provided) && !c.Ok));
        Assert.Equal(!pending, checks.Any(c => c.Provided > 0.2));
        var result = ConcreteMemberDesigner.WithDetailing(new ConcreteMemberDesigner().Check(m, forces), m, forces, []).Single(r => r.MemberId == 1);
        Assert.Equal(pending ? 2 : 0, result.Notes.Count(n => n.Id == "ANCORAGEM_APOIO_PENDENTE"));
        // A saída com as seções como estão é o dente Gerber: suspensão de γn·Rd/fyd = 1,2·60/43,48 = 1,66 cm² (22.2 e 22.5.2.2 c).
        Assert.All(result.Notes.Where(n => n.Id == "ANCORAGEM_APOIO_PENDENTE"), n => Assert.Matches(@"dente Gerber de 35 cm .*1,66 cm²", n.Message));
        Assert.Equal(pending, result.Status == Reacao.Codes.Design.CheckStatus.NotChecked);
    }

    [Fact]
    public void The_cross_beam_is_not_the_support_of_a_line_that_almost_goes_straight()
    {
        // Linha de vigas 20 × 45 com 0,72° de desvio num nó sem pilar, onde chega uma transversal. Quem se apoia é a transversal; a saída é alinhar a linha.
        var m = new Reacao.Core.Model.StructuralModel();
        var concrete = Reacao.Catalogs.CoreAdapters.ToCoreMaterial(Reacao.Catalogs.Materials.Concrete.FromFck(30));
        var section = Reacao.Catalogs.CoreAdapters.ToCoreSection(new Reacao.Catalogs.Sections.RectangleSection(0.20, 0.45));
        foreach (var (id, x, y) in new[] { (1, 0.0, 0.0), (2, 6, 0), (3, 10, 0.05), (4, 6, 4) })
            m.AddNode(id, x, y, 0);
        foreach (var (id, a, b) in new[] { (1, 1, 2), (2, 2, 3), (3, 2, 4) })
            m.AddMember(new(id, m.GetNode(a), m.GetNode(b), section, concrete) { Design = new() { Role = Reacao.Core.Model.MemberRole.Beam } });
        var forces = new SpanForces((id, x) => id == 1 ? (60 - 20 * x, 10 * x * (6 - x)) : (10 - 5 * x, 2.5 * x * (4 - x)), id => m.GetMember(id).Length);
        var notes = ConcreteMemberDesigner.WithDetailing(new ConcreteMemberDesigner().Check(m, forces), m, forces, []).Single(r => r.MemberId == 1).Notes;
        Assert.Contains("nó 2: a viga 2 segue esta", Assert.Single(notes, n => n.Id == "ANCORAGEM_APOIO_PENDENTE").Message);
    }

    [Theory]
    [InlineData(0, "barras de baixo no nó 1 ")]
    [InlineData(20, "barras de baixo e de cima no nó 1 ")]
    public void A_support_without_width_asks_for_the_bars_that_need_it(double fixedEnd, string expected)
    {
        // Viga de 4 m sobre apoios sem pilar no modelo; no engastado o momento negativo da ponta também precisa de ancoragem (NBR 6118:2023, 18.3.2.3).
        var m = new Reacao.Core.Model.StructuralModel();
        var concrete = Reacao.Catalogs.CoreAdapters.ToCoreMaterial(Reacao.Catalogs.Materials.Concrete.FromFck(30));
        m.AddNode(1, 0, 0, 0);
        m.AddNode(2, 4, 0, 0);
        m.AddMember(new(1, m.GetNode(1), m.GetNode(2), Reacao.Catalogs.CoreAdapters.ToCoreSection(new Reacao.Catalogs.Sections.RectangleSection(0.20, 0.50)), concrete) { Design = new() { Role = Reacao.Core.Model.MemberRole.Beam } });
        foreach (var n in new[] { 1, 2 })
            m.AddSupport(Reacao.Core.Model.Support.Fixed(m.GetNode(n)));
        var forces = new SpanForces((_, x) => (40 - 20 * x, 10 * x * (4 - x) - fixedEnd), _ => 4);
        var notes = ConcreteMemberDesigner.WithDetailing(new ConcreteMemberDesigner().Check(m, forces), m, forces, []).Single().Notes;
        Assert.Contains(notes, n => n.Id == "ANCORAGEM_APOIO_SEM_LARGURA" && n.Message.Contains(expected));
    }

    [Theory]
    [InlineData(0, false)]
    [InlineData(0.05, true)] // 0,72° em 4 m
    [InlineData(0.50, false)] // 7,1°: muda de direção de propósito
    public void Beams_that_almost_line_up_say_so(double shift, bool warns)
    {
        var m = new Reacao.Core.Model.StructuralModel();
        var concrete = Reacao.Catalogs.CoreAdapters.ToCoreMaterial(Reacao.Catalogs.Materials.Concrete.FromFck(30));
        Reacao.Core.Model.Section Rect(double b, double h) => Reacao.Catalogs.CoreAdapters.ToCoreSection(new Reacao.Catalogs.Sections.RectangleSection(b, h));
        for (var i = 0; i < 3; i++)
        {
            m.AddNode(1 + i, 4 * i, i == 2 ? shift : 0, 0);
            m.AddNode(11 + i, 4 * i, i == 2 ? shift : 0, 3);
            m.AddMember(new(10 + i, m.GetNode(1 + i), m.GetNode(11 + i), Rect(0.20, 0.20), concrete) { Design = new() { Role = Reacao.Core.Model.MemberRole.Column } });
        }

        foreach (var i in new[] { 1, 2 })
            m.AddMember(new(i, m.GetNode(10 + i), m.GetNode(11 + i), Rect(0.15, 0.40), concrete) { Design = new() { Role = Reacao.Core.Model.MemberRole.Beam } });
        var forces = new SpanForces((id, x) => id < 10 ? (20 - 10 * x, 5 * x * (4 - x)) : (0, 0), id => id < 10 ? 4 : 3);
        var results = ConcreteMemberDesigner.WithDetailing(new ConcreteMemberDesigner().Check(m, forces), m, forces, []);
        foreach (var (id, other) in new[] { (1, 2), (2, 1) })
        {
            var notes = results.Single(r => r.MemberId == id).Notes.Where(n => n.Id == "VIGA_QUASE_ALINHADA").ToList();
            Assert.Equal(warns ? 1 : 0, notes.Count);
            Assert.All(notes, n => Assert.Contains($"No nó 12 a viga {other} segue esta com 0,72° de desvio (5,0 cm", n.Message));
        }
    }

    [Theory]
    [InlineData(120, true)]
    [InlineData(900, false)]
    public void HairpinsSitAboveTheBottomBarsInsideTheEndColumn(double shear, bool holds)
    {
        // Viga 20 × 50 de 6 m entre dois pilares 20 × 40 (20 cm na direção dela): As da biela no apoio = 120/43,48 = 2,76 cm²
        // (NBR 6118:2023, 18.3.2.4-b), mais do que 3 φ 10 ancoram em 13 cm. Os grampos deitam 2 cm acima das barras de baixo
        // (18.3.2.2), dentro do cobrimento, com os ramos no vão. Com 900 kN nada resolve, e a viga reprova.
        var m = new Reacao.Core.Model.StructuralModel();
        var concrete = Reacao.Catalogs.CoreAdapters.ToCoreMaterial(Reacao.Catalogs.Materials.Concrete.FromFck(30));
        Reacao.Core.Model.Section Rect(double b, double h) => Reacao.Catalogs.CoreAdapters.ToCoreSection(new Reacao.Catalogs.Sections.RectangleSection(b, h));
        m.AddNode(1, 0, 0, 0);
        m.AddNode(2, 6, 0, 0);
        m.AddNode(3, 0, 0, -3);
        m.AddNode(4, 6, 0, -3);
        m.AddMember(new(1, m.GetNode(1), m.GetNode(2), Rect(0.20, 0.50), concrete) { Design = new() { Role = Reacao.Core.Model.MemberRole.Beam } });
        m.AddMember(new(2, m.GetNode(3), m.GetNode(1), Rect(0.40, 0.20), concrete) { Design = new() { Role = Reacao.Core.Model.MemberRole.Column } });
        m.AddMember(new(3, m.GetNode(4), m.GetNode(2), Rect(0.40, 0.20), concrete) { Design = new() { Role = Reacao.Core.Model.MemberRole.Column } });
        var forces = new SpanForces((id, x) => id == 1 ? (shear * (1 - x / 3), 10 * x * (6 - x) / 2) : (0, 0));
        var d = ConcreteMemberDesigner.DetailBeam(m, 1, forces)!;
        var checks = ConcreteMemberDesigner.WithDetailing(new ConcreteMemberDesigner().Check(m, forces), m, forces, []).Single(r => r.MemberId == 1).Checks;
        Assert.Equal(holds, checks.All(c => c.Id != "ANCORAGEM_APOIO"));
        if (!holds)
        {
            Assert.True(checks.Single(c => c.Id == "ANCORAGEM_APOIO").Utilization > 1);
            // A nota diz, por apoio, a medida que falta: o arredondamento para cima do que a ancoragem passa do que cabe.
            var ends = ConcreteMemberDesigner.WithDetailing(new ConcreteMemberDesigner().Check(m, forces), m, forces, []).Single(r => r.MemberId == 1).Notes.Where(n => n.Id == "ANCORAGEM_APOIO_SAIDA").ToList();
            var end = d.Result.Anchorages[0];
            Assert.Equal(2, ends.Count);
            Assert.Contains($"aumente em {Math.Ceiling((end.Needed - end.Room) * 100):0} cm a medida do apoio", ends[0].Message);
            return;
        }

        Assert.Equal([true, false], d.Result.Hairpins.Select(p => p.AtStart));
        var bars = ConcreteMemberDesigner.BeamRebars(m, 1, forces)!.Bars.Where(b => b.Kind == Reacao.Codes.Concrete.RebarKind.Longitudinal).ToList();
        var pins = bars.Where(b => b.Points.Count == 4 && b.Points.All(p => Math.Abs(p.Z - b.Points[0].Z) < 1e-9)).ToList();
        Assert.Equal(d.Result.Hairpins.Sum(p => p.Count), pins.Count);
        var bottom = bars.Except(pins).Where(b => b.Points.Min(q => q.Z) < 0).Max(b => b.Points.Min(q => q.Z) + b.Diameter / 2);
        Assert.All(pins, p =>
        {
            Assert.True(p.Points[0].Z - p.Diameter / 2 >= bottom + 0.020 - 1e-9);
            Assert.All(p.Points, q => Assert.InRange(q.X, -0.10 + 0.03 + p.Diameter / 2, 6.10 - 0.03 - p.Diameter / 2));
            Assert.All(p.Points, q => Assert.True(Math.Abs(q.Y) + p.Diameter / 2 <= 0.10 - 0.03 + 1e-9));
        });
        Assert.Contains(pins, p => p.Points[1].X < 0 && p.Points[0].X > 0.10);

        // Na elevação da tela o grampo sai como barra em U, e não como uma lateral reta; o furo da alma, no lugar dele.
        m.ReplaceMember(m.GetMember(1).WithWebOpenings([new(2, 0.05, 0.30, 0.10, Reacao.Core.Model.WebOpeningShape.Rectangle)]));
        var run = ConcreteMemberDesigner.RunOf(m, 1, forces)!;
        Assert.Equal(pins.Count, run.Bars.Where(b => b.Loop).Sum(b => b.Bar.Quantity));
        Assert.All(run.Bars.Where(b => b.Loop), b => Assert.True(b.Side));
        Assert.Equal([(1.85, 2.15, 0.25, 0.35, false)], run.Spans[0].Openings.Select(o => (Math.Round(o.From, 9), Math.Round(o.To, 9), Math.Round(o.Low, 9), Math.Round(o.High, 9), o.Round)));
    }

    [Theory]
    [InlineData(1)]
    [InlineData(-1)]
    public void BarsOfABeamEndingOnAnotherBeamReachItsFarFace(int sign)
    {
        // Viga 1, 12 × 40 de 3 m, com −14,3 kN·m e 30 kN na ponta que chega ao meio de uma viga 20 × 60 (vigas 2 e 3), sem pilar no nó.
        // NBR 6118:2023, 18.3.2.4 e 9.4.2.5: as barras vão à face de fora de quem apoia, menos o cobrimento e a gaiola dela
        // (0,10 − 0,03 − 0,005 − 0,0125 − φ/2), dobram e descem até completar ℓb,nec contado da face de dentro; antes paravam
        // antes do eixo do apoio. Com a cortante ao contrário é a viga 1 que leva a outra (ponta de balanço): segue o gancho no nó.
        var m = new Reacao.Core.Model.StructuralModel();
        var concrete = Reacao.Catalogs.CoreAdapters.ToCoreMaterial(Reacao.Catalogs.Materials.Concrete.FromFck(25));
        Reacao.Core.Model.Section Rect(double b, double h) => Reacao.Catalogs.CoreAdapters.ToCoreSection(new Reacao.Catalogs.Sections.RectangleSection(b, h));
        m.AddNode(1, 0, 0, 0);
        m.AddNode(2, 3, 0, 0);
        m.AddNode(3, 0, -3, 0);
        m.AddNode(4, 0, 3, 0);
        foreach (var (id, a, b, section) in new[] { (1, 1, 2, Rect(0.12, 0.40)), (2, 3, 1, Rect(0.20, 0.60)), (3, 1, 4, Rect(0.20, 0.60)) })
            m.AddMember(new(id, m.GetNode(a), m.GetNode(b), section, concrete) { Design = new() { Role = Reacao.Core.Model.MemberRole.Beam } });
        var forces = new SpanForces((id, x) => id == 1 ? (sign * 30 * (1 - x / 1.5), x is 0 or 3 ? -14.3 : 8) : (0, 0));
        var d = ConcreteMemberDesigner.DetailBeam(m, 1, forces)!;
        var top = d.Result.Bars.First(b => !b.Bottom && b.HookStart);
        var tip = d.Cover + top.Diameter / 2;
        var check = d.Result.Checks.SingleOrDefault(c => c.Id == "ANCORAGEM_APOIO_SUPERIOR");
        if (sign < 0)
        {
            Assert.Equal(tip, top.Start, 9);
            Assert.Null(check);
            return;
        }

        Assert.Equal(tip - (0.10 - 0.005 - 0.0125), top.Start, 9);
        Assert.True(check!.Ok);
        Assert.True(top.LegStart > 8 * top.Diameter);
        Assert.Contains(d.Result.Bars, b => b.Bottom && Math.Abs(b.Start - (d.Cover + b.Diameter / 2 - 0.0825)) < 1e-9);
        // A ponta solta do outro lado não muda.
        Assert.Equal(3 - tip, top.End, 9);
        // Com pouca armadura (2 φ 6,3), ℓb,nec não cabe na altura: reprova, e a perna desenhada para no cobrimento de baixo.
        m.Reinforcements = [new Reacao.Core.Model.MemberReinforcement(1) { Top = new(2, 0.0063) }];
        var few = ConcreteMemberDesigner.DetailBeam(m, 1, forces, top: new(2, 0.0063))!;
        Assert.False(few.Result.Checks.Single(c => c.Id == "ANCORAGEM_APOIO_SUPERIOR").Ok);
        Assert.All(ConcreteMemberDesigner.BeamRebars(m, 1, forces)!.Bars.SelectMany(b => b.Points), p => Assert.InRange(p.Z, -0.20 + d.Cover - 1e-9, 0.20));
    }

    [Fact]
    public void BeamBarsPassBetweenTheColumnBars()
    {
        // Viga 20 × 50 de 6 m (M = 90 kN·m, V = 60 kN; Martha, Análise de Estruturas, 2. ed., 2017, cap. 3) entre dois
        // pilares 45 × 45 com 8 barras (cantos e meio das faces). A barra do meio das 3 de baixo cairia sobre a do meio da
        // face do pilar: a do pilar anda ao longo da face para fora da faixa da viga, e nenhuma barra da viga fica a menos
        // de (φ + φ')/2 de uma do pilar, com a camada na folga de 18.3.2.2 (máx(20 mm, φ, 1,2 dmáx) entre as barras).
        var m = new Reacao.Core.Model.StructuralModel();
        var concrete = Reacao.Catalogs.CoreAdapters.ToCoreMaterial(Reacao.Catalogs.Materials.Concrete.FromFck(30));
        Reacao.Core.Model.Section Rect(double b, double h) => Reacao.Catalogs.CoreAdapters.ToCoreSection(new Reacao.Catalogs.Sections.RectangleSection(b, h));
        m.AddNode(1, 0, 0, 0);
        m.AddNode(2, 6, 0, 0);
        m.AddNode(3, 0, 0, -3);
        m.AddNode(4, 6, 0, -3);
        m.AddMember(new(1, m.GetNode(1), m.GetNode(2), Rect(0.20, 0.50), concrete) { Design = new() { Role = Reacao.Core.Model.MemberRole.Beam } });
        m.AddMember(new(2, m.GetNode(3), m.GetNode(1), Rect(0.45, 0.45), concrete) { Design = new() { Role = Reacao.Core.Model.MemberRole.Column } });
        m.AddMember(new(3, m.GetNode(4), m.GetNode(2), Rect(0.45, 0.45), concrete) { Design = new() { Role = Reacao.Core.Model.MemberRole.Column } });
        m.Reinforcements =
        [
            new Reacao.Core.Model.MemberReinforcement(1) { Bottom = new Reacao.Core.Model.BarSet(3, 0.016) },
            new Reacao.Core.Model.MemberReinforcement(2) { Longitudinal = new Reacao.Core.Model.BarSet(8, 0.0125) },
            new Reacao.Core.Model.MemberReinforcement(3) { Longitudinal = new Reacao.Core.Model.BarSet(8, 0.0125) },
        ];
        var forces = new SpanForces((id, x) => id == 1 ? (20 * (3 - x), 20 * x * (6 - x) / 2) : (0, 0));
        static bool Long(Reacao.Codes.Concrete.RebarPlacement b) => b.Kind == Reacao.Codes.Concrete.RebarKind.Longitudinal;
        var columnY = new[] { 2, 3 }.SelectMany(id => ConcreteMemberDesigner.ColumnRebars(m, id, forces)!.Bars.Where(Long)).SelectMany(b => b.Points.Take(2).Select(p => p.Y)).ToList(); // o trecho vertical (a perna do topo dobra para dentro, acima das barras de baixo)
        // A barra do meio da face que a viga cruza sai da faixa das barras dela com a folga de 18.3.2.2: 0,10 − 0,03 − 0,005 +
        // 0,0125/2 + 1,2 · 0,019 = 0,09405 m do eixo da viga (cobrimento 3 cm e estribo 5 mm); cantos e faces paralelas à viga ficam onde estavam (0,18375).
        Assert.All(columnY, y => Assert.True(Math.Abs(y) >= 0.09405 - 1e-6, $"barra do pilar em {y}"));
        Assert.Contains(columnY, y => Math.Abs(Math.Abs(y) - 0.09405) < 1e-6);
        var bottom = ConcreteMemberDesigner.BeamRebars(m, 1, forces)!.Bars.Where(b => Long(b) && Seat(b).Z < 0).Select(b => Seat(b).Y).Distinct().Order().ToList();
        Assert.Equal(3, bottom.Count);
        Assert.All(bottom, y => Assert.All(columnY, c => Assert.True(Math.Abs(y - c) >= (0.016 + 0.0125) / 2 - 1e-4, $"{y} contra {c}")));
        var gap = Math.Max(Math.Max(0.020, 0.016), 1.2 * 0.019);
        Assert.All(bottom.Zip(bottom.Skip(1)), p => Assert.True(p.Second - p.First - 0.016 >= gap - 1e-9));
    }

    private const double L = 6, Q = 20;

    // Biengastada de 6 m com 20 kN/m: M = qL²/12 = 60 kN·m nos apoios e 30 no meio (Martha, Análise de Estruturas, 2. ed.,
    // 2017, cap. 8), 20 × 60, entre pilares de 45 cm centrados nos nós (a barra de φ 12,5 vai até −0,18875 m).
    private static BeamDetailingResult Fixed(double? split = null)
    {
        var envelope = Enumerable.Range(0, 25).Select(i => L * i / 24).Select(x => (x, m: Q * x * (L - x) / 2 - Q * L * L / 12))
            .Select(p => new BeamEnvelopePoint(p.x, Math.Max(0, p.m), Math.Min(0, p.m), Math.Abs(Q * (L / 2 - p.x)))).ToList();
        var column = new EndSupport(0.225, 0.225);
        return BeamDetailing.Detail(L, 0.20, 0.60, 0.03, envelope, new AdoptedBars(4, 0.010), new AdoptedBars(3, 0.0125), new(0.005, 0.10),
            new ConcreteDesignParameters(30), column, column, splitNegatives: split);
    }

    [Fact]
    public void Top_bar_needed_only_in_part_at_a_wide_end_column_still_reaches_its_far_face()
    {
        // A 3ª barra é pedida só em parte no apoio (nenhum ponto a usa inteira): ancora a partir do pico, que é o próprio
        // apoio, e chega com gancho à face de fora. Antes ela parava 10φ depois do nó, sem gancho, dentro do pilar de 45 cm.
        // Sai igual às duas corridas, então é a mesma posição.
        var top = Assert.Single(Fixed().Bars, b => !b.Bottom);
        Assert.Equal((3, true, true, -0.18875, 6.18875), (top.Quantity, top.HookStart, top.HookEnd, Math.Round(top.Start, 6), Math.Round(top.End, 6)));
    }

    [Theory]
    [InlineData(0)]
    [InlineData(0.43)]
    [InlineData(0.80)]
    public void Bars_of_nearly_the_same_length_become_one_mark(double within)
    {
        // Biapoiada de 6 m com 20 kN/m e 8 φ 10 embaixo: as que não chegam ao apoio saem cada uma no seu corte do diagrama. A opção é a do
        // Eberick ("Espaçamento máximo para igualar barras", suporte.altoqi.com.br, artigo 115003585633).
        var envelope = Enumerable.Range(0, 25).Select(i => L * i / 24).Select(x => new BeamEnvelopePoint(x, Q * x * (L - x) / 2, 0, Math.Abs(Q * (L / 2 - x)))).ToList();
        List<DetailedBar> Bottom(double equal) => [.. BeamDetailing.Detail(L, 0.20, 0.50, 0.03, envelope, new AdoptedBars(8, 0.010), null, new(0.005, 0.10),
            new ConcreteDesignParameters(30), equalWithin: equal).Bars.Where(b => b.Bottom)];
        double Cut(DetailedBar b) => b.End - b.Start;
        var (each, equal) = (Bottom(0), Bottom(within));

        Assert.True(each.Count >= 4);
        Assert.True(within == 0 ? equal.Count == each.Count : equal.Count < each.Count);
        Assert.Equal(8, equal.Sum(b => b.Quantity));
        // Sobra no máximo uma barra sozinha: as cortadas saem de duas em duas.
        Assert.True(within == 0 || equal.Count(b => b.Quantity == 1) <= 1);
        // Nenhuma encurta, e nenhuma cresce mais que o limite, ou três vezes ele no par das que sobravam sozinhas.
        var pairs = each.SelectMany(b => Enumerable.Repeat(b, b.Quantity)).Zip(equal.SelectMany(b => Enumerable.Repeat(b, b.Quantity)));
        Assert.All(pairs, p => Assert.True(p.Second.Start <= p.First.Start + 1e-9 && p.Second.End >= p.First.End - 1e-9 && Cut(p.Second) - Cut(p.First) <= (p.Second.Quantity == 2 ? 3 : 1) * within + 1e-9));
    }

    [Fact]
    public void Top_bar_needed_at_both_supports_splits_in_two_when_the_gap_is_large_enough()
    {
        var split = Fixed(1.0).Bars.Where(b => !b.Bottom).ToList();
        Assert.Equal(3, split.Count); // 2 corridas (porta-estribos) e uma por apoio
        var (left, right) = (split[1], split[2]);
        Assert.Equal((true, false, false, true), (left.HookStart, left.HookEnd, right.HookStart, right.HookEnd));
        Assert.Equal(L, left.End + right.Start, 6); // simétrica
        // 18.3.2.3, no diagrama decalado de aℓ: até ℓb do fim do pico no apoio (má aderência, 9.3.1) e 10φ além de onde as duas corridas bastam:
        // 2 φ 12,5 resistem a 2,454 cm² · 43,48 · 0,9 · d = 53,6 kN·m (d = 55,9 cm).
        var fctd = 0.7 * 0.3 * Math.Pow(30, 2.0 / 3) / 1.4 * 1000;
        var lb = 0.0125 / 4 * (500_000 / 1.15) / (2.25 * 0.7 * fctd);
        var two = 2 * Math.PI * 0.0125 * 0.0125 / 4 * 500_000 / 1.15 * 0.9 * (0.60 - 0.03 - 0.005 - 0.005);
        var x0 = L / 2 - Math.Sqrt(L * L / 4 - (Q * L * L / 12 - two) * 2 / Q); // M(x0) = −two
        var end = Fixed().Shift + Math.Max(lb, x0 + 10 * 0.0125);
        Assert.InRange(left.End, end - L / 400, end + L / 400 + 0.05);
        // Folga menor que a pedida: continua a barra corrida, como sem a opção.
        Assert.Equal(Fixed().Bars, Fixed(right.Start - left.End + 0.01).Bars);
    }

    [Fact]
    public void Free_ended_bars_extend_to_the_length_step()
    {
        // Mesma viga de dois vãos do teste da negativa única (R = 3qL/8, −90 kN·m no apoio; Martha, 2. ed., 2017).
        var m = new Reacao.Core.Model.StructuralModel();
        for (var i = 0; i < 3; i++) m.AddNode(i + 1, 6 * i, 0, 0);
        void Criterion(params (string Key, string Value)[] options) => m.SetDesignCriterion(new("Vigas", Reacao.Core.Model.MaterialKind.CastInPlaceConcrete, new Reacao.Core.Model.MemberDesign { Role = Reacao.Core.Model.MemberRole.Beam })
            { Options = options.ToDictionary(o => o.Key, o => o.Value) });
        Criterion();
        for (var i = 1; i <= 2; i++)
            m.AddMember(new(i, m.GetNode(i), m.GetNode(i + 1), Reacao.Catalogs.CoreAdapters.ToCoreSection(new Reacao.Catalogs.Sections.RectangleSection(0.20, 0.50)),
                Reacao.Catalogs.CoreAdapters.ToCoreMaterial(Reacao.Catalogs.Materials.Concrete.FromFck(30)))
            { Design = new Reacao.Core.Model.MemberDesign { Role = Reacao.Core.Model.MemberRole.Beam }, Criterion = new Reacao.Core.Model.CriterionLink("Vigas") });
        List<RebarPlacement> Bars() // forças novas a cada critério: o detalhe fica guardado por elas
        {
            var forces = new SpanForces((id, x) => id == 1 ? (45 - 20 * x, 45 * x - 10 * x * x) : (75 - 20 * x, 45 * (6 - x) - 10 * (6 - x) * (6 - x)));
            return new[] { 1, 2 }.SelectMany(id => ConcreteMemberDesigner.BeamRebars(m, id, forces)!.Bars.Where(b => b.Kind == Reacao.Codes.Concrete.RebarKind.Longitudinal)).ToList();
        }

        var exact = Bars();
        Criterion((ConcreteCriteriaKeys.BarLengthStep, "0.05"));
        var rounded = Bars();
        Assert.Equal(exact.Count, rounded.Count);
        static bool Free(RebarPlacement b) => b.Points.Count < 4; // reta ou com um gancho só
        Assert.Contains(rounded, Free);
        foreach (var (a, b) in exact.Zip(rounded))
        {
            var (before, after) = (ConcreteMemberDesigner.BarLength(a), ConcreteMemberDesigner.BarLength(b));
            Assert.Equal(Free(a) ? Math.Ceiling(before / 0.05 - 1e-6) * 0.05 : before, after, 6);
        }
    }

    [Fact]
    public void SingleNegativeBarNeverPassesTheStockLength()
    {
        // Três vãos de 6 m, 20 × 50, q = 20 kN/m de cálculo: M = −0,1·qL² = −72 kN·m nos apoios internos, reações 0,4qL e
        // 1,1qL (Martha, Análise de Estruturas, 2. ed., 2017, viga contínua de três vãos iguais). As barras de cima vão de
        // apoio a apoio em cada vão; juntar dois vãos daria 12,7 m, mais que a barra comercial de 12 m: sobre cada apoio
        // interno fica o traspasse, e nenhuma barra passa de 12 m.
        var m = new Reacao.Core.Model.StructuralModel();
        for (var i = 0; i < 4; i++) m.AddNode(i + 1, 6 * i, 0, 0);
        Reacao.Core.Model.Member Span(int id) => new(id, m.GetNode(id), m.GetNode(id + 1),
            Reacao.Catalogs.CoreAdapters.ToCoreSection(new Reacao.Catalogs.Sections.RectangleSection(0.20, 0.50)),
            Reacao.Catalogs.CoreAdapters.ToCoreMaterial(Reacao.Catalogs.Materials.Concrete.FromFck(30)))
        { Design = new Reacao.Core.Model.MemberDesign { Role = Reacao.Core.Model.MemberRole.Beam }, Criterion = new Reacao.Core.Model.CriterionLink("Vigas") };
        void Criterion(string stock) => m.SetDesignCriterion(new("Vigas", Reacao.Core.Model.MaterialKind.CastInPlaceConcrete, new Reacao.Core.Model.MemberDesign { Role = Reacao.Core.Model.MemberRole.Beam })
            { Options = new Dictionary<string, string> { [ConcreteCriteriaKeys.StockLength] = stock } });
        Criterion("12");
        for (var i = 1; i <= 3; i++) m.AddMember(Span(i));
        SpanForces Forces() => new((id, x) => id switch // forças novas a cada critério: as barras ficam guardadas por elas
        {
            1 => (48 - 20 * x, 48 * x - 10 * x * x),
            2 => (60 - 20 * x, -72 + 60 * x - 10 * x * x),
            _ => (72 - 20 * x, 48 * (6 - x) - 10 * (6 - x) * (6 - x)),
        });
        List<RebarPlacement> Top() => Forces() is var forces ? new[] { 1, 2, 3 }.SelectMany(id => ConcreteMemberDesigner.BeamRebars(m, id, forces)!.Bars
            .Where(b => b.Kind == Reacao.Codes.Concrete.RebarKind.Longitudinal && Seat(b).Z > 0)).ToList() : [];
        static double Length(RebarPlacement b) => b.Points.Zip(b.Points.Skip(1), (p, q) => (q - p).Length).Sum();
        var top = Top();
        Assert.All(top, b => Assert.True(Length(b) <= 12 + 1e-9));
        foreach (var x in new[] { 6.0, 12.0 })
            Assert.True(top.Count(b => b.Points.Min(p => p.X) < x - 1e-9 && b.Points.Max(p => p.X) > x + 1e-9) >= 2);

        // Com barra comercial de 15 m no critério, os 12,7 m cabem numa barra só.
        Criterion("15");
        Assert.Contains(Top(), b => Length(b) > 12);
    }

    [Theory]
    [InlineData(0.0)]
    [InlineData(0.40)]
    public void Lapped_beam_bars_over_the_support_get_closer_stirrups_in_the_outer_thirds(double column)
    {
        // Dois vãos de 6 m, 20 × 50, q = 20 kN/m: −90 kN·m no apoio do meio (Martha, 2. ed., 2017). Bitolas diferentes em cima (φ20 e
        // φ16) não viram barra única: emendam sobre o apoio. NBR 6118:2023, 9.5.2.4: em cada terço extremo os ramos junto às barras
        // somam metade da força de uma barra emendada, a 15 cm no máximo.
        var m = new Reacao.Core.Model.StructuralModel();
        for (var i = 0; i < 3; i++) m.AddNode(i + 1, 6 * i, 0, 3);
        var c30 = Reacao.Catalogs.CoreAdapters.ToCoreMaterial(Reacao.Catalogs.Materials.Concrete.FromFck(30));
        for (var i = 1; i <= 2; i++)
            m.AddMember(new(i, m.GetNode(i), m.GetNode(i + 1), Reacao.Catalogs.CoreAdapters.ToCoreSection(new Reacao.Catalogs.Sections.RectangleSection(0.20, 0.50)), c30)
                { Design = new Reacao.Core.Model.MemberDesign { Role = Reacao.Core.Model.MemberRole.Beam } });
        if (column > 0)
        {
            m.AddNode(4, 6, 0, 0);
            m.AddMember(new(3, m.GetNode(4), m.GetNode(2), Reacao.Catalogs.CoreAdapters.ToCoreSection(new Reacao.Catalogs.Sections.RectangleSection(column, column)), c30)
                { Design = new Reacao.Core.Model.MemberDesign { Role = Reacao.Core.Model.MemberRole.Column } });
        }

        m.Reinforcements = [new(1) { Bottom = new(2, 0.016), Top = new(2, 0.020), Stirrups = new(0.005, 0.20) }, new(2) { Bottom = new(2, 0.016), Top = new(3, 0.016), Stirrups = new(0.005, 0.20) }];
        var forces = new SpanForces((id, x) => id == 1 ? (45 - 20 * x, 45 * x - 10 * x * x) : (75 - 20 * x, 45 * (6 - x) - 10 * (6 - x) * (6 - x)));
        var bars = new[] { 1, 2 }.SelectMany(id => ConcreteMemberDesigner.BeamRebars(m, id, forces)!.Bars).ToList();
        var hoops = bars.Where(b => b.Kind == Reacao.Codes.Concrete.RebarKind.Stirrup).ToList();
        var top = bars.Where(b => b.Kind == Reacao.Codes.Concrete.RebarKind.Longitudinal && b.Points.Max(p => p.X) - b.Points.Min(p => p.X) > 1 && Seat(b).Z > 3).ToList();
        var x0 = top.Where(b => b.Diameter < 0.018).Min(b => b.Points.Min(p => p.X));
        var x1 = top.Where(b => b.Diameter > 0.018).Max(b => b.Points.Max(p => p.X));
        Assert.True(x0 < 6 - column / 2 && x1 > 6 + column / 2, $"{x0} {x1}");
        var x = hoops.SelectMany(b => Enumerable.Range(0, b.Count).Select(i => b.Points[0].X + i * b.Spacing)).Order().ToList();
        // As,calc do apoio (90 kN·m) sobre a menor das duas (3 φ16).
        var d = 0.50 - 0.03 - 0.005 - 0.010;
        var ratio = Math.Min(1, RectangularBeamFlexure.Design(0.20, 0.50, d, 0.045, 90, new ConcreteDesignParameters(30)).AsRequired / (3 * Math.PI * 0.016 * 0.016 / 4));
        var half = ratio * 0.016 * 0.016 / 2 * 500 / 600; // φ16 CA-50 com ramos φ5 CA-60
        var third = (x1 - x0) / 3;
        foreach (var (from, to) in new[] { (x0, Math.Min(x0 + third, 6 - column / 2)), (Math.Max(x1 - third, 6 + column / 2), x1) })
        {
            var inside = x.Where(v => v >= from - 1e-6 && v <= to + 1e-6).ToList();
            Assert.True(inside.Count * 0.005 * 0.005 >= half * (to - from) / third * 0.98, $"{inside.Count} em {from:0.00}–{to:0.00}");
            Assert.All(inside.Zip(inside.Skip(1)), p => Assert.True(p.Second - p.First <= 0.15 + 1e-6));
        }

        Assert.All(x.Zip(x.Skip(1)), p => Assert.True(p.Second - p.First > 0.025));
        Assert.All(x, v => Assert.False(Math.Abs(v - 6) < column / 2 - 1e-6));
        // O meio do vão continua com o passo gravado, e os a mais têm a marca dos outros: a lista de ferros os soma.
        Assert.All(x.Zip(x.Skip(1)).Where(p => p.First > 1.5 && p.Second < 4), p => Assert.Equal(0.20, p.Second - p.First, 6));
        Assert.Contains(hoops, b => b.Lap);
        Assert.False(ConcreteMemberDesigner.BeamRebars(m, 1, forces)!.ThinLaps);
        Assert.Single(ConcreteMemberDesigner.BeamRebars(m, 1, forces)!.Bars.Where(b => b.Kind == Reacao.Codes.Concrete.RebarKind.Stirrup).Select(b => b.Mark).Distinct());
    }

    [Fact]
    public void ContinuousBeamBarsPassTheInnerSupportAndDeepBeamGetsSkinBars()
    {
        // Duas vigas 20 × 70 alinhadas (0–6 e 6–12 m): no nó do meio as barras que chegam a ele passam sem gancho e
        // entram ℓb no vizinho (18.3.2.4.1, emenda sobre o apoio); h > 60 cm leva pele nas duas faces (17.3.5.2.3).
        var m = new Reacao.Core.Model.StructuralModel();
        m.AddNode(1, 0, 0, 0);
        m.AddNode(2, 6, 0, 0);
        m.AddNode(3, 12, 0, 0);
        Reacao.Core.Model.Member Beam(int id, int a, int b) => new(id, m.GetNode(a), m.GetNode(b),
            Reacao.Catalogs.CoreAdapters.ToCoreSection(new Reacao.Catalogs.Sections.RectangleSection(0.20, 0.70)),
            Reacao.Catalogs.CoreAdapters.ToCoreMaterial(Reacao.Catalogs.Materials.Concrete.FromFck(30)))
        { Design = new Reacao.Core.Model.MemberDesign { Role = Reacao.Core.Model.MemberRole.Beam } };
        m.AddMember(Beam(1, 1, 2));
        m.AddMember(Beam(2, 2, 3));
        var stations = Enumerable.Range(0, 13).Select(i => 0.5 * i)
            .Select(x => new Reacao.Codes.Design.SectionForces(x, 0, 0, 20 * (3 - x), 0, 10 * x * (6 - x), 0)).ToArray();
        var r = ConcreteMemberDesigner.BeamRebars(m, 1, new Forces(stations))!;
        var longitudinal = r.Bars.Where(b => b.Kind == Reacao.Codes.Concrete.RebarKind.Longitudinal && b.Diameter > 0.0081).ToList();
        var through = longitudinal.Where(b => b.Points.Max(p => p.X) > 6).ToList();
        Assert.NotEmpty(through);
        foreach (var bar in through)
        {
            var lb = Anchorage.Basic(bar.Diameter, new ConcreteDesignParameters(30), 500_000, goodBond: bar.Points[0].Z < 0);
            Assert.Equal(6 + lb, bar.Points.Max(p => p.X), 9);
            Assert.Equal(bar.Points[^1].Z, bar.Points[^2].Z, 9); // sem gancho na ponta do apoio interno
        }

        // As do vão 2 que passam pelo nó 2 encostam nas do vão 1 (traspasse por contato, um φ para o meio): nenhuma
        // barra dos dois vãos ocupa o mesmo lugar onde se sobrepõem (achado do teste no Revit).
        var second = ConcreteMemberDesigner.BeamRebars(m, 2, new Forces(stations))!.Bars.Where(b => b.Kind == Reacao.Codes.Concrete.RebarKind.Longitudinal).ToList();
        foreach (var p in through)
            foreach (var q in second.Where(q => q.Points.Min(x => x.X) < p.Points.Max(x => x.X) - 1e-9))
                Assert.NotEqual(Seat(p), Seat(q));
        var lapped = second.First(q => q.Points.Min(x => x.X) < 6 - 1e-9 && Seat(q).Z == Seat(through[0]).Z);
        Assert.Equal(lapped.Diameter, Math.Abs(Seat(lapped).Y - through.Select(Seat).Where(t => t.Z == Seat(lapped).Z).MinBy(t => Math.Abs(t.Y - Seat(lapped).Y)).Y), 6);

        // Ponta de fora (nó 1, extremidade): continua com gancho nas barras de baixo que chegam ao apoio.
        Assert.Contains(longitudinal, b => b.Points[0].Z > b.Points[1].Z + 1e-6);

        var skin = r.Bars.Where(b => b.Kind == Reacao.Codes.Concrete.RebarKind.Longitudinal && Math.Abs(b.Diameter - 0.008) < 1e-9
            && Math.Abs(b.Points[0].Z) < 0.20).ToList();
        Assert.True(skin.Count >= 2 && skin.Count % 2 == 0);
        var perFace = skin.Count / 2 * Math.PI * 0.008 * 0.008 / 4;
        Assert.True(perFace >= 0.001 * 0.20 * 0.70 - 1e-12);
    }

    [Fact]
    public void Neighbour_spans_with_different_bars_share_the_slots_and_lap_in_contact()
    {
        // Duas vigas 20 × 60 alinhadas, em cima 4 φ10 no vão 1 e 3 φ16 no vão 2: as barras que passam o apoio entram ℓb no
        // vizinho. Cada vão com a própria grade punha a φ16 do meio entre duas φ10 de lá, a menos da folga de 18.3.2.2
        // (achado do prédio de Paiva). Com a grade da corrida, cada uma encosta numa barra do vizinho ou cai livre.
        var m = new Reacao.Core.Model.StructuralModel();
        m.AddNode(1, 0, 0, 0);
        m.AddNode(2, 5, 0, 0);
        m.AddNode(3, 10, 0, 0);
        Reacao.Core.Model.Member Beam(int id, int a, int b) => new(id, m.GetNode(a), m.GetNode(b),
            Reacao.Catalogs.CoreAdapters.ToCoreSection(new Reacao.Catalogs.Sections.RectangleSection(0.20, 0.60)),
            Reacao.Catalogs.CoreAdapters.ToCoreMaterial(Reacao.Catalogs.Materials.Concrete.FromFck(30)))
        { Design = new Reacao.Core.Model.MemberDesign { Role = Reacao.Core.Model.MemberRole.Beam } };
        m.AddMember(Beam(1, 1, 2));
        m.AddMember(Beam(2, 2, 3));
        m.Reinforcements = [new(1) { Top = new(4, 0.010), Bottom = new(2, 0.010) }, new(2) { Top = new(3, 0.016), Bottom = new(2, 0.010) }];
        var stations = Enumerable.Range(0, 11).Select(i => 0.5 * i)
            .Select(x => new Reacao.Codes.Design.SectionForces(x, 0, 0, 20 * (2.5 - x), 0, 10 * x * (5 - x) - 40, 0)).ToArray();
        var forces = new Forces(stations);
        Assert.DoesNotContain(ConcreteMemberDesigner.SpacingIssues(m, forces), i => i.Member != i.OtherMember);
    }

    [Fact]
    public void Bars_do_not_pass_into_a_narrower_neighbour()
    {
        // Vigas alinhadas de 24 e 20 cm: a barra da mais larga que entrasse ℓb na mais estreita não cabe na grade dela (a de
        // canto fica fora da gaiola; prédio de Paiva, ~190 encontros). Cada uma para no apoio, como apoio extremo.
        var m = new Reacao.Core.Model.StructuralModel();
        m.AddNode(1, 0, 0, 0);
        m.AddNode(2, 5, 0, 0);
        m.AddNode(3, 10, 0, 0);
        var concrete = Reacao.Catalogs.CoreAdapters.ToCoreMaterial(Reacao.Catalogs.Materials.Concrete.FromFck(30));
        Reacao.Core.Model.Member Beam(int id, int a, int b, double width) => new(id, m.GetNode(a), m.GetNode(b),
            Reacao.Catalogs.CoreAdapters.ToCoreSection(new Reacao.Catalogs.Sections.RectangleSection(width, 0.60)), concrete)
        { Design = new Reacao.Core.Model.MemberDesign { Role = Reacao.Core.Model.MemberRole.Beam } };
        m.AddMember(Beam(1, 1, 2, 0.24));
        m.AddMember(Beam(2, 2, 3, 0.20));
        var stations = Enumerable.Range(0, 11).Select(i => 0.5 * i)
            .Select(x => new Reacao.Codes.Design.SectionForces(x, 0, 0, 20 * (2.5 - x), 0, 10 * x * (5 - x) - 40, 0)).ToArray();
        var forces = new Forces(stations);
        Assert.All(ConcreteMemberDesigner.BeamRebars(m, 1, forces)!.Bars.SelectMany(b => b.Points), p => Assert.InRange(p.X, -1e-9, 5 + 1e-9));
        Assert.All(ConcreteMemberDesigner.BeamRebars(m, 2, forces)!.Bars.SelectMany(b => b.Points), p => Assert.InRange(p.X, 5 - 1e-9, 10 + 1e-9));
        Assert.DoesNotContain(ConcreteMemberDesigner.SpacingIssues(m, forces), i => i.Member != i.OtherMember);
    }

    [Fact]
    public void Bars_pass_outside_the_hook_bend_of_the_crossing_beam()
    {
        // Vigas 15 × 40 no mesmo nível: a de X termina num pilar 15 × 15, e a de Y passa por ele. A barra de canto da de Y, um φ acima
        // da de X, ficava encostada na perna do gancho dela, dentro da curva de raio 2,5 φ (NBR 6118:2023, Tabela 9.1): 3,7 mm com φ 8.
        var m = new Reacao.Core.Model.StructuralModel();
        var concrete = Reacao.Catalogs.CoreAdapters.ToCoreMaterial(Reacao.Catalogs.Materials.Concrete.FromFck(30));
        Reacao.Core.Model.Section Rect(double b, double h) => Reacao.Catalogs.CoreAdapters.ToCoreSection(new Reacao.Catalogs.Sections.RectangleSection(b, h));
        foreach (var (i, x, y) in new[] { (1, 0.0, 0.0), (2, 4, 0), (3, 0, -4), (4, 0, 4) })
        {
            m.AddNode(i, x, y, 0);
            m.AddNode(10 + i, x, y, 3);
            m.AddMember(new(10 + i, m.GetNode(i), m.GetNode(10 + i), Rect(0.15, 0.15), concrete) { Design = new() { Role = Reacao.Core.Model.MemberRole.Column } });
        }

        foreach (var (id, a, b) in new[] { (1, 11, 12), (2, 13, 11), (3, 11, 14) })
            m.AddMember(new(id, m.GetNode(a), m.GetNode(b), Rect(0.15, 0.40), concrete) { Design = new() { Role = Reacao.Core.Model.MemberRole.Beam } });
        m.Reinforcements = [.. Enumerable.Range(1, 3).Select(i => new Reacao.Core.Model.MemberReinforcement(i) { Bottom = new(2, 0.008), Top = new(2, 0.008) })];
        var forces = new SpanForces((id, x) => id < 10 ? (10 - 5 * x, 10 * x - 2.5 * x * x - 5) : (0, 0), id => id < 10 ? 4 : 3);
        Assert.DoesNotContain(ConcreteMemberDesigner.BarClashes(m, forces), c => c.OtherMember < 10);
        Assert.Empty(ConcreteMemberDesigner.SpacingIssues(m, forces));
    }

    [Theory]
    [InlineData(0)]
    [InlineData(0.03)] // faces de fora alinhadas
    public void Bars_of_the_narrower_beam_run_straight_into_the_wider_one_when_the_hook_is_not_enough(double shift)
    {
        // Viga 14 × 35 que segue numa 20 × 50, topos no mesmo nível, com um pilar de 20 cm entre as duas. No pilar a barra de cima
        // tem 0,20 − 0,03 − φ e a perna do gancho, que não chegam a ℓb,nec (NBR 6118:2023, 9.4.2.5); reta, da face de dentro, ela
        // tem o vão todo da vizinha, e o canto dela cabe na gaiola de 20 cm. As da mais larga continuam parando no pilar.
        var m = new Reacao.Core.Model.StructuralModel();
        var concrete = Reacao.Catalogs.CoreAdapters.ToCoreMaterial(Reacao.Catalogs.Materials.Concrete.FromFck(30));
        Reacao.Core.Model.Section Rect(double b, double h) => Reacao.Catalogs.CoreAdapters.ToCoreSection(new Reacao.Catalogs.Sections.RectangleSection(b, h));
        for (var i = 0; i < 3; i++)
        {
            m.AddNode(1 + i, 4 * i, 0, 0);
            m.AddNode(11 + i, 4 * i, 0, 3);
            m.AddMember(new(10 + i, m.GetNode(1 + i), m.GetNode(11 + i), Rect(0.20, 0.20), concrete) { Design = new() { Role = Reacao.Core.Model.MemberRole.Column } });
        }

        Reacao.Core.Model.Member Beam(int id, double b, double h, double y) => new(id, m.GetNode(10 + id), m.GetNode(11 + id), Rect(b, h), concrete)
        {
            Design = new() { Role = Reacao.Core.Model.MemberRole.Beam },
            Placement = new() { Point = Reacao.Core.Model.InsertionPoint.TopCenter, GlobalOffsetAtStart = new(0, y, 0), GlobalOffsetAtEnd = new(0, y, 0) },
        };
        m.AddMember(Beam(1, 0.14, 0.35, shift));
        m.AddMember(Beam(2, 0.20, 0.50, 0));
        m.Reinforcements = [new(1) { Bottom = new(2, 0.0125), Top = new(2, 0.016) }, new(2) { Bottom = new(2, 0.0125), Top = new(3, 0.0125) }];
        var forces = new SpanForces((id, x) => id == 1 ? (8 - 8 * x, 8 * x - 4 * x * x) : id == 2 ? (16 - 4 * x, -32 + 16 * x - 2 * x * x) : (0, 0), id => id < 10 ? 4 : 3);

        var d = ConcreteMemberDesigner.DetailBeam(m, 1, forces)!;
        var top = d.Result.Checks.Where(c => c.Id == "ANCORAGEM_APOIO_SUPERIOR").ToList();
        Assert.All(top, c => Assert.True(c.Ok, $"{c.Required} > {c.Provided}"));
        Assert.Contains(top, c => c.Title.Contains("outra seção"));
        var lb = Anchorage.Basic(0.016, new ConcreteDesignParameters(30), goodBond: false);
        var past = d.Result.Bars.Where(b => !b.Bottom && b.End > 4 + 0.11).ToList();
        Assert.NotEmpty(past);
        Assert.All(past, b => Assert.False(b.HookEnd));
        Assert.All(past, b => Assert.Equal(4 + lb, b.End, 9));

        // As barras montadas seguem retas até lá, sem tocar nas da vizinha; as da vizinha não entram na de 14 cm.
        double Far(int id, bool last) => ConcreteMemberDesigner.BeamRebars(m, id, forces)!.Bars.Where(b => b.Kind == Reacao.Codes.Concrete.RebarKind.Longitudinal)
            .SelectMany(b => b.Points).Select(p => (double)p.X).Aggregate((a, b) => last ? Math.Max(a, b) : Math.Min(a, b));
        Assert.True(Far(1, true) >= 4 + lb - 1e-6);
        Assert.True(Far(2, false) >= 4 - 0.10);
        Assert.DoesNotContain(ConcreteMemberDesigner.SpacingIssues(m, forces), i => i.Member != i.OtherMember);

        // Sem a vizinha, a mesma viga reprova na ancoragem com as φ 16 adotadas; a automática escolhe a bitola que ancora, de ℓb menor (9.4.2.4).
        m.RemoveMember(2);
        bool Loose(ConcreteBeamDetail x) => x.Result.Checks.Any(c => c.Id == "ANCORAGEM_APOIO_SUPERIOR" && !c.Ok);
        Assert.True(Loose(ConcreteMemberDesigner.DetailBeam(m, 1, forces, top: new(2, 0.016))!));
        var free = ConcreteMemberDesigner.DetailBeam(m, 1, forces)!;
        Assert.False(Loose(free));
        Assert.True(free.Top!.Diameter < 0.016);

        // Sem bitola mais fina para escolher, mais barras da mesma baixam a tensão e o ℓb,nec (9.4.2.5); a escolhida pelo engenheiro fica como está.
        m.SetDesignCriterion(new("Só φ 16", Reacao.Core.Model.MaterialKind.CastInPlaceConcrete, new() { Role = Reacao.Core.Model.MemberRole.Beam })
            { Options = new Dictionary<string, string> { [ConcreteCriteriaKeys.BarDiameters] = "16" } });
        m.RemoveMember(1);
        m.AddMember(new(1, m.GetNode(11), m.GetNode(12), Rect(0.14, 0.35), concrete) { Design = new() { Role = Reacao.Core.Model.MemberRole.Beam }, Criterion = new("Só φ 16") });
        var more = ConcreteMemberDesigner.DetailBeam(m, 1, forces)!;
        Assert.False(Loose(more));
        Assert.Equal((0.016, 3), (more.Top!.Diameter, more.Top.Count));
        Assert.True(Loose(ConcreteMemberDesigner.DetailBeam(m, 1, forces, top: new(2, 0.016))!));
    }

    [Fact]
    public void Every_stirrup_corner_keeps_a_bar_and_bars_do_not_run_as_a_bundle()
    {
        // Dois vãos de 4 m e uma viga chegando em cada pilar, todas 20 × 40 em pilar 20 × 20, com φ 16. Para fugir das barras do
        // pilar, a busca deixava o canto de baixo da viga 22 vazio (barra a 77 mm dele) e juntava a barra de baixo de um vão com a do outro
        // por 4,58 m, mais que qualquer emenda. A torção pede uma barra em cada vértice do estribo (NBR 6118:2023, 18.3.4).
        var m = new Reacao.Core.Model.StructuralModel();
        var concrete = Reacao.Catalogs.CoreAdapters.ToCoreMaterial(Reacao.Catalogs.Materials.Concrete.FromFck(30));
        void Add(int id, int a, int b, double height, Reacao.Core.Model.MemberRole role) => m.AddMember(new(id, m.GetNode(a), m.GetNode(b),
            Reacao.Catalogs.CoreAdapters.ToCoreSection(new Reacao.Catalogs.Sections.RectangleSection(0.20, height)), concrete) { Design = new() { Role = role } });
        for (var i = 0; i < 3; i++)
        {
            m.AddNode(1 + i, 4 * i, 0, 0);
            m.AddNode(11 + i, 4 * i, 0, 3);
            m.AddNode(21 + i, 4 * i, 4, 3);
            Add(10 + i, 1 + i, 11 + i, 0.20, Reacao.Core.Model.MemberRole.Column);
            Add(20 + i, 11 + i, 21 + i, 0.40, Reacao.Core.Model.MemberRole.Beam);
        }

        Add(1, 11, 12, 0.40, Reacao.Core.Model.MemberRole.Beam);
        Add(2, 12, 13, 0.40, Reacao.Core.Model.MemberRole.Beam);
        m.Reinforcements = [new(1) { Bottom = new(2, 0.016), Top = new(3, 0.016) }, new(2) { Bottom = new(3, 0.016), Top = new(2, 0.016) }];
        var forces = new SpanForces((id, x) => id == 1 ? (8 - 8 * x, 8 * x - 4 * x * x) : id == 2 ? (16 - 4 * x, -32 + 16 * x - 2 * x * x)
            : id >= 20 ? (8 - 4 * x, 8 * x - 2 * x * x) : (0, 0), id => id is < 10 or >= 20 ? 4 : 3);

        foreach (var id in new[] { 1, 2, 20, 21, 22 })
        {
            // Todas partem do eixo da viga: y transversal, na horizontal, a partir do nó inicial.
            var along = id < 10;
            var start = m.GetMember(id).StartPoint;
            (double S, double Y, double Z) Local(Reacao.Core.Model.Vector3 p) => along ? (p.X - start.X, p.Y, p.Z) : (p.Y, p.X - start.X, p.Z);
            var rebars = ConcreteMemberDesigner.BeamRebars(m, id, forces)!.Bars;
            var stirrup = rebars.First(b => b.Kind == Reacao.Codes.Concrete.RebarKind.Stirrup).Points.Select(Local).ToList();
            var middle = (stirrup.Min(p => p.Z) + stirrup.Max(p => p.Z)) / 2;
            var straight = new[] { 1, 2, 20, 21, 22 }.Where(o => o == id || along && o < 10).SelectMany(o => ConcreteMemberDesigner.BeamRebars(m, o, forces)!.Bars)
                .Where(b => b.Kind == Reacao.Codes.Concrete.RebarKind.Longitudinal).SelectMany(b => b.Points.Select(Local).ToList() is var p ? p.Zip(p.Skip(1)) : [])
                .Where(p => Math.Abs(p.First.S - p.Second.S) > 0.5).ToList();
            foreach (var bottom in new[] { true, false })
                foreach (var corner in new[] { stirrup.Min(p => p.Y), stirrup.Max(p => p.Y) })
                {
                    var here = straight.Where(p => p.First.Z < middle == bottom && Math.Min(p.First.S, p.Second.S) < 2 && Math.Max(p.First.S, p.Second.S) > 2).ToList();
                    Assert.InRange(here.Min(p => Math.Abs(p.First.Y - corner)), 0, 0.050);
                }

            for (var i = 0; i < straight.Count; i++)
                for (var j = i + 1; j < straight.Count; j++)
                {
                    var ((a, b), (c, d)) = (straight[i], straight[j]);
                    var together = Math.Min(Math.Max(a.S, b.S), Math.Max(c.S, d.S)) - Math.Max(Math.Min(a.S, b.S), Math.Min(c.S, d.S));
                    Assert.True(together < 130 * 0.016 || Math.Sqrt(Math.Pow(a.Y - c.Y, 2) + Math.Pow(a.Z - c.Z, 2)) > 0.018, $"viga {id}: {together:0.00} m encostadas");
                }
        }
    }

    [Fact]
    public void Long_bars_of_aligned_beams_do_not_end_up_in_the_same_place()
    {
        // Balanço de 14 × 35 que segue por vigas de 20 × 50 e outra de 14 × 35, com φ 8, um pilar 20 × 35 de 12 φ 16 no caminho e vigas
        // chegando de lado. A barra de cima do balanço e a da viga seguinte iam uma dentro da outra por 4,96 m; duas barras
        // correm encostadas ou à folga de máx(20 mm, φ, 1,2 dmáx) (NBR 6118:2023, 18.3.2.2).
        var m = new Reacao.Core.Model.StructuralModel();
        var concrete = Reacao.Catalogs.CoreAdapters.ToCoreMaterial(Reacao.Catalogs.Materials.Concrete.FromFck(30));
        Reacao.Core.Model.Section Rect(double b, double h) => Reacao.Catalogs.CoreAdapters.ToCoreSection(new Reacao.Catalogs.Sections.RectangleSection(b, h));
        m.SetDesignCriterion(new("Viga", Reacao.Core.Model.MaterialKind.CastInPlaceConcrete, new() { Role = Reacao.Core.Model.MemberRole.Beam })
        {
            Options = new Dictionary<string, string> { ["concrete.barDiameters"] = "8", ["concrete.exposure"] = "2" },
        });
        double[] spans = [1.3, 3.5, 0.75, 2.0], at = [0, 1.3, 4.8, 5.55, 7.55];
        for (var i = 0; i < 5; i++)
            m.AddNode(11 + i, 0, at[i], 3);
        void Beam(int id, int from, int to, double b, double h, Reacao.Core.Model.Vector3 shift = default) => m.AddMember(new(id, m.GetNode(from), m.GetNode(to), Rect(b, h), concrete)
        {
            Design = new() { Role = Reacao.Core.Model.MemberRole.Beam }, Criterion = new("Viga"),
            Placement = new() { Point = Reacao.Core.Model.InsertionPoint.TopCenter, GlobalOffsetAtStart = shift, GlobalOffsetAtEnd = shift },
        });
        Beam(1, 11, 12, 0.14, 0.35, new(-0.03, 0, 0));
        Beam(2, 12, 13, 0.20, 0.50);
        Beam(3, 13, 14, 0.20, 0.50);
        Beam(4, 14, 15, 0.14, 0.35, new(-0.03, 0, 0));
        foreach (var (id, node, length, b, h) in new[] { (12, 12, 6.0, 0.20, 0.50), (13, 13, 3.6, 0.20, 0.50), (15, 15, 2.5, 0.14, 0.35) })
        {
            m.AddNode(10 + id, length, m.GetNode(node).Y, 3);
            Beam(id, node, 10 + id, b, h, b < 0.2 ? new(0, -0.03, 0) : default);
        }

        void Column(int id, int top, double b, double h, double shift) => m.AddMember(new(id, m.AddNode(id - 20, 0, m.GetNode(top).Y, 0), m.GetNode(top), Rect(b, h), concrete)
        {
            RollAngle = shift > 0 ? Math.PI / 2 : 0, Design = new() { Role = Reacao.Core.Model.MemberRole.Column },
            Placement = new() { GlobalOffsetAtStart = new(0, shift, 0), GlobalOffsetAtEnd = new(0, shift, 0) },
        });
        Column(22, 12, 0.20, 0.35, 0.075);
        Column(24, 14, 0.20, 0.20, 0);
        m.Reinforcements = [new(22) { Longitudinal = new(12, 0.016) }, new(24) { Longitudinal = new(6, 0.010) }];
        var forces = new SpanForces((id, x) => id switch
        {
            1 => (-4.785 * x, -2.398 * x * x),
            2 => (18.7 - 6.71 * x, -7.15 + 18.7 * x - 3.355 * x * x),
            3 => (-51.37 - 6.05 * x, 18.7 - 51.37 * x),
            4 => (14.96 - 4.785 * x, -16.39 + 14.96 * x - 2.398 * x * x),
            12 => (72.49 - 22.88 * x, -49.5 + 72.49 * x - 11.44 * x * x),
            13 => (49.17 - 15.4 * x, -9.9 + 49.17 * x - 7.7 * x * x),
            15 => (-7.37 - 7.7 * x, 8.36 - 0.33 * x - 4.07 * x * x),
            _ => (0, 0),
        }, id => id switch { <= 4 => spans[id - 1], 12 => 6, 13 => 3.6, 15 => 2.5, _ => 3 });

        Assert.Empty(ConcreteMemberDesigner.SpacingIssues(m, forces).Select(i => i.Message));
    }

    [Fact]
    public void Hangers_fill_the_stirrup_corners_the_main_bars_leave_empty()
    {
        // Viga em Y, 20 × 50, cruzada nos dois pilares de 20 × 20 por vigas em X de dois vãos com 3 φ 25 em cima e embaixo: as barras dela
        // passam por dentro das duas camadas de X, uma de cada vão, e saem do canto do estribo no vão inteiro. Cada vértice pede uma barra (NBR 6118:2023, 18.3.4): porta-estribo
        // reto, de face a face dos pilares (4 − 0,20 m), sem apertar as outras (18.3.2.2). As de X, por fora, ficam como estavam.
        var m = new Reacao.Core.Model.StructuralModel();
        var concrete = Reacao.Catalogs.CoreAdapters.ToCoreMaterial(Reacao.Catalogs.Materials.Concrete.FromFck(30));
        void Add(int id, int a, int b, double height, Reacao.Core.Model.MemberRole role) => m.AddMember(new(id, m.GetNode(a), m.GetNode(b),
            Reacao.Catalogs.CoreAdapters.ToCoreSection(new Reacao.Catalogs.Sections.RectangleSection(0.20, height)), concrete) { Design = new() { Role = role } });
        foreach (var i in new[] { 0, 1 })
        {
            m.AddNode(1 + i, 0, 4 * i, 0);
            m.AddNode(11 + i, 0, 4 * i, 3);
            m.AddNode(21 + i, 4, 4 * i, 3);
            m.AddNode(31 + i, -4, 4 * i, 3);
            Add(10 + i, 1 + i, 11 + i, 0.20, Reacao.Core.Model.MemberRole.Column);
            Add(20 + i, 11 + i, 21 + i, 0.50, Reacao.Core.Model.MemberRole.Beam);
            Add(30 + i, 31 + i, 11 + i, 0.50, Reacao.Core.Model.MemberRole.Beam);
        }

        Add(1, 11, 12, 0.50, Reacao.Core.Model.MemberRole.Beam);
        m.Reinforcements = [new(1) { Bottom = new(2, 0.0125), Top = new(2, 0.0125) }, .. new[] { 20, 21, 30, 31 }.Select(i => new Reacao.Core.Model.MemberReinforcement(i) { Bottom = new(3, 0.025), Top = new(3, 0.025) })];
        var forces = new SpanForces((id, x) => id == 1 || id >= 20 ? (20 - 10 * x, -10 + 20 * x - 5 * x * x) : (0, 0), id => id is 1 or >= 20 ? 4 : 3);

        List<RebarPlacement> Hangers(int id) => ConcreteMemberDesigner.BeamRebars(m, id, forces)!.Bars is var bars && int.Parse(bars.First(b => b.Kind == RebarKind.Stirrup).Mark[1..]) is var stirrups
            ? [.. bars.Where(b => b.Mark == $"N{stirrups + 3}")] : [];
        var hangers = Hangers(1);
        Assert.Equal(4, hangers.Count);
        Assert.All(hangers, b => Assert.Equal((2, 0.008, 3.80), (b.Points.Count, b.Diameter, Math.Round((b.Points[1] - b.Points[0]).Length, 6))));
        var stirrup = ConcreteMemberDesigner.BeamRebars(m, 1, forces)!.Bars.First(b => b.Kind == RebarKind.Stirrup);
        Assert.All(stirrup.Points, p => Assert.Contains(hangers, b => Math.Abs(b.Points[0].X - p.X) < 0.01 && Math.Abs(b.Points[0].Z - p.Z) < 0.01));
        Assert.Empty(Hangers(20));
        Assert.Empty(ConcreteMemberDesigner.SpacingIssues(m, forces));
        Assert.DoesNotContain(ConcreteMemberDesigner.BarClashes(m, forces), c => c.Member == 1 && c.Mark == hangers[0].Mark || c.OtherMember == 1 && c.OtherMark == hangers[0].Mark);
    }

    [Theory]
    [InlineData(0.20, 4, 0.0125)]
    [InlineData(0.25, 4, 0.010)]
    [InlineData(0.25, 8, 0.010)]
    public void Equal_bars_of_one_mark_have_one_length(double side, int count, double phi)
    {
        // Viga de 12 × 35 e 1,90 m entre dois pilares, 2 φ 8 em cima e embaixo: o gancho de uma das barras recuava 3 cm em cada
        // ponta para passar das barras do pilar e a gêmea não, e a lista saía com duas linhas da mesma marca (212 e 218 cm).
        var m = new Reacao.Core.Model.StructuralModel();
        var concrete = Reacao.Catalogs.CoreAdapters.ToCoreMaterial(Reacao.Catalogs.Materials.Concrete.FromFck(30));
        void Add(int id, int a, int b, double breadth, double height, Reacao.Core.Model.MemberRole role) => m.AddMember(new(id, m.GetNode(a), m.GetNode(b),
            Reacao.Catalogs.CoreAdapters.ToCoreSection(new Reacao.Catalogs.Sections.RectangleSection(breadth, height)), concrete) { Design = new() { Role = role } });
        foreach (var i in new[] { 0, 1 })
        {
            m.AddNode(1 + i, 1.9 * i, 0, 0);
            m.AddNode(11 + i, 1.9 * i, 0, 3);
            Add(10 + i, 1 + i, 11 + i, side, side, Reacao.Core.Model.MemberRole.Column);
        }

        Add(1, 11, 12, 0.12, 0.35, Reacao.Core.Model.MemberRole.Beam);
        m.Reinforcements = [new(1) { Bottom = new(2, 0.008), Top = new(2, 0.008) }, .. new[] { 10, 11 }.Select(i => new Reacao.Core.Model.MemberReinforcement(i) { Longitudinal = new(count, phi) })];
        var forces = new SpanForces((id, x) => id < 10 ? (9.5 - 10 * x, -3 + 9.5 * x - 5 * x * x) : (0, 0), id => id < 10 ? 1.9 : 3);

        var bars = ConcreteMemberDesigner.BeamRebars(m, 1, forces)!.Bars.Where(b => b.Kind == RebarKind.Longitudinal).ToList();
        Assert.All(bars.GroupBy(b => b.Mark), g => Assert.Single(g.Select(b => Math.Round(b.Points.Zip(b.Points.Skip(1), (p, q) => (q - p).Length).Sum(), 3)).Distinct()));
        Assert.Empty(ConcreteMemberDesigner.SpacingIssues(m, forces));
    }

    [Theory]
    [InlineData(0)]
    [InlineData(0.03)]
    [InlineData(-0.03)]
    public void Top_bars_beside_the_column_bars_have_one_length(double offset)
    {
        // Viga de 14 × 35 e 2,50 m, entre pilares de 20 × 20 com 4 φ 10 que seguem para cima, centrada ou 3 cm fora do eixo: 2 φ 8 em
        // cima saíam em duas linhas da mesma marca, com 6 cm de diferença no trecho reto e o mesmo comprimento.
        var m = new Reacao.Core.Model.StructuralModel();
        var concrete = Reacao.Catalogs.CoreAdapters.ToCoreMaterial(Reacao.Catalogs.Materials.Concrete.FromFck(30));
        Reacao.Core.Model.Section Rect(double b, double h) => Reacao.Catalogs.CoreAdapters.ToCoreSection(new Reacao.Catalogs.Sections.RectangleSection(b, h));
        foreach (var i in new[] { 0, 1 })
        {
            m.AddNode(1 + i, 2.5 * i, 0, 0);
            m.AddNode(11 + i, 2.5 * i, 0, 3);
            m.AddNode(21 + i, 2.5 * i, 0, 6);
            m.AddMember(new(10 + i, m.GetNode(1 + i), m.GetNode(11 + i), Rect(0.20, 0.20), concrete) { Design = new() { Role = Reacao.Core.Model.MemberRole.Column } });
            m.AddMember(new(20 + i, m.GetNode(11 + i), m.GetNode(21 + i), Rect(0.20, 0.20), concrete) { Design = new() { Role = Reacao.Core.Model.MemberRole.Column } });
        }

        m.AddMember(new(1, m.GetNode(11), m.GetNode(12), Rect(0.14, 0.35), concrete)
        {
            Design = new() { Role = Reacao.Core.Model.MemberRole.Beam },
            Placement = new() { GlobalOffsetAtStart = new(0, offset, 0), GlobalOffsetAtEnd = new(0, offset, 0) },
        });
        m.Reinforcements = [new(1) { Bottom = new(2, 0.008), Top = new(2, 0.008) }, .. new[] { 10, 11, 20, 21 }.Select(i => new Reacao.Core.Model.MemberReinforcement(i) { Longitudinal = new(4, 0.010) })];
        var forces = new SpanForces((id, x) => id < 10 ? (12.5 - 10 * x, -12 + 12.5 * x - 5 * x * x) : (0, 0), id => id < 10 ? 2.5 : 3);

        var shown = ConcreteMemberDesigner.SteelAlong(m, 1, forces)!.Bars;
        Assert.Equal([(false, 2), (true, 2)], shown.Select(b => (b.Bottom, b.Quantity)).Order());
        Assert.Empty(ConcreteMemberDesigner.SpacingIssues(m, forces));
        Assert.Empty(ConcreteMemberDesigner.BarClashes(m, forces));
    }

    // Duas vigas em linha de 50 cm de altura, vãos de 4 m, pilares da largura delas por 20 cm.
    private static (Reacao.Core.Model.StructuralModel Model, SpanForces Forces) TwoSpans(double width, int legs, double phi1, double phi2, string? groupAreaRatio = null, double span = 4, bool reversed = false)
    {
        var m = new Reacao.Core.Model.StructuralModel();
        var concrete = Reacao.Catalogs.CoreAdapters.ToCoreMaterial(Reacao.Catalogs.Materials.Concrete.FromFck(30));
        void Add(int id, int a, int b, double height, Reacao.Core.Model.MemberRole role) => m.AddMember(new(id, m.GetNode(a), m.GetNode(b),
            Reacao.Catalogs.CoreAdapters.ToCoreSection(new Reacao.Catalogs.Sections.RectangleSection(width, height)), concrete) { Design = new() { Role = role }, Criterion = role == Reacao.Core.Model.MemberRole.Beam && groupAreaRatio is not null ? new("Concreto, viga") : null });
        if (groupAreaRatio is not null)
            m.SetDesignCriterion(new("Concreto, viga", Reacao.Core.Model.MaterialKind.CastInPlaceConcrete, new() { Role = Reacao.Core.Model.MemberRole.Beam })
                { Options = new Dictionary<string, string> { [ConcreteCriteriaKeys.GroupAreaRatio] = groupAreaRatio } });
        foreach (var i in new[] { 0, 1, 2 })
        {
            m.AddNode(1 + i, span * i, 0, 0);
            m.AddNode(11 + i, span * i, 0, 3);
            Add(10 + i, 1 + i, 11 + i, 0.20, Reacao.Core.Model.MemberRole.Column);
        }

        Add(1, 11, 12, 0.50, Reacao.Core.Model.MemberRole.Beam);
        Add(2, reversed ? 13 : 12, reversed ? 12 : 13, 0.50, Reacao.Core.Model.MemberRole.Beam);
        m.Reinforcements = [new(1) { Bottom = new(legs, phi1), Top = new(legs, phi1), Stirrups = new(0.005, 0.15, legs) }, new(2) { Bottom = new(legs, phi2), Top = new(legs, phi2), Stirrups = new(0.005, 0.15, legs) }];
        return (m, new SpanForces((id, x) => id < 10 ? (5 * span - 10 * x, -10 + 5 * span * x - 5 * x * x) : (0, 0), id => id < 10 ? span : 3));
    }

    [Theory]
    [InlineData(0.20, 0.0125, 0.0125)] // Mesma bitola: o par corre os dois vãos (8,20 m) sem emenda no pilar do meio.
    [InlineData(0.12, 0.0125, 0.020)] // As quatro não cabem no apoio: viram duas, na bitola maior. Antes só uma do par virava.
    public void Corner_pair_runs_through_the_spans_with_two_equal_bars(double width, double phi1, double phi2)
    {
        // Cada canto do estribo leva uma barra (NBR 6118:2023, 18.3.4), e as duas saem iguais, numa posição só, até a barra comercial de 12 m
        // (Bastos, "Vigas de concreto armado", UNESP: a mesma armadura negativa serve aos dois vãos vizinhos do apoio).
        var (m, forces) = TwoSpans(width, 2, phi1, phi2);
        var bars = new[] { 1, 2 }.SelectMany(id => ConcreteMemberDesigner.BeamRebars(m, id, forces)!.Bars.Where(b => b.Kind == RebarKind.Longitudinal).Select(b => (id, Bar: b))).ToList();
        foreach (var top in new[] { false, true })
        {
            // As que passam pelo meio dos dois vãos (x = 2 e x = 6), em cima ou embaixo.
            var through = bars.Where(b => b.Bar.Points.Min(p => p.X) < 2 && b.Bar.Points.Max(p => p.X) > 6 && b.Bar.Points.Average(p => p.Z) > 3 == top).ToList();
            Assert.Equal(2, through.Count);
            Assert.Single(through.Select(b => (b.id, b.Bar.Mark, b.Bar.Diameter, Math.Round(ConcreteMemberDesigner.BarLength(b.Bar), 3))).Distinct());
            Assert.Equal(Math.Max(phi1, phi2), through[0].Bar.Diameter, 9);
            Assert.InRange(ConcreteMemberDesigner.BarLength(through[0].Bar), 8, 12);
        }

        Assert.Empty(ConcreteMemberDesigner.SpacingIssues(m, forces));
    }

    [Fact]
    public void Wide_band_beam_of_many_thin_bars_is_arranged_in_reasonable_time()
    {
        // Viga-faixa de 60 cm com dois vãos de 8 m e só φ 12,5: as barras dos apoios enchem mais de uma camada. O tempo se compara com o da
        // metade da largura, com metade do esforço, na mesma hora: refazer o custo de todas as barras a cada uma posta o levava a 14 vezes; hoje, 2.
        _ = Arrange(0.5);
        var (narrow, few) = Arrange(1.0);
        var (wide, many) = Arrange(2.0);
        Assert.True(many > 1.8 * few, $"{many} barras contra {few}");
        Assert.True(wide < 7 * narrow + 1, $"{wide:0.0} s contra {narrow:0.0} s");

        static (double Seconds, int Bars) Arrange(double width)
        {
            var m = new Reacao.Core.Model.StructuralModel();
            var concrete = Reacao.Catalogs.CoreAdapters.ToCoreMaterial(Reacao.Catalogs.Materials.Concrete.FromFck(30));
            Reacao.Core.Model.Section Rect(double b, double h) => Reacao.Catalogs.CoreAdapters.ToCoreSection(new Reacao.Catalogs.Sections.RectangleSection(b, h));
            m.SetDesignCriterion(new("Viga", Reacao.Core.Model.MaterialKind.CastInPlaceConcrete, new() { Role = Reacao.Core.Model.MemberRole.Beam })
            {
                Options = new Dictionary<string, string> { ["concrete.barDiameters"] = "12.5" },
            });
            for (var i = 0; i < 3; i++)
            {
                m.AddNode(1 + i, 8 * i, 0, 3);
                m.AddMember(new(11 + i, m.AddNode(11 + i, 8 * i, 0, 0), m.GetNode(1 + i), Rect(0.40, 0.40), concrete) { Design = new() { Role = Reacao.Core.Model.MemberRole.Column } });
            }

            for (var i = 1; i <= 2; i++)
                m.AddMember(new(i, m.GetNode(i), m.GetNode(i + 1), Rect(width, 0.60), concrete) { Design = new() { Role = Reacao.Core.Model.MemberRole.Beam }, Criterion = new("Viga") });
            m.Reinforcements = [.. Enumerable.Range(11, 3).Select(id => new Reacao.Core.Model.MemberReinforcement(id) { Longitudinal = new(8, 0.016) })];
            var q = 170 * width;
            var forces = new SpanForces((id, x) => id switch
            {
                1 => (3 * q - q * x, 3 * q * x - q * x * x / 2), // no apoio do meio, −q·8²/8
                2 => (5 * q - q * x, -8 * q + 5 * q * x - q * x * x / 2),
                _ => (0, 0),
            }, id => id <= 2 ? 8 : 3);
            var clock = System.Diagnostics.Stopwatch.StartNew();
            _ = ConcreteMemberDesigner.SpacingIssues(m, forces);
            return (clock.Elapsed.TotalSeconds, new[] { 1, 2 }.Sum(id => ConcreteMemberDesigner.BeamRebars(m, id, forces)!.Bars.Where(b => b.Kind == RebarKind.Longitudinal).Sum(b => b.Count)));
        }
    }

    [Theory]
    [InlineData(0.010, 0.0125, null, true)] // Relação 1,56: um par só, de φ 12,5.
    [InlineData(0.0125, 0.020, null, true)] // 2,56.
    [InlineData(0.010, 0.020, null, false)] // 4: cada vão com a sua bitola.
    [InlineData(0.010, 0.0125, "1", false)] // Opção em 1: só bitolas iguais.
    public void Top_pairs_of_close_diameters_become_one_of_the_larger(double phi1, double phi2, string? ratio, bool joined)
    {
        // "Agrupar bitolas com relação de área menor que" 3, das negativas das vigas no Eberick: a barra unida fica na bitola maior
        // (suporte.altoqi.com.br, artigo 115003585633). Embaixo cada vão segue com a sua.
        var (m, forces) = TwoSpans(0.20, 2, phi1, phi2, ratio);
        var bars = new[] { 1, 2 }.SelectMany(id => ConcreteMemberDesigner.BeamRebars(m, id, forces)!.Bars).Where(b => b.Kind == RebarKind.Longitudinal
            && b.Points.Min(p => p.X) < 2 && b.Points.Max(p => p.X) > 6).ToList();
        Assert.DoesNotContain(bars, b => b.Points.Average(p => p.Z) < 3);
        Assert.Equal(joined ? 2 : 0, bars.Count);
        Assert.All(bars, b => Assert.Equal(phi2, b.Diameter, 9));
        Assert.Empty(ConcreteMemberDesigner.SpacingIssues(m, forces));
    }

    [Theory]
    [InlineData(0.35, 0.0125, 0.0125)] // Mesma altura: passa pela camada da outra nas duas faces.
    [InlineData(0.36, 0.0075, 0.0075)] // A da outra está 5 mm para fora: desvia só do que falta.
    [InlineData(0.50, 0, 0)] // As barras dela passam 7,5 cm abaixo e acima: fica no canto.
    [InlineData(0.25, 0, 0)] // E 5 cm para dentro: esta passa por fora, no canto.
    public void Beam_only_moves_its_bars_when_the_crossing_ones_are_at_the_same_height(double crossing, double bottom, double top)
    {
        // Eixos no nó, viga de 35 cm em Y e a que cruza em X: a face da outra fica (h − 0,35)/2 para fora da desta.
        var m = new Reacao.Core.Model.StructuralModel();
        foreach (var (id, x, y) in new[] { (1, 0.0, 0.0), (2, 0, 4), (3, 4, 0) })
            m.AddNode(id, x, y, 0);
        var concrete = Reacao.Catalogs.CoreAdapters.ToCoreMaterial(Reacao.Catalogs.Materials.Concrete.FromFck(30));
        foreach (var (id, end, height) in new[] { (1, 2, 0.35), (2, 3, crossing) })
            m.AddMember(new(id, m.GetNode(1), m.GetNode(end), Reacao.Catalogs.CoreAdapters.ToCoreSection(new Reacao.Catalogs.Sections.RectangleSection(0.20, height)), concrete)
                { Design = new() { Role = Reacao.Core.Model.MemberRole.Beam } });
        m.Reinforcements = [.. new[] { 1, 2 }.Select(id => new Reacao.Core.Model.MemberReinforcement(id) { Bottom = new(2, 0.0125), Top = new(2, 0.0125), Stirrups = new(0.005, 0.10) })];
        var offsets = ConcreteMemberDesigner.CrossOffsets(m, m.GetMember(1), new SpanForces((_, x) => (20 - 10 * x, -10 + 20 * x - 5 * x * x), _ => 4));
        Assert.Equal((bottom, top), (Math.Round(offsets.Bottom, 6), Math.Round(offsets.Top, 6)));
    }

    [Theory]
    [InlineData(8, 0.0125, true)] // Mais de 4,50 m entre as pontas dos negativos: uma por apoio e o porta-estribo no meio.
    [InlineData(8, 0.008, false)] // Já é a bitola do porta-estribo: corre.
    [InlineData(4, 0.0125, false)] // As pontas ficam perto: corre.
    public void Stirrup_holder_is_lapped_with_the_top_bars_of_the_two_supports(double span, double phi, bool lapped)
    {
        // Negativos nos apoios e construtivas no meio do vão, como no Eberick (suporte.altoqi.com.br, artigo 115003585633): cada vértice do
        // estribo segue com uma barra (NBR 6118:2023, 18.3.4). Traspasse mínimo de 20 cm (9.5.2.2.1).
        var (m, forces) = TwoSpans(0.20, 2, phi, phi, span: span);
        var bars = ConcreteMemberDesigner.BeamRebars(m, 1, forces)!.Bars.Concat(ConcreteMemberDesigner.BeamRebars(m, 2, forces)!.Bars)
            .Where(b => b.Kind == RebarKind.Longitudinal && b.Points.Average(p => p.Z) > 3).ToList();
        var middle = bars.Where(b => b.Points.Min(p => p.X) < span / 2 && b.Points.Max(p => p.X) > span / 2).ToList();
        Assert.Equal(2, middle.Count);
        Assert.All(middle, b => Assert.Equal(lapped ? 0.008 : phi, b.Diameter, 9));
        if (lapped)
            Assert.All(middle, h =>
            {
                var (from, to) = (h.Points.Min(p => p.X), h.Points.Max(p => p.X));
                var ends = bars.Where(b => b.Diameter > 0.01 && Math.Abs(b.Points.Average(p => p.Y) - h.Points[0].Y) < 0.02).ToList();
                Assert.Contains(ends, b => Math.Abs(b.Points.Max(p => p.X) - from - 0.20) < 1e-6);
                Assert.Contains(ends, b => Math.Abs(to - b.Points.Min(p => p.X) - 0.20) < 1e-6);
            });
        Assert.Empty(ConcreteMemberDesigner.SpacingIssues(m, forces));
        Assert.Empty(ConcreteMemberDesigner.BarClashes(m, forces));
    }

    [Theory]
    [InlineData(2, 0.20, false)]
    [InlineData(2, 0.20, true)] // O segundo vão lançado ao contrário.
    [InlineData(4, 0.40, false)] // Grampos de ancoragem e estribos de dentro.
    public void Whole_beam_has_one_number_for_each_bar_and_the_same_drawing_from_any_span(int legs, double width, bool reversed)
    {
        // Prancha de viga: a viga inteira num desenho, posições iguais com o mesmo número e nenhuma repetida com outra medida, e a camada da chamada igual à
        // da seção (Bastos, "Vigas de concreto armado", UNESP; detalhamento do Eberick).
        var (m, forces) = TwoSpans(width, legs, 0.0125, 0.020, reversed: reversed);
        var run = ConcreteMemberDesigner.RunOf(m, 1, forces)!;
        Assert.Equal([(1, 0.0, 4.0), (2, 4.0, 8.0)], run.Spans.Select(s => (s.Member, Math.Round(s.From, 6), Math.Round(s.To, 6))));
        Assert.Equal([(-0.1, 0.1), (3.9, 4.1), (7.9, 8.1)], run.Supports.Select(s => (Math.Round(s.From, 6), Math.Round(s.To, 6))));

        var other = ConcreteMemberDesigner.RunOf(m, 2, forces)!;
        Assert.Equal(run.Bars.Select(b => (b.Bar, string.Join("/", b.Layers))), other.Bars.Select(b => (b.Bar, string.Join("/", b.Layers))));

        // As quantidades são as da lista de ferros, e cada número é de uma bitola e de um comprimento só.
        var listed = new[] { 1, 2 }.SelectMany(id => ConcreteMemberDesigner.BeamRebars(m, id, forces)!.Bars).ToList();
        Assert.Equal(listed.Where(b => b.Kind == RebarKind.Longitudinal).Sum(b => b.Count), run.Bars.Sum(b => b.Bar.Quantity));
        Assert.Equal(listed.Where(b => b.Kind == RebarKind.Stirrup).Sum(b => b.Count), run.Stirrups.SelectMany(s => s.Sets).Sum(s => s.Count));
        Assert.Equal(listed.Where(b => b.Kind == RebarKind.Stirrup).Sum(b => b.Count), run.Shapes.Sum(s => s.Count));
        Assert.All(run.Bars.GroupBy(b => b.Bar.Mark), g => Assert.Single(g.Select(b => (b.Bar.Diameter, Math.Round(b.Bar.Length, 6))).Distinct()));
        Assert.Empty(run.Bars.Select(b => b.Bar.Mark).Intersect(run.Shapes.Select(s => s.Mark)));

        // Seção no meio do primeiro vão: as mesmas barras que o desenho mostra ali, com o número delas.
        var cut = ConcreteMemberDesigner.CutBars(m, 1, 2, forces);
        Assert.Equal(run.Bars.Where(b => b.Bar.Start < 2 && b.Bar.End > 2).SelectMany(b => Enumerable.Repeat(b.Bar.Mark, b.Bar.Quantity)).Order(), cut.Select(k => k.Mark).Order());
        Assert.All(cut, k => Assert.True(k.Y > 0.03 && k.Y < width - 0.03 && k.Z > 0.03 && k.Z < 0.47));
        Assert.All(run.BarsIn(2), b => Assert.True(b.End > 0 && b.Start < 4));
    }

    [Theory]
    [InlineData("0", 0.0125, 0.016)] // Cada vão com a sua: 3 φ 12,5 (3,68 cm²) e 2 φ 16 (4,02).
    [InlineData(null, 0.016, 0.016)] // 9 % de aço a mais no primeiro vão, e o par corre os dois.
    public void Neighbouring_spans_take_the_same_diameter_when_it_costs_little(string? extra, double first, double second)
    {
        // As de 2,21 e 2,38 cm² pelo momento do meio do vão. Uniformizar as bitolas da viga contínua é prática de prancha
        // (Bastos, "Vigas de concreto armado", UNESP); a tolerância de aço é do critério.
        var (m, _) = TwoSpans(0.20, 2, 0.010, 0.010, "3");
        m.Reinforcements = [];
        if (extra is not null)
            m.SetDesignCriterion(new("Concreto, viga", Reacao.Core.Model.MaterialKind.CastInPlaceConcrete, new() { Role = Reacao.Core.Model.MemberRole.Beam })
                { Options = new Dictionary<string, string> { [ConcreteCriteriaKeys.SameDiameter] = extra } });

        var forces = new SpanForces((id, x) => id < 10 ? (0, (id == 1 ? 72 : 78) * (1 - Math.Pow((x - 2) / 2, 2)) - 5) : (0, 0), id => id < 10 ? 4 : 3);
        var details = new[] { 1, 2 }.Select(id => ConcreteMemberDesigner.DetailBeam(m, id, forces)!).ToList();
        Assert.Equal([first, second], details.Select(d => d.Bottom.Diameter));
        Assert.All(details, d => Assert.True(d.Result.Ok, string.Join(", ", d.Result.Checks.Where(k => !k.Ok).Select(k => k.Id))));
    }

    [Theory]
    [InlineData(4, 0.40, 2, 0.008)] // Grampos de ancoragem e estribos de dentro na mesma viga.
    public void One_mark_stands_for_one_kind_of_bar_and_one_diameter(int legs, double width, int beam, double renamed)
    {
        // A lista de ferros não pode ter a mesma marca com duas bitolas.
        var (m, forces) = TwoSpans(width, legs, 0.0125, 0.020);

        foreach (var id in new[] { 1, 2 })
        {
            var bars = ConcreteMemberDesigner.BeamRebars(m, id, forces)!.Bars;
            Assert.All(bars.GroupBy(b => b.Mark), g => Assert.Single(g.Select(b => (b.Kind, b.Diameter)).Distinct()));

            // A tabela da tela chama cada barra pelo nome da lista de ferros, também a que vem da viga vizinha ("V1·N7").
            var listed = new[] { 1, 2 }.SelectMany(o => ConcreteMemberDesigner.ScheduleOf(ConcreteMemberDesigner.BeamRebars(m, o, forces)!)
                .Select(b => (Mark: o == id ? b.Mark : $"V{o}·{b.Mark}", b.Diameter))).ToHashSet();
            var shown = ConcreteMemberDesigner.SteelAlong(m, id, forces)!.Bars;
            Assert.NotEmpty(shown);
            Assert.All(shown, b => Assert.Contains((b.Mark, b.Diameter), listed));
        }

        // A barra que saiu do número da posição ganhou um depois do dos porta-estribos (estribos + 3).
        var first = ConcreteMemberDesigner.BeamRebars(m, beam, forces)!.Bars;
        var last = first.Where(b => b.Kind == RebarKind.Stirrup).Min(b => int.Parse(b.Mark[1..])) + 3;
        var own = first.Where(b => int.Parse(b.Mark[1..]) > last).ToList();
        Assert.NotEmpty(own);
        Assert.All(own, b => Assert.Equal(renamed, b.Diameter, 9));
    }

    [Fact]
    public void BarsStopWhereTheLineOfEqualBeamsEnds()
    {
        // Vigas alinhadas de 24, 24 e 20 cm, a do meio com 0,51 m, menos que ℓb (NBR 6118:2023, 9.4.2.4: 0,67 m embaixo
        // e 0,95 m em cima com φ 20 e C30). A barra da primeira passava pela do meio e entrava na de 20 cm com menos cobrimento que o pedido;
        // para no fim da viga do meio, com gancho, como as barras dela.
        var m = new Reacao.Core.Model.StructuralModel();
        foreach (var (id, x) in new[] { (1, 0.0), (2, 5), (3, 5.51), (4, 10) })
            m.AddNode(id, x, 0, 0);
        var concrete = Reacao.Catalogs.CoreAdapters.ToCoreMaterial(Reacao.Catalogs.Materials.Concrete.FromFck(30));
        foreach (var (id, a, b, width) in new[] { (1, 1, 2, 0.24), (2, 2, 3, 0.24), (3, 3, 4, 0.20) })
            m.AddMember(new(id, m.GetNode(a), m.GetNode(b),
                Reacao.Catalogs.CoreAdapters.ToCoreSection(new Reacao.Catalogs.Sections.RectangleSection(width, 0.60)), concrete)
            { Design = new() { Role = Reacao.Core.Model.MemberRole.Beam } });
        var forces = new SpanForces((id, x) => id == 2 ? (10, -40) : (20 * (2.5 - x), 10 * x * (5 - x) - 40), id => id == 1 ? 5 : id == 2 ? 0.51 : 4.49);
        // Negativa de φ diferente na do meio, para não virar barra única com a da primeira.
        m.Reinforcements = [new(1) { Top = new(2, 0.020), Bottom = new(2, 0.020) }, new(2) { Top = new(3, 0.016), Bottom = new(3, 0.016) }];
        var ends = new[] { 1, 2 }.SelectMany(id => ConcreteMemberDesigner.BeamRebars(m, id, forces)!.Bars).Where(b => b.Kind == Reacao.Codes.Concrete.RebarKind.Longitudinal).ToList();
        Assert.All(ends.SelectMany(b => b.Points), p => Assert.InRange(p.X, -1e-9, 5.51 + 1e-9));
        Assert.Contains(ConcreteMemberDesigner.BeamRebars(m, 1, forces)!.Bars, b => b.Points.Max(p => p.X) > 5.40);
    }
}
