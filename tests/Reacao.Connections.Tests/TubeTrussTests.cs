using Reacao.Codes.Trail;
using Reacao.Catalogs;
using Reacao.Catalogs.Materials;
using Reacao.Catalogs.Profiles;
using Reacao.Codes.Design;
using Reacao.Codes.Nbr;
using Reacao.Connections.Design;
using Reacao.Connections.Model;
using Reacao.Core.Model;
using Xunit;

namespace Reacao.Connections.Tests;

/// <summary>Treliça de tubo circular: diagonais soldadas direto no banzo (EN 1993-1-8, 7.4, a formulação da NBR 16239).</summary>
public class TubeTrussTests
{
    private static Section P(string d) => ProfileCatalogs.All.SelectMany(c => c.Profiles).First(p => p.Designation == d).ToCoreSection();

    /// <summary>
    /// Nó K com afastamento, conta fechada da tabela 7.2: banzo Ø 114,3 × 4,75, diagonais Ø 60,3 × 3,0 a 53,13° (tg θ = 4/3),
    /// MR250, banzo comprimido a 100 kN. g = (d₀/2)·sen(2θ)/sen²θ − d₁/sen θ; γ = 12,03; n_p = N/(A·f_y);
    /// N_Rd = k_g·k_p·f_y·t₀²/sen θ·(1,8 + 10,2·d₁/d₀)/1,10; punção f_y·t₀·π·d₁·(1 + sen θ)/(2·sen²θ)/(√3·1,10).
    /// </summary>
    [Fact]
    public void No_K_de_tubo_circular_segue_a_tabela_7_2()
    {
        var (d0, t0, d1, t1) = (0.1143, 0.00475, 0.0603, 0.003);
        var theta = Math.Atan2(4, 3);
        var (s, fy) = (0.8, 250e3);
        var area = Math.PI * (d0 * d0 - Math.Pow(d0 - 2 * t0, 2)) / 4;
        var gap = d0 / 2 * Math.Sin(2 * theta) / (s * s) - d1 / s;
        Assert.Equal(0.01035, gap, 5);
        var gamma = d0 / (2 * t0);
        var kg = Math.Pow(gamma, 0.2) * (1 + 0.024 * Math.Pow(gamma, 1.2) / (1 + Math.Exp(0.5 * gap / t0 - 1.33)));
        var np = 100 / area / fy;
        var kp = 1 - 0.3 * np * (1 + np);
        var face = kg * kp * fy * t0 * t0 / s * (1.8 + 10.2 * d1 / d0) / 1.10;
        var punch = fy * t0 * Math.PI * d1 * (1 + s) / (2 * s * s) / Math.Sqrt(3) / 1.10;

        var braces = new[] { new TubeBrace(1, d1, t1, theta, 60, 0, 0.004), new TubeBrace(2, d1, t1, theta, 0, 60, 0.004) };
        var trail = TubeJointDesign.Check(d0, t0, area, "MR250", 100, braces, "MR250").All().ToList();
        Assert.Equal(face, trail.First(x => x.Title == "Plastificação da face do banzo (barra 1)").Value, 6);
        Assert.Equal(punch, trail.First(x => x.Title == "Punção da parede do banzo (barra 2)").Value, 6);
        Assert.True(trail.Single(x => x.Title == "Domínio de validade do nó").Verdict!.Ok);
        Assert.Equal(60 / face, trail[0].Verdict!.Utilization, 9); // a face governa (≈ 81 kN contra 120 kN da punção)
    }

    /// <summary>
    /// Nó multiplano (EN 1993-1-8:2005, 7.4.3, tabela 7.9): o mesmo nó K da tabela 7.2 com outro K em outro plano (KK com
    /// afastamento) tem face e punção vezes μ = 0,9; no nó XX com N₂/N₁ = −1 (um plano puxa, o outro empurra), μ = 1 − 0,33.
    /// </summary>
    [Fact]
    public void No_multiplano_reduz_pela_tabela_7_9()
    {
        var (d0, t0, d1, t1) = (0.1143, 0.00475, 0.0603, 0.003);
        var theta = Math.Atan2(4, 3);
        var area = Math.PI * (d0 * d0 - Math.Pow(d0 - 2 * t0, 2)) / 4;
        TubeBrace[] Braces(double mu) => [new TubeBrace(1, d1, t1, theta, 60, 0, 0.004) { Multiplanar = mu }, new TubeBrace(2, d1, t1, theta, 0, 60, 0.004) { Multiplanar = mu }];
        double Value(double mu, string title) => TubeJointDesign.Check(d0, t0, area, "MR250", 100, Braces(mu), "MR250").All().First(x => x.Title == title).Value;
        foreach (var title in new[] { "Plastificação da face do banzo (barra 1)", "Punção da parede do banzo (barra 2)" })
            Assert.Equal(0.9 * Value(1, title), Value(0.9, title), 9);

        // XX: o fator sai da razão das envoltórias das barras do outro plano.
        var (chord, other) = (P("Tubo Ø 114,30 x 6,35"), P("Tubo Ø 60,30 x 3,00"));
        var m = new StructuralModel();
        var c = m.AddNode(1, 0, 0, 0);
        var ends = new[] { m.AddNode(2, -1, 0, 0), m.AddNode(3, 1, 0, 0), m.AddNode(4, 0, 0, 1), m.AddNode(5, 0, 0, -1), m.AddNode(6, 0, 1, 0), m.AddNode(7, 0, -1, 0) };
        var steel = SteelGrades.MR250.ToCoreMaterial();
        var bars = ends.Select((e, i) => m.AddMember(new Member(i + 1, c, e, i < 2 ? chord : other, steel))).ToList();
        var forces = new AxialForces(new Dictionary<int, double> { [3] = -40, [4] = -40, [5] = 40, [6] = 40 });
        Assert.Equal(1 - 0.33, BracingDesign.Multiplanar(m, forces, 1, bars[0], [bars[2]], bars[2]).Mu, 9);
        // Os dois planos empurrando (mesmo sinal): μ = 1 (fica no máximo 1, a favor da segurança).
        Assert.Equal(1, BracingDesign.Multiplanar(m, new AxialForces(new Dictionary<int, double> { [3] = -40, [4] = -40, [5] = -40, [6] = -40 }), 1, bars[0], [bars[2]], bars[2]).Mu, 9);
        // Banzo retangular (tabela 7.20): o mesmo XX vezes 0,9.
        Assert.Equal(0.9 * (1 - 0.33), BracingDesign.Multiplanar(m, forces, 1, bars[0], [bars[2]], bars[2], rectangular: true).Mu, 9);
        Assert.Null(BracingDesign.Multiplanar(m, forces, 1, bars[0], [bars[2]], bars[2]).Outside);

        // K num plano com X noutro (tipos diferentes): fora das tabelas; calibração do Reação pela OpenSees (decisão do João, 26/12):
        // μ = 0,9 no circular e 0,75 no retangular, com aviso e sem pendência.
        var k = new StructuralModel();
        var o = k.AddNode(1, 0, 0, 0);
        var arms = new[] { k.AddNode(2, -1, 0, 0), k.AddNode(3, 1, 0, 0), k.AddNode(4, 0.6, 0, 0.8), k.AddNode(5, -0.6, 0, 0.8), k.AddNode(6, 0, 1, 0), k.AddNode(7, 0, -1, 0) };
        var kb = arms.Select((e, i) => k.AddMember(new Member(i + 1, o, e, i < 2 ? chord : other, steel))).ToList();
        var mixed = BracingDesign.Multiplanar(k, forces, 1, kb[0], [kb[2], kb[3]], kb[2]);
        Assert.Null(mixed.Outside);
        Assert.Equal(0.9, mixed.Mu, 9);
        Assert.Contains("K neste plano com X", mixed.Calibrated);
        Assert.Equal(0.75, BracingDesign.Multiplanar(k, forces, 1, kb[0], [kb[2], kb[3]], kb[2], rectangular: true).Mu, 9);

        // O mesmo XX com as barras do diâmetro do banzo (β = 1): cada pé cobre meia volta (asen 1 = 90°) e os planos estão a
        // 90°, então os pés se cruzam (90 + 90 > 90) e o nó fica pendente; com Ø 60,3 o meio ângulo é asen(60,3/114,3) = 31,8° e
        // 2·31,8° < 90° (acima, sem pendência).
        var wide = new StructuralModel();
        var w0 = wide.AddNode(1, 0, 0, 0);
        var wb = ends.Select((e, i) => wide.AddMember(new Member(i + 1, w0, wide.AddNode(e.Id, e.X, e.Y, e.Z), chord, steel))).ToList();
        var crossing = BracingDesign.Multiplanar(wide, forces, 1, wb[0], [wb[2]], wb[2]);
        Assert.Contains("se cruzam", crossing.Outside);
    }

    /// <summary>Esforço normal constante por barra numa combinação última só (N &gt; 0 tração).</summary>
    private sealed class AxialForces(IReadOnlyDictionary<int, double> n) : IDesignForces
    {
        public IReadOnlyList<DesignCombination> Combinations { get; } = [new DesignCombination("ELU", true)];

        public IReadOnlyList<SectionForces> Stations(int memberId, string combination) =>
            n.TryGetValue(memberId, out var v) ? [new SectionForces(0, v, 0, 0, 0, 0, 0), new SectionForces(1, v, 0, 0, 0, 0, 0)] : [];
    }

    /// <summary>
    /// Terça de tubo sobre banzo circular, conta fechada da tabela 7.5 (chapa longitudinal): banzo Ø 114,3 × 4,75, contato
    /// de 50 mm (η = 0,437), banzo sem compressão: N_Rd = 5·f_y·t₀²·(1 + 0,25·η)/1,10.
    /// </summary>
    [Fact]
    public void Terca_de_tubo_no_banzo_circular_segue_a_tabela_7_5()
    {
        var (d0, t0) = (0.1143, 0.00475);
        var expected = 5 * 250e3 * t0 * t0 * (1 + 0.25 * 0.05 / d0) / 1.10;
        var trail = TubePurlinDesign.Check(d0, t0, 0.0017, "MR250", 0, new TubePurlinLayout(0.05, 0.004), 10, 1, 1);
        var face = trail.All().Single(x => x.Title == "Plastificação da face do banzo sob a terça");
        Assert.Equal(expected, face.Value, 6);
        Assert.Equal(10 / expected, face.Verdict!.Utilization, 9);
        Assert.True(trail.Verdict!.Ok);
    }

    /// <summary>
    /// Nó K com afastamento em banzo quadrado, conta fechada da tabela 7.10: banzo 100 × 100 × 4,75, diagonais 50 × 50 × 3,0
    /// a 45°, MR250, banzo tracionado (k_n = 1). g = 2·(h₀/2 − h₁/(2·sen 45°)) = 29,3 mm; plastificação da face
    /// 8,9·f_y·t₀²·√γ/sen θ·(4·0,05)/(4·0,1)/1,10; ruptura da diagonal f_y·t₁·(2·h₁ − 4·t₁ + b₁ + b_eff)/1,10.
    /// </summary>
    [Fact]
    public void No_K_em_tubo_quadrado_segue_a_tabela_7_10()
    {
        var (b0, t0, b1, t1) = (0.1, 0.00475, 0.05, 0.003);
        var s45 = Math.Sqrt(0.5);
        var braces = new[]
        {
            new RhsBrace(1, b1, b1, t1, false, Math.PI / 4, -s45, 0, 50, 0.005),
            new RhsBrace(2, b1, b1, t1, false, Math.PI / 4, s45, 50, 0, 0.005),
        };
        var gap = 2 * (b0 / 2 - b1 / (2 * s45));
        Assert.Equal(gap, RhsJointDesign.Gap(b0, braces[0], braces[1]), 9);
        Assert.Equal(0.0293, gap, 4);
        var gamma = b0 / (2 * t0);
        var k710 = 8.9 * 250e3 * t0 * t0 * Math.Sqrt(gamma) / s45 * (4 * b1 / (4 * b0)) / 1.10;
        // β = 0,5 com b₀/t₀ = 21: a face fica limitada por (N_7.10 + 2·N_7.11)/3, com o nó T/Y da tabela 7.11 (calibração do Reação pela ponte OpenSees).
        var t711 = 250e3 * t0 * t0 / ((1 - 0.5) * s45) * (2 * (b1 / b0) / s45 + 4 * Math.Sqrt(0.5)) / 1.10;
        var face = Math.Min(k710, (k710 + 2 * t711) / 3);
        Assert.True(face < k710);
        var beff = Math.Min(b1, 10 / (b0 / t0) * t0 / t1 * b1);
        var brace = 250e3 * t1 * (2 * b1 - 4 * t1 + b1 + beff) / 1.10;
        var trail = RhsJointDesign.Check(b0, b0, t0, 0.0017, "MR250", 0, braces, "MR250").All().ToList();
        Assert.Equal(face, trail.First(x => x.Title == "Plastificação da face do banzo (barra 1)").Value, 6);
        Assert.Equal(brace, trail.First(x => x.Title == "Ruptura da diagonal (barra 2)").Value, 6);
        Assert.True(trail.Single(x => x.Title == "Domínio de validade do nó").Verdict!.Ok);
        var warning = trail.Single(x => x.Id == RhsJointDesign.WarningId);
        Assert.Null(warning.Verdict);
        var wide = new[] { braces[0] with { H = 0.06, B = 0.06 }, braces[1] with { H = 0.06, B = 0.06 } };
        Assert.DoesNotContain(RhsJointDesign.Check(b0, b0, t0, 0.0017, "MR250", 0, wide, "MR250").All(), x => x.Id == RhsJointDesign.WarningId);
    }

    /// <summary>
    /// Normal do banzo no afastamento (EN 1993-1-8:2005, tabela 7.10), conta fechada: banzo 100 × 100 × 4,75 (A₀ = 17 cm²,
    /// MR250), diagonais 50 × 50 × 3 a 45° com 60 kN. A_v = (2·100 + α·100)·4,75, α = 1/√(1 + 4·29,3²/(3·4,75²)) = 0,139:
    /// 10,16 cm²; V_pl = 133,3 kN; V = 42,4 kN; N_Rd = (6,84 + 10,16·√(1 − 0,318²))·25/1,10 = 374 kN. Com a tração do banzo em
    /// 380 kN o nó reprova, e antes passava (só a compressão do banzo entrava, em k_n).
    /// </summary>
    [Fact]
    public void Banzo_tracionado_no_afastamento_do_no_K_leva_a_cortante()
    {
        var s45 = Math.Sqrt(0.5);
        var braces = new[]
        {
            new RhsBrace(1, 0.05, 0.05, 0.003, false, Math.PI / 4, -s45, 0, 60, 0.005),
            new RhsBrace(2, 0.05, 0.05, 0.003, false, Math.PI / 4, s45, 60, 0, 0.005),
        };
        CalcStep Gap(double n) => RhsJointDesign.Check(0.1, 0.1, 0.00475, 0.0017, "MR250", 0, braces, "MR250", chordGap: n).All()
            .Single(x => x.Title == "Normal do banzo no afastamento, com a cortante");
        Assert.InRange(Gap(370).Value, 373, 375);
        Assert.True(Gap(370).Verdict!.Ok);
        Assert.False(Gap(380).Verdict!.Ok);
    }

    /// <summary>
    /// Nó T/Y e X com β &gt; 0,85 (EN 1993-1-8:2005, tabela 7.11), conta fechada com banzo e diagonal 100 × 100 a 90°, t₀ = 5 mm,
    /// MR250: na tração, 250·5·(2·100 + 10·5)/1,10 = 284,1 kN; na compressão, λ = 3,46·18/(π·√(200000/250)) = 0,701,
    /// χ = 0,724 (curva c): 205,6 kN no T e 0,8 vez isso no X. Em β = 0,85 o valor é o da face, sem salto.
    /// </summary>
    [Fact]
    public void Diagonal_da_largura_do_banzo_usa_a_parede_lateral()
    {
        List<CalcStep> Trail(double b, bool crossed, double angle = Math.PI / 2, double h0 = 0.1) => RhsJointDesign.Check(h0, 0.1, 0.005, 0.0018, "MR250", 0,
            [new RhsBrace(1, b, b, 0.005, false, angle, Math.Cos(angle), 100, 100, 0.005)], "MR250", crossed: crossed).All().ToList();
        double Value(List<CalcStep> t, string title) => t.Single(x => x.Title.StartsWith(title, StringComparison.Ordinal)).Value;
        Assert.Equal(284.1, Value(Trail(0.1, false), "Parede lateral do banzo, tração"), 1);
        var tee = Value(Trail(0.1, false), "Parede lateral do banzo, compressão");
        Assert.InRange(tee, 204, 207);
        Assert.Equal(0.8 * tee, Value(Trail(0.1, true), "Parede lateral do banzo, compressão"), 6);
        Assert.True(Trail(0.1, false).Single(x => x.Title == "Domínio de validade do nó").Verdict!.Ok);
        Assert.Contains(Trail(0.1, false), x => x.Title == "Ruptura da diagonal (barra 1)");
        Assert.Equal(Value(Trail(0.085, false), "Plastificação da face"), Value(Trail(0.0850001, false), "Parede lateral do banzo, tração"), 1);

        // Nó X com cos 35° > h₁/h₀ = 0,5: o banzo cisalha entre os pés, 2·100·5·250/(√3·sen 35°)/1,10 = 228,8 kN.
        const string shear = "Cisalhamento do banzo entre os pés do nó X";
        var flat = 35 * Math.PI / 180;
        Assert.Equal(228.8, Value(Trail(0.05, true, flat), shear), 1);
        Assert.DoesNotContain(Trail(0.05, false, flat), x => x.Title.StartsWith(shear, StringComparison.Ordinal));
    }

    /// <summary>
    /// Diagonais grossas demais para afastar o nó (excentricidade acima de 0,25·d₀): banzo Ø 114,3 × 6, diagonais Ø 101,6 × 4
    /// a 53,13° (sen = 0,8). Com os eixos no eixo do banzo, g = 57,15·0,96/0,64 − 2·50,8/0,8 = −41,3 mm e o pé mede
    /// p = 101,6/0,8 = 127 mm: λ_ov = 32,5 %, nó com sobreposição (EN 1993-1-8, tabela 7.1), k_g com g negativo e sem punção.
    /// Se a diagonal menor (a que sobrepõe) for mais grossa que a outra (t_i/t_j &gt; 1), o nó reprova pelo domínio.
    /// </summary>
    [Fact]
    public void Diagonais_sobrepostas_viram_no_com_sobreposicao()
    {
        var theta = Math.Atan2(4, 3);
        var braces = new[] { new TubeBrace(1, 0.1016, 0.004, theta, 10, 0, 0.005), new TubeBrace(2, 0.1016, 0.004, theta, 0, 10, 0.005) };
        var trail = TubeJointDesign.Check(0.1143, 0.006, 0.002, "MR250", 0, braces, "MR250");
        var range = trail.All().Single(x => x.Title == "Domínio de validade do nó");
        Assert.True(range.Verdict!.Ok, range.Comment);
        var g = 0.1143 / 2 * Math.Sin(2 * theta) / 0.64 - 0.1016 / 0.8;
        Assert.Equal(-g / (0.1016 / 0.8) * 100, range.Symbols!.Single(x => x.Name == "λ_ov (%)").Value, 6);
        var kg = trail.All().First(x => x.Title == "Plastificação da face do banzo (barra 1)").Symbols!.Single(x => x.Name == "k_g");
        Assert.Equal(TubeJointDesign.Kg(0.1143 / 0.012, g, 0.006), kg.Value, 9);
        Assert.DoesNotContain(trail.All(), x => x.Title.StartsWith("Punção", StringComparison.Ordinal));

        var thick = new[] { braces[0] with { Diameter = 0.1, Thickness = 0.005 }, braces[1] };
        var bad = TubeJointDesign.Check(0.1143, 0.006, 0.002, "MR250", 0, thick, "MR250");
        var range2 = bad.All().Single(x => x.Title == "Domínio de validade do nó");
        Assert.False(range2.Verdict!.Ok);
        Assert.Contains("sobreposição", range2.Comment);
    }

    /// <summary>
    /// Nó N com montante sobreposto à diagonal (eixos no eixo do banzo), conta fechada: banzo Ø 114,3 × 4,75, montante e
    /// diagonal Ø 60,3 × 3,0 a 90° e 45°. Com e = 0, g = d₀/2 − d₁/2 − d₂/(2·sen 45°) = −15,6 mm. O fabricante afasta o nó
    /// até g = t₁ + t₂ = 6 mm: g cresce 1:1 com e (cotg 90° + cotg 45°), e = 21,6 mm, arredondado a 22 mm (0,19·d₀,
    /// dentro de −0,55·d₀ ≤ e ≤ 0,25·d₀ da EN 1993-1-8, 5.1.5(5)); g = 6,36 mm entra em k_g.
    /// </summary>
    [Fact]
    public void No_N_sobreposto_ganha_afastamento_pela_excentricidade()
    {
        var (d0, t0, d1) = (0.1143, 0.00475, 0.0603);
        var s45 = Math.Sqrt(0.5);
        var braces = new[] { new TubeBrace(1, d1, 0.003, Math.PI / 2, 20, 0, 0.004), new TubeBrace(2, d1, 0.003, Math.PI / 4, 0, 28, 0.004) };
        Assert.Equal(d0 / 2 - d1 / 2 - d1 / (2 * s45), TubeJointDesign.Gap(d0, braces[0], braces[1]), 9);
        var gap = d0 / 2 + 0.022 - d1 / 2 - d1 / (2 * s45);
        Assert.Equal(0.00636, gap, 5);
        var area = Math.PI * (d0 * d0 - Math.Pow(d0 - 2 * t0, 2)) / 4;
        var trail = TubeJointDesign.Check(d0, t0, area, "MR250", 0, braces, "MR250").All().ToList();
        var range = trail.Single(x => x.Title == "Domínio de validade do nó");
        Assert.True(range.Verdict!.Ok);
        Assert.Equal(0.022 / d0, range.Symbols!.Single(x => x.Name == "e/d₀").Value, 9);
        Assert.Contains("22 mm", range.Comment);
        var kg = trail.First(x => x.Title == "Plastificação da face do banzo (barra 1)").Symbols!.Single(x => x.Name == "k_g");
        Assert.Equal(TubeJointDesign.Kg(d0 / (2 * t0), gap, t0), kg.Value, 9);
    }

    /// <summary>
    /// Nó KT em banzo quadrado, conta fechada da tabela 7.13: banzo 120 × 120 × 4,75, montante 50 × 50 × 3,0 no meio e
    /// diagonais 50 × 50 × 3,0 a 35° dos dois lados. β = 0,417; afastamento mínimo 0,5·(1 − β)·b₀ = 35 mm. Os pés ficam a
    /// (h₀/2 + e)·cotg 35° − b/(2·sen 35°) − b/2 um do outro: e = 12,5 mm, arredondado a 13 mm (0,108·h₀). Banzo
    /// tracionado (k_n = 1): N_Rd·sen θ_i = 8,9·f_y·t₀²·√γ·(6·0,05)/(6·0,12)/1,10; as trações somam 20 + 40·sen 35°.
    /// </summary>
    [Fact]
    public void No_KT_em_tubo_quadrado_soma_as_componentes()
    {
        var (b0, t0, b) = (0.12, 0.00475, 0.05);
        var a = 35 * Math.PI / 180;
        var braces = new[]
        {
            new RhsBrace(1, b, b, 0.003, false, a, -Math.Cos(a), 0, 40, 0.004),
            new RhsBrace(2, b, b, 0.003, false, Math.PI / 2, 0, 20, 0, 0.004),
            new RhsBrace(3, b, b, 0.003, false, a, Math.Cos(a), 40, 0, 0.004),
        };
        var e = (0.035 + b / (2 * Math.Sin(a)) + b / 2) / (Math.Cos(a) / Math.Sin(a)) - b0 / 2;
        Assert.Equal(0.0125, e, 4);
        var gap = (b0 / 2 + 0.013) * Math.Cos(a) / Math.Sin(a) - b / (2 * Math.Sin(a)) - b / 2;
        Assert.All(RhsJointDesign.Gaps(b0 + 2 * 0.013, braces), x => Assert.Equal(gap, x, 9));
        var trail = RhsJointDesign.Check(b0, b0, t0, 0.0022, "MR250", 0, braces, "MR250");
        Assert.Contains("(KT)", trail.Title);
        var all = trail.All().ToList();
        var range = all.Single(x => x.Title == "Domínio de validade do nó");
        Assert.True(range.Verdict!.Ok, range.Comment);
        Assert.Equal(0.013 / b0, range.Symbols!.Single(x => x.Name == "e/h₀").Value, 9);
        var k713 = 8.9 * 250e3 * t0 * t0 * Math.Sqrt(b0 / (2 * t0)) * (6 * b / (6 * b0)) / 1.10;
        // β = 0,42 com b₀/t₀ = 25: limitada por (N_7.10 + 2·N_7.11)/3, com o nó T/Y da tabela 7.11 da vertical (calibração do Reação).
        var beta = b / b0;
        var t711 = 250e3 * t0 * t0 / (1 - beta) * (2 * b / b0 + 4 * Math.Sqrt(1 - beta)) / 1.10;
        var face = Math.Min(k713, (k713 + 2 * t711) / 3);
        var vertical = all.Single(x => x.Title == "Plastificação da face do banzo, soma das diagonais (barra 2)");
        Assert.Equal(face, vertical.Value, 6);
        Assert.Equal((20 + 40 * Math.Sin(a)) / face, vertical.Verdict!.Utilization, 9);
    }

    /// <summary>
    /// Nó KT em conta fechada (tabela 7.3): banzo Ø 168,3 × 4,75, montante Ø 48,3 × 3,0 no meio e diagonais Ø 60,3 × 3,0
    /// a 45°, uma comprimida (40 kN) e outra tracionada (40 kN), montante tracionado (20 kN). Pés a ±(d₀/2)·cotg 45° ± d/(2·sen 45°):
    /// afastamento de 17,4 mm de cada lado. N_Rd·sen θ = k_g·k_p·f_y·t₀²·(1,8 + 10,2·d_m/d₀)/1,10 com d_m a média e g o maior;
    /// as trações somam 20 + 40·sen 45° = 48,3 kN.
    /// </summary>
    [Fact]
    public void No_KT_soma_as_componentes_de_mesmo_sinal()
    {
        var (d0, t0) = (0.1683, 0.00475);
        var s45 = Math.Sqrt(0.5);
        var braces = new[]
        {
            new TubeBrace(1, 0.0603, 0.003, Math.PI / 4, 0, 40, 0.005) { Lean = -s45 },
            new TubeBrace(2, 0.0483, 0.003, Math.PI / 2, 20, 0, 0.005),
            new TubeBrace(3, 0.0603, 0.003, Math.PI / 4, 40, 0, 0.005) { Lean = s45 },
        };
        var gaps = TubeJointDesign.Gaps(d0, braces);
        var gap = d0 / 2 - 0.0603 / (2 * s45) - 0.0483 / 2;
        Assert.All(gaps, x => Assert.Equal(gap, x, 9));
        Assert.Equal(0.01736, gap, 5);
        var gamma = d0 / (2 * t0);
        var kg = Math.Pow(gamma, 0.2) * (1 + 0.024 * Math.Pow(gamma, 1.2) / (1 + Math.Exp(0.5 * gap / t0 - 1.33)));
        var resist = kg * 250e3 * t0 * t0 * (1.8 + 10.2 * ((0.0603 * 2 + 0.0483) / 3) / d0) / 1.10;
        var area = Math.PI * (d0 * d0 - Math.Pow(d0 - 2 * t0, 2)) / 4;
        var trail = TubeJointDesign.Check(d0, t0, area, "MR250", 0, braces, "MR250").All().ToList();
        var tension = trail.Single(x => x.Title == "Plastificação da face do banzo (soma das trações)");
        Assert.Equal(resist, tension.Value, 6);
        Assert.Equal((20 + 40 * s45) / resist, tension.Verdict!.Utilization, 9);
        Assert.True(trail.Single(x => x.Title == "Domínio de validade do nó").Verdict!.Ok);
    }

    /// <summary>Banzo contínuo com montante e duas diagonais do mesmo lado: uma ligação só, nó KT com as três barras.</summary>
    [Fact]
    public void Montante_entre_duas_diagonais_sai_num_no_KT()
    {
        var model = new StructuralModel();
        var steel = SteelGrades.MR250.ToCoreMaterial();
        var (chord, web, post) = (P("Tubo Ø 168,30 x 4,75"), P("Tubo Ø 60,30 x 3,00"), P("Tubo Ø 48,30 x 3,00"));
        var n = new[] { model.AddNode(1, -1, 0, 0), model.AddNode(2, 0, 0, 0), model.AddNode(3, 1, 0, 0), model.AddNode(4, -1, 0, 1), model.AddNode(5, 0, 0, 1), model.AddNode(6, 1, 0, 1) };
        model.AddMember(new Member(1, n[0], n[1], chord, steel) { Design = new MemberDesign { Role = MemberRole.Beam } });
        model.AddMember(new Member(2, n[1], n[2], chord, steel) { Design = new MemberDesign { Role = MemberRole.Beam } });
        model.AddMember(new Member(3, n[1], n[3], web, steel) { Design = new MemberDesign { Role = MemberRole.Brace } });
        model.AddMember(new Member(4, n[1], n[4], post, steel) { Design = new MemberDesign { Role = MemberRole.Brace } });
        model.AddMember(new Member(5, n[1], n[5], web, steel) { Design = new MemberDesign { Role = MemberRole.Brace } });
        var made = BracingTemplates.Generate(model, new ConnectionPreference(), nodes: new HashSet<int> { 2 });
        var joint = Assert.Single(made.Connections.OfType<GenericConnection>());
        Assert.Equal(nameof(BracingTemplates.TubeJoint), joint.Template);
        Assert.Equal(3, BracingTemplates.ReadTubeJoint(model, joint)!.Value.Braces.Count);

        // Área líquida: diagonal soldada em todo o contorno, C_t = 1 e A_e = A_g (NBR 8800:2024, 5.2.5).
        model.Connections = [joint];
        var net = new ConnectionNetSections(model).At(3, atStart: true)!;
        Assert.True(net.Welded && net.Tube);
        Assert.Equal(1.0, net.Ct(5.4e-4));
        Assert.Equal(5.4e-4, net.NetArea(5.4e-4));
    }

    /// <summary>
    /// Diagonal Ø 60,3 × 3,0 a 45° numa cartela soldada na face de pilar 100 × 100 × 4,75 (MR250, cartela A36), 60 kN de
    /// tração. A parede do pilar segue a tabela 7.12 da EN 1993-1-8 (chapa longitudinal): N_Rd = f_y0·t₀²/(1 − t₁/b₀)·
    /// (2·h₁/b₀ + 4·√(1 − t₁/b₀))/1,10, com N_⊥ = 60·sen 45° e o momento das componentes ao longo do pilar (60·cos 45°·b₀/2)
    /// num binário de duas metades da cartela. O gerador alonga a cartela até a parede passar; com 150 kN nem a mais
    /// longa passa, e a saída proposta é a chapa de reforço na face (t_p no lugar de t₀, b_p = b₀ − 2·t₀, tabela 7.14).
    /// </summary>
    [Theory]
    [InlineData(60.0)]
    [InlineData(150.0)]
    public void Cartela_na_face_de_pilar_tubular_cresce_ou_propoe_reforco(double f)
    {
        var model = new StructuralModel();
        var steel = SteelGrades.MR250.ToCoreMaterial();
        var (column, web) = (P("Tubo 100 x 100 x 4,75"), P("Tubo Ø 60,30 x 3,00"));
        var n = new[] { model.AddNode(1, 0, 0, 0), model.AddNode(2, 0, 0, 4), model.AddNode(3, 0, 0, 8), model.AddNode(4, 3, 0, 7) };
        model.AddMember(new Member(1, n[0], n[1], column, steel) { Design = new MemberDesign { Role = MemberRole.Column } });
        model.AddMember(new Member(2, n[1], n[2], column, steel) { Design = new MemberDesign { Role = MemberRole.Column } });
        model.AddMember(new Member(3, n[1], n[3], web, steel) { Design = new MemberDesign { Role = MemberRole.Brace } });
        model.AddSupport(Support.Pinned(n[0]));
        var forces = new Axial(m => m == 3 ? f : 0);
        model.Connections = BracingTemplates.Generate(model, new ConnectionPreference(Welded: true), forces, nodes: new HashSet<int> { 2 }).Connections;
        var c = Assert.IsType<GenericConnection>(Assert.Single(model.Connections));
        Assert.Equal(nameof(BracingTemplates.Gusset), c.Template);
        var trail = BracingDesign.Governing(model, forces, c)!.Value.Trail!;
        var wall = trail.All().Single(x => x.Title == "Parede do tubo sob a cartela (barra 1)" || x.Title == "Parede do tubo sob a cartela (barra 2)");
        var h1 = wall.Symbols!.Single(x => x.Name == "h₁").Value;
        var t1 = c.Operations.OfType<PlateOperation>().Single(o => o.Name == "Cartela").Thickness;
        double Rd(double l, double t, double b, double fy) => fy * t * t / (1 - t1 / b) * (2 * l / b + 4 * Math.Sqrt(1 - t1 / b)) / 1.10;
        double U(double t, double b, double fy) => f * Math.Sqrt(0.5) / Rd(h1, t, b, fy) + f * Math.Sqrt(0.5) * 0.05 / (h1 / 2 * Rd(h1 / 2, t, b, fy));
        Assert.Equal(U(0.00475, 0.1, 250e3), wall.Verdict!.Utilization, 6);
        if (f < 100)
        {
            Assert.True(wall.Verdict.Ok);
            Assert.True(h1 > 0.15, $"h₁ = {h1}"); // cresceu além da cartela da diagonal
            return;
        }

        Assert.False(wall.Verdict.Ok);
        var proposal = trail.All().Single(x => x.Title == "Saída proposta").Comment!;
        Assert.StartsWith("Recomendado: chapa de reforço de 16 mm", proposal, StringComparison.Ordinal); // t_p ≥ 2·t₁ com cartela de 8 mm
        // Com reforço, N_Rd e M_Rd também ficam limitados pelas paredes laterais (tabelas 7.11 e 7.14, ℓ_p no lugar de h₁, f_b = χ·f_y0).
        var bp = 0.1 - 2 * 0.00475;
        var lp = h1 + Math.Sqrt(bp * (bp - t1));
        var reinforced = BracingDesign.ChordWall(model, forces, c, [model.Members.First(m => m.Id == 3)], plate: 0.016, plateLength: lp)!;
        var sideN = reinforced.Symbols!.Single(x => x.Name == "N_paredes").Value;
        var sideM = reinforced.Symbols!.Single(x => x.Name == "M_paredes").Value;
        var expected = f * Math.Sqrt(0.5) / Math.Min(Rd(h1, 0.016, bp, 250e3), sideN) + f * Math.Sqrt(0.5) * 0.05 / Math.Min(h1 / 2 * Rd(h1 / 2, 0.016, bp, 250e3), sideM);
        Assert.Equal(expected, reinforced.Verdict!.Utilization, 6);
        Assert.True(reinforced.Verdict.Ok);

        // Chapa de 25 mm com ℓ_p = 490 mm: a face pela 7.12 passaria de 2000 kN, mas as paredes laterais cedem antes (OpenSees:
        // colapso 1676 kN). Linha das paredes de β = 1 da EN 1993-1-8, tabela 7.11, com ℓ_p no lugar de h₁: λ = 3,46·(100/4,75 − 2)
        // /(π·√(200 000/250)) = 0,742, curva c: χ = 0,699, f_b = 174,7 MPa; N = 174,7·4,75·(2·490 + 10·4,75)/1,10 = 774,9 kN.
        var thick = BracingDesign.ChordWall(model, forces, c, [model.Members.First(m => m.Id == 3)], plate: 0.025, plateLength: 0.49)!;
        var lambda = 3.46 * (100 / 4.75 - 2) / (Math.PI * Math.Sqrt(200e6 / 250e3));
        var phi = 0.5 * (1 + 0.49 * (lambda - 0.2) + lambda * lambda);
        var fb = 250e3 / (phi + Math.Sqrt(phi * phi - lambda * lambda));
        Assert.Equal(774.9, fb * 0.00475 * (2 * 0.49 + 10 * 0.00475) / 1.10, 1);
        Assert.Equal(fb * 0.00475 * (2 * 0.49 + 10 * 0.00475) / 1.10, thick.Symbols!.Single(x => x.Name == "N_Rd").Value, 6);
        Assert.Equal(thick.Symbols!.Single(x => x.Name == "N_paredes").Value, thick.Symbols!.Single(x => x.Name == "N_Rd").Value, 9);
    }

    /// <summary>
    /// Banzo de tubo fino com o travamento em outro plano: nem a cartela de 4·d₀ passa numa parede só, e o gerador atravessa o
    /// tubo. À mão: d₀ = 114,3, t₀ = 3,35 (d₀/t₀ = 34,1), f_y = 250 MPa; φ·R_n = 0,85·f_y·t₀²·[7,2·(1 + 0,7·η) + 10,2·(1 +
    /// 0,6·η)] (Packer, Steel Tube Institute, 2015): 2,385·(12,24 + 16,32) = 68,1 kN com η = 1.
    /// </summary>
    [Fact]
    public void Cartela_passante_no_tubo_circular()
    {
        const double f = 45;
        var model = new StructuralModel();
        var (steel, chord) = (SteelGrades.MR250.ToCoreMaterial(), P("Tubo Ø 114,30 x 3,35"));
        var n = new[] { model.AddNode(1, -3, 0, 5), model.AddNode(2, 0, 0, 5), model.AddNode(3, 3, 0, 5), model.AddNode(4, 0, 6, 2.667), model.AddNode(5, 0, 0, 2.667) };
        model.AddMember(new Member(1, n[0], n[1], chord, steel));
        model.AddMember(new Member(2, n[1], n[2], chord, steel));
        model.AddMember(new Member(3, n[1], n[3], P("Tubo Ø 114,30 x 3,00"), steel) { Design = new MemberDesign { Role = MemberRole.Brace } });
        model.AddMember(new Member(4, n[1], n[4], P("Tubo Ø 101,60 x 2,25"), steel) { Design = new MemberDesign { Role = MemberRole.Brace } });
        model.AddSupport(Support.Pinned(n[0]));
        var forces = new Axial(m => m == 3 ? f : m == 4 ? -5 : 0);
        model.Connections = BracingTemplates.Generate(model, new ConnectionPreference(Welded: true), forces, nodes: new HashSet<int> { 2 }).Connections;
        var c = Assert.Single(model.Connections.OfType<GenericConnection>(), x => x.Template == nameof(BracingTemplates.Gusset));
        var plate = c.Operations.OfType<PlateOperation>().Single(o => o.Name == "Cartela passante");
        var welds = c.Operations.OfType<WeldOperation>().Where(w => w.Part == plate.Id && w.Target == c.SupportingMember).ToList();
        Assert.Equal(2, welds.Count);
        Assert.Equal(welds[0].Weld, welds[1].Weld);

        var wall = BracingDesign.Governing(model, forces, c)!.Value.Trail!.All().Single(x => x.Title.StartsWith("Parede do tubo sob a cartela passante", StringComparison.Ordinal));
        var eta = Math.Min(welds[0].Weld.Length / 0.1143, 2.5);
        double Rd(double e) => 0.85 * 250e3 * 0.00335 * 0.00335 * (7.2 * (1 + 0.7 * e) + 10.2 * (1 + 0.6 * e));
        Assert.Equal(68.1, Rd(1), 1);
        var rd = Rd(eta);
        Assert.Equal(rd, wall.Symbols!.Single(x => x.Name == "N_Rd").Value, 6);
        Assert.Equal(f / rd, wall.Verdict!.Utilization, 6);
        Assert.True(wall.Verdict.Ok);
        Assert.DoesNotContain(BracingDesign.Governing(model, forces, c)!.Value.Trail!.All(), x => x.Verdict is { Ok: false });

        // A proposta do projeto conta com a cartela: o montante soldado não fica pendente por "nó em vários planos".
        var proposal = ConnectionChoices.Propose(model.WithConnections([]), forces, cancel: TestContext.Current.CancellationToken);
        Assert.Contains(proposal.Connections.OfType<GenericConnection>(), x => x.Template == nameof(BracingTemplates.TubeJoint));
        Assert.Contains(proposal.Connections.OfType<GenericConnection>(), x => x.Template == nameof(BracingTemplates.Gusset));
        Assert.DoesNotContain(proposal.Unresolved, u => u.Node == 2);

        // A chapa sai do outro lado do banzo, com sobra para o cordão.
        var behind = ConnectionGeometry.Plates(model, c).Single(x => x.Part == plate.Id).Faces.SelectMany(x => x);
        var away = BracingTemplates.Away(model.Members.First(m => m.Id == 3), 2);
        Assert.True(behind.Min(q => Vector3.Dot(q - new Vector3(0, 0, 5), away)) < -0.05715 - welds[0].Weld.Leg);
    }

    /// <summary>Nó K isolado: banzo 1–2 contínuo no nó 2, diagonais 3 (tracionada, +f) e 4 (comprimida, −f) a 53,13°, banzo comprimido a 2·f.</summary>
    internal static (StructuralModel Model, Axial Forces) KNode(string chordName, string webName, double f)
    {
        var model = new StructuralModel();
        var steel = SteelGrades.MR250.ToCoreMaterial();
        var (chord, web) = (P(chordName), P(webName));
        var n = new[] { model.AddNode(1, -1, 0, 0), model.AddNode(2, 0, 0, 0), model.AddNode(3, 1, 0, 0), model.AddNode(4, -0.75, 0, 1), model.AddNode(5, 0.75, 0, 1) };
        model.AddMember(new Member(1, n[0], n[1], chord, steel) { Design = new MemberDesign { Role = MemberRole.Beam } });
        model.AddMember(new Member(2, n[1], n[2], chord, steel) { Design = new MemberDesign { Role = MemberRole.Beam } });
        model.AddMember(new Member(3, n[1], n[3], web, steel) { Design = new MemberDesign { Role = MemberRole.Brace } });
        model.AddMember(new Member(4, n[1], n[4], web, steel) { Design = new MemberDesign { Role = MemberRole.Brace } });
        return (model, new Axial(m => m switch { 3 => f, 4 => -f, _ => -2 * f }));
    }

    /// <summary>
    /// Nó K de tubo circular fora do domínio da tabela 7.1 (banzo Ø 168,3 × 8,0, diagonais Ø 31,75 × 3,35, d₁/d₀ = 0,19 &lt; 0,2, 45 kN): a
    /// verificação reprova e propõe a cartela soldada no banzo, já verificada, sem mexer no modelo. A parede do banzo sob
    /// a cartela segue a tabela 7.5 (chapa longitudinal): N_Rd = 5·k_p·f_y0·t₀²·(1 + 0,25·h₁/d₀)/1,10 e M_ip,Rd = h₁·N_Rd;
    /// no nó K as componentes perpendiculares se anulam e fica o momento das componentes ao longo do banzo (0,6·45·2 kN)
    /// com braço d₀/2.
    /// </summary>
    [Fact]
    public void No_de_tubo_fora_do_dominio_propoe_cartela_no_banzo()
    {
        var (model, forces) = KNode("Tubo Ø 168,30 x 8,00", "Tubo Ø 31,75 x 3,35", 45);
        model.Connections = BracingTemplates.Generate(model, new ConnectionPreference(), forces).Connections;
        var joint = Assert.IsType<GenericConnection>(Assert.Single(model.Connections));
        var r = Assert.Single(ConnectionChecks.Run(model, forces));
        Assert.False(r.Trail!.Verdict!.Ok);
        Assert.False(r.Trail.All().Single(x => x.Title == "Domínio de validade do nó").Verdict!.Ok);
        var proposal = r.Trail.All().Single(x => x.Title == "Saída proposta");
        Assert.Null(proposal.Verdict);
        Assert.StartsWith("Recomendado: cartela soldada no banzo", proposal.Comment, StringComparison.Ordinal);
        Assert.Equal(nameof(BracingTemplates.TubeJoint), Assert.IsType<GenericConnection>(Assert.Single(model.Connections)).Template); // nada trocado

        var remedy = TubeJoints.Remedies(model, forces, joint, r.Trail.Verdict.Utilization)[0];
        Assert.Equal(TubeJoints.Gusset, remedy.Kind);
        Assert.True(remedy.Utilization <= 1);

        // A parede do banzo na cartela proposta, em conta fechada.
        var gusset = BracingTemplates.GussetInstead(model, forces, joint)!;
        var wall = BracingDesign.Governing(model, forces, gusset)!.Value.Trail!.All().Single(x => x.Title == "Parede do tubo sob a cartela (barra 1)");
        var h1 = wall.Symbols!.Single(x => x.Name == "h₁").Value;
        var (d0, t0) = (0.1683, 0.008);
        var area = P("Tubo Ø 168,30 x 8,00").Area;
        var np = 90 / area / 250e3;
        var nRd = 5 * (1 - 0.3 * np * (1 + np)) * 250e3 * t0 * t0 * (1 + 0.25 * h1 / d0) / 1.10;
        Assert.Equal(0, wall.Symbols!.Single(x => x.Name == "N_⊥").Value, 9);
        Assert.Equal(2 * 45 * 0.6 * d0 / 2 / (h1 * nRd), wall.Verdict!.Utilization, 6);
    }

    /// <summary>
    /// Nó K em tubo quadrado que reprova na face do banzo (100 × 100 × 3,0, diagonais 50 × 50 × 3,0, 50 kN): a cartela não
    /// passa (o momento das diagonais na face fina do banzo, tabela 7.12) e a saída é o banzo 100 × 100 × 4,25 do mesmo
    /// catálogo (β = 0,5: face limitada por (N_7.10 + 2·N_7.11)/3). O aproveitamento do nó que a troca pelo mais leve lê (<see cref="TubeJoints.Check"/>) é o mesmo da
    /// verificação das ligações.
    /// </summary>
    [Fact]
    public void No_de_tubo_quadrado_que_reprova_propoe_banzo_mais_espesso()
    {
        var (model, forces) = KNode("Tubo 100 x 100 x 3,00", "Tubo 50 x 50 x 3,00", 50);
        var result = Assert.Single(TubeJoints.Check(model, forces));
        Assert.Equal(2, result.Node);
        Assert.True(result.Utilization > 1);
        var remedy = Assert.Single(result.Remedies);
        Assert.Equal(TubeJoints.ThickerChord, remedy.Kind);
        Assert.Equal("Tubo 100 x 100 x 4,25", remedy.Designation);
        Assert.True(remedy.Utilization <= 1);

        model.Connections = BracingTemplates.Generate(model, new ConnectionPreference(), forces).Connections;
        var r = Assert.Single(ConnectionChecks.Run(model, forces));
        Assert.Equal(result.Utilization, r.Trail!.Verdict!.Utilization, 12);
        Assert.Contains("banzo Tubo 100 x 100 x 4,25", r.Trail.All().Single(x => x.Title == "Saída proposta").Comment, StringComparison.Ordinal);
        var (thicker, same) = KNode("Tubo 100 x 100 x 4,25", "Tubo 50 x 50 x 3,00", 50);
        Assert.Empty(TubeJoints.Check(thicker, same, remedies: true).SelectMany(x => x.Remedies));
    }

    internal sealed class Axial(Func<int, double> n) : IDesignForces
    {
        public IReadOnlyList<DesignCombination> Combinations { get; } = new[] { new DesignCombination("ELU1", true), new DesignCombination("ELU2", true) };

        public IReadOnlyList<SectionForces> Stations(int memberId, string combination)
        {
            var f = (combination == "ELU1" ? 1 : -0.5) * n(memberId);
            return new[] { new SectionForces(0, f, 0, 0, 0, 0, 0), new SectionForces(1, f, 0, 0, 0, 0, 0) };
        }
    }

    /// <summary>
    /// Cobertura em tubos: tesoura Warren de 6 m com banzos Ø 114,3 × 4,75 e diagonais Ø 60,3 × 3,0 entre dois pilares
    /// 100 × 100 × 4,75, terças U enrijecido nos nós do banzo de cima. Toda ponta de barra que não continua ganha ligação:
    /// diagonais soldadas direto no banzo (nós K), banzos e a diagonal de ponta na cartela do pilar, terças na chapa de
    /// apoio sobre o tubo. Nada se cruza e as verificações passam.
    /// </summary>
    /// <remarks>
    /// Com <paramref name="endPost"/>, o pilar para no banzo de baixo e um montante Ø 60,3 sobe até o banzo de cima: o
    /// montante assenta numa chapa de topo do pilar e, em cima, é soldado no banzo prolongado e tampado (canto em T). Com
    /// <paramref name="boxPurlin"/>, as terças são tubos 100 × 50 soldados direto em cima do banzo (EN 1993-1-8, tabela
    /// 7.5). Com <paramref name="square"/>, banzos 100 × 100 × 4,75 e diagonais 50 × 50 × 3,0 a 45° (EN 1993-1-8, 7.5: nós
    /// K com afastamento de 29 mm, dentro de 0,5·(1 − β)·b₀ a 1,5·(1 − β)·b₀).
    /// </remarks>
    [Theory]
    [InlineData(false, false, false)]
    [InlineData(true, false, false)]
    [InlineData(false, true, false)]
    [InlineData(false, false, true)]
    public void Cobertura_em_tubos_sai_toda_ligada(bool endPost, bool boxPurlin, bool square)
    {
        var model = new StructuralModel();
        var steel = SteelGrades.MR250.ToCoreMaterial();
        var (chord, web, column, purlin) = (P(square ? "Tubo 100 x 100 x 4,75" : "Tubo Ø 114,30 x 4,75"), P(square ? "Tubo 50 x 50 x 3,00" : "Tubo Ø 60,30 x 3,00"), P("Tubo 100 x 100 x 4,75"), P(boxPurlin ? "Tubo 100 x 50 x 3,00" : "Ue 150 x 60 x 20 x 2,25"));
        var (id, nid) = (1, 1);
        Node N(double x, double y, double z) => model.Nodes.FirstOrDefault(n => Math.Abs(n.X - x) + Math.Abs(n.Y - y) + Math.Abs(n.Z - z) < 1e-9) ?? model.AddNode(nid++, x, y, z);
        void Bar(double x0, double z0, double x1, double z1, Section s, MemberRole role, double y0 = 0, double y1 = 0) =>
            model.AddMember(new Member(id++, N(x0, y0, z0), N(x1, y1, z1), s, steel) { Design = new MemberDesign { Role = role } });
        // Warren: o banzo de seis nós fica embaixo; com montante de ponta, em cima (as diagonais de ponta saem do pé do montante).
        var a = square ? 1.0 : 0.75;
        var five = Enumerable.Range(0, (int)Math.Round(3 / a) + 1).Select(k => 2 * a * k).ToArray();
        var six = five.Skip(1).Select(x => x - a).Prepend(0).Append(6).ToArray();
        var (zSix, zFive) = endPost ? (5.0, 4.0) : (4.0, 5.0);
        for (var i = 0; i + 1 < five.Length; i++)
        {
            Bar(five[i], zFive, five[i + 1], zFive, chord, MemberRole.Beam);
        }

        for (var i = 0; i + 1 < six.Length; i++)
        {
            Bar(six[i], zSix, six[i + 1], zSix, chord, MemberRole.Beam);
        }

        for (var i = 1; i < six.Length - 1; i++)
        {
            Bar(six[i], zSix, six[i] - a, zFive, web, MemberRole.Brace);
            Bar(six[i], zSix, six[i] + a, zFive, web, MemberRole.Brace);
        }

        foreach (var x in new[] { 0.0, 6 })
        {
            Bar(x, 0, x, 4, column, MemberRole.Column);
            Bar(x, 4, x, 5, endPost ? web : column, endPost ? MemberRole.Brace : MemberRole.Column);
            model.AddSupport(Support.Pinned(N(x, 0, 0)));
        }

        foreach (var x in (endPost ? six : five)[1..^1])
        {
            Bar(x, 5, x, 5, purlin, MemberRole.Purlin, 0, 5);
        }

        var forces = new Axial(m => model.Members.First(x => x.Id == m).Design!.Role switch { MemberRole.Purlin => 2, MemberRole.Brace => 30, _ => 50 });
        var made = ConnectionGenerator.GeneratePreferred(model, new ConnectionPreference(), forces);
        model.Connections = made.Connections;
        var linked = made.Connections.SelectMany(c => new[] { c.SupportedMember, c.SupportingMember }.Concat((c as GenericConnection)?.OtherMembers ?? []).Select(m => (c.Node, m))).ToHashSet();
        foreach (var m in model.Members.Where(m => m.Design?.Role != MemberRole.Column))
        {
            foreach (var end in new[] { m.Start, m.End }.Where(n => n.Z > 0.1 && !(m.Design?.Role == MemberRole.Purlin && n.Y > 1)))
            {
                var continues = model.Members.Any(o => o != m && o.Section.Name == m.Section.Name && (o.Start == end || o.End == end)
                    && Math.Abs(Math.Abs((o.End.X - o.Start.X) * (m.End.X - m.Start.X) + (o.End.Z - o.Start.Z) * (m.End.Z - m.Start.Z))
                        - o.Length * m.Length) < 1e-6);
                Assert.True(continues || linked.Contains((end.Id, m.Id)), $"barra {m.Id} sem ligação no nó {end.Id}");
            }
        }

        Assert.Equal(endPost ? 9 : square ? 5 : 7, made.Connections.OfType<GenericConnection>().Count(c => c.Template == nameof(BracingTemplates.TubeJoint)));
        Assert.Equal(endPost ? 2 : 0, made.Connections.OfType<GenericConnection>().Count(c => c.Template == nameof(BracingTemplates.TubeCap)));
        Assert.Equal(boxPurlin ? 3 : 0, made.Connections.OfType<GenericConnection>().Count(c => c.Template == nameof(BracingTemplates.TubePurlin)));
        Assert.Empty(ConnectionInterference.Find(model));
        // Só a parede do pilar de tubo sob a cartela pode reprovar (50 kN do banzo na face de 4,75 mm), e então com saída proposta.
        Assert.All(ConnectionChecks.Run(model, forces), r =>
        {
            var failed = r.Trail!.All().Where(x => x.Verdict is { Ok: false } && x.Steps.Count == 0).ToList();
            Assert.True(r.Problem is null && failed.All(x => x.Title.StartsWith("Parede do tubo sob a cartela", StringComparison.Ordinal)),
                $"ligação {r.Connection.Id}: {r.Problem} {string.Join("; ", failed.Select(x => x.Title + " " + x.Verdict!.Utilization.ToString("0.00")))}");
            Assert.True(failed.Count == 0 || r.Trail.All().Any(x => x.Title == "Saída proposta" && x.Comment!.StartsWith("Recomendado:", StringComparison.Ordinal)), $"ligação {r.Connection.Id} sem saída");
        });
    }

    /// <summary>
    /// Nó X circular (EN 1993-1-8, tabela 7.2): banzo 168,3 × 5,0 sem compressão, diagonal 88,9 × 4,0 a 90° com outra do outro
    /// lado. β = 0,528: o nó X dá 5,2/(1 − 0,81·β) = 9,09, abaixo do T/Y γ^0,2·(2,8 + 14,2·β²) = 11,9; a face fica com o X,
    /// N_Rd = 9,09·f_y0·t₀²/1,10. Sem a outra diagonal, volta ao T/Y.
    /// </summary>
    [Fact]
    public void No_X_circular_limita_a_face_pela_linha_do_no_X()
    {
        var (d0, t0, d1) = (0.1683, 0.005, 0.0889);
        var brace = new TubeBrace(1, d1, 0.004, Math.PI / 2, 0, 40, 0.005) { Crossed = true };
        var beta = d1 / d0;
        var x = 250e3 * t0 * t0 * 5.2 / (1 - 0.81 * beta) / 1.10;
        var t = Math.Pow(d0 / (2 * t0), 0.2) * 250e3 * t0 * t0 * (2.8 + 14.2 * beta * beta) / 1.10;
        Assert.True(x < t);
        var face = TubeJointDesign.Check(d0, t0, 0.0026, "MR250", 0, [brace], "MR250").All().First(s => s.Title == "Plastificação da face do banzo (barra 1)");
        Assert.Equal(x, face.Value, 6);
        var alone = TubeJointDesign.Check(d0, t0, 0.0026, "MR250", 0, [brace with { Crossed = false }], "MR250").All().First(s => s.Title == "Plastificação da face do banzo (barra 1)");
        Assert.Equal(t, alone.Value, 6);
    }

    /// <summary>
    /// Diagonais de tubo dos dois lados do banzo no mesmo plano formam nó X; do mesmo lado, não. O outro trecho do banzo não é
    /// diagonal: nem um fio fora da reta (coordenadas arredondadas da treliça girada), nem dobrando 8,5° no nó.
    /// </summary>
    [Theory]
    [InlineData(0)]
    [InlineData(-2e-8)]
    [InlineData(-0.3)]
    public void Diagonal_do_outro_lado_do_banzo_marca_no_X(double drop)
    {
        var model = new StructuralModel();
        var steel = Reacao.Catalogs.Materials.SteelGrades.MR250.ToCoreMaterial();
        var tube = BracingDesignTests.Profile(ProfileShape.CircularTube, 80, 120, "d");
        var node = model.AddNode(1, 0, 0, 0);
        var chord = new Member(1, model.AddNode(2, -2, 0, 0), node, tube, steel);
        model.AddMember(chord);
        model.AddMember(new Member(2, node, model.AddNode(3, 2, 0, drop), tube, steel));
        var up = new Member(3, node, model.AddNode(4, 0, 0, 1), tube, steel);
        model.AddMember(up);
        Assert.False(BracingDesign.Crossed(model, 1, chord, up));
        model.AddMember(new Member(4, node, model.AddNode(5, 1, 0, 1), tube, steel));
        Assert.False(BracingDesign.Crossed(model, 1, chord, up));
        model.AddMember(new Member(5, node, model.AddNode(6, 0, 0, -1), tube, steel));
        Assert.True(BracingDesign.Crossed(model, 1, chord, up));
    }

    /// <summary>
    /// Nó K retangular com sobreposição (EN 1993-1-8, tabelas 7.8 e 7.10): banzo 100 × 100 × 5, diagonais 90 × 90 × 4 a 60°.
    /// Afastar o nó pediria e ≈ 47 mm (acima de 0,25·h₀); com os eixos no eixo do banzo os pés se sobrepõem em
    /// λ_ov = −g/(h_i/sen θ_i) ≈ 44 %. Ruptura da diagonal que sobrepõe, com λ_ov &lt; 50 %:
    /// N_i,Rd = f_y·t_i·(b_eff + b_e,ov + 2·h_i·λ_ov/50 − 4·t_i)/1,10, b_eff = 10/(b₀/t₀)·t₀/t_i·b_i = 56,25 mm e
    /// b_e,ov = 10/(b_j/t_j)·b_i = 40 mm; a sobreposta tem a mesma resistência (mesma seção).
    /// </summary>
    [Fact]
    public void No_K_retangular_com_sobreposicao()
    {
        var a = Math.PI / 3;
        var braces = new[]
        {
            new RhsBrace(1, 0.09, 0.09, 0.004, false, a, -Math.Cos(a), 60, 0, 0.005),
            new RhsBrace(2, 0.09, 0.09, 0.004, false, a, Math.Cos(a), 0, 60, 0.005),
        };
        var g = RhsJointDesign.Gaps(0.1, braces)[0];
        var lov = -g / (0.09 / Math.Sin(a)) * 100;
        Assert.InRange(lov, 25, 50);
        var trail = RhsJointDesign.Check(0.1, 0.1, 0.005, 0.0019, "MR250", 0, braces, "MR250").All().ToList();
        var range = trail.Single(x => x.Title == "Domínio de validade do nó");
        Assert.True(range.Verdict!.Ok, range.Comment);
        Assert.Equal(lov, range.Symbols!.Single(x => x.Name == "λ_ov (%)").Value, 6);
        var expected = 250e3 * 0.004 * (0.05625 + 0.04 + 2 * 0.09 * lov / 50 - 0.016) / 1.10;
        Assert.Equal(expected, trail.Single(x => x.Title == "Ruptura da diagonal, nó com sobreposição (barra 1)").Value, 6);
        Assert.Equal(expected, trail.Single(x => x.Title == "Ruptura da diagonal, nó com sobreposição (barra 2)").Value, 6);
        Assert.DoesNotContain(trail, x => x.Title.StartsWith("Plastificação", StringComparison.Ordinal));
    }

    /// <summary>
    /// n_p do nó de tubo com o momento do banzo (EN 1993-1-8:2005, tabela 7.2: σ_p,Ed = N/A + M/W_el). Banzo Ø 114,3 × 6,35
    /// com 100 kN de compressão e M_y = 4 kN·m no nó: compressão equivalente 100 + 4·A/W_el, com
    /// W_el = π·(d⁴ − (d − 2t)⁴)/(32·d). Ponte OpenSees (26/12): T a 90° com banzo a 0,8 de A·f_y deu 0,89 só com N em n_p.
    /// </summary>
    [Fact]
    public void Compressao_do_banzo_soma_o_momento()
    {
        var chord = P("Tubo Ø 114,30 x 6,35");
        var m = new StructuralModel();
        var steel = SteelGrades.MR250.ToCoreMaterial();
        var o = m.AddNode(1, 0, 0, 0);
        var a = m.AddMember(new Member(1, m.AddNode(2, -1, 0, 0), o, chord, steel));
        m.AddMember(new Member(2, o, m.AddNode(3, 1, 0, 0), chord, steel));
        var cs = BracingDesign.Section(a)!;
        var (d, t) = (cs.Width, cs.Thickness);
        var w = Math.PI * (Math.Pow(d, 4) - Math.Pow(d - 2 * t, 4)) / (32 * d);
        Assert.Equal(100 + 4 * cs.Area / w, BracingDesign.ChordCompression(m, new Bent(), a, 1, cs, BracingTemplates.Kink), 6);
    }

    /// <summary>
    /// Momento da excentricidade do nó no banzo comprimido (EN 1993-1-8:2005, 5.1.5; interação da NBR 8800:2024, 5.5.1.2).
    /// Banzo Ø 114,3 × 4,75 e diagonais Ø 76,1 a 53,13° com ±60 kN: os pés só se afastam com e &gt; 0, e
    /// M = ΣN·cos θ·e = 2·60·0,6·e se divide ao meio entre os dois trechos iguais do banzo, comprimidos a 120 kN. Com o banzo
    /// tracionado (e as diagonais iguais) a norma dispensa o momento. M_Rd = Z·f_y/1,10, Z = (d³ − (d − 2t)³)/6.
    /// </summary>
    [Fact]
    public void Momento_da_excentricidade_entra_no_banzo_comprimido()
    {
        var (model, forces) = KNode("Tubo Ø 114,30 x 4,75", "Tubo Ø 76,10 x 2,65", 60);
        var trail = Assert.Single(TubeJoints.Check(model, forces, remedies: false)).Trail;
        var step = trail.All().Single(x => x.Id == "ligacao.contraventamento.no-tubo.excentricidade");
        var e = step.Symbols!.Single(x => x.Name == "e").Value;
        Assert.InRange(e, 0.005, 0.25 * 0.1143);
        Assert.Equal(2 * 60 * 0.6 * e / 2, step.Symbols!.Single(x => x.Name == "M_e").Value, 9);

        var nrd = new SteelMemberDesigner().Check(model, forces, [1], cancellationToken: TestContext.Current.CancellationToken).SelectMany(r => r.Checks).Single(k => k.Id == "nbr8800.compressao").Trail.Value;
        var (d, t) = (0.1143, 0.00475);
        var mrd = (Math.Pow(d, 3) - Math.Pow(d - 2 * t, 3)) / 6 * 250e3 / 1.10;
        Assert.InRange(120 / nrd, 0.2, 1);
        Assert.Equal(120 / nrd + 8.0 / 9 * 2 * 60 * 0.6 * e / 2 / mrd, step.Verdict!.Utilization, 6);

        var pulled = new Pulled(60);
        var without = Assert.Single(TubeJoints.Check(model, pulled, remedies: false)).Trail;
        Assert.DoesNotContain(without.All(), x => x.Id == step.Id);
    }

    private sealed class Pulled(double f) : IDesignForces
    {
        public IReadOnlyList<DesignCombination> Combinations { get; } = [new DesignCombination("ELU", true)];

        public IReadOnlyList<SectionForces> Stations(int memberId, string combination)
        {
            var n = memberId switch { 3 => f, 4 => -f, _ => 2 * f };
            return [new SectionForces(0, n, 0, 0, 0, 0, 0), new SectionForces(1, n, 0, 0, 0, 0, 0)];
        }
    }

    private sealed class Bent : IDesignForces
    {
        public IReadOnlyList<DesignCombination> Combinations { get; } = [new DesignCombination("ELU", true)];

        public IReadOnlyList<SectionForces> Stations(int memberId, string combination) =>
            [new SectionForces(0, -100, 0, 0, 0, 4, 0), new SectionForces(1, -100, 0, 0, 0, 4, 0)];
    }

    /// <summary>
    /// Chapa de topo do montante: faixas engastadas entre as paredes (à mão). Tubo de 100 × 4 sobre tubo de 200 × 8, chapa de
    /// 12,5 mm: m = 100 − 8 − 50 = 42 mm, q = t_p²·f_y/(2·m) = 465 kN/m, 4 lados de 96 mm, N_Rd = 465·0,384/1,10 = 162 kN.
    /// Paredes que coincidem passam a força pelo escoamento delas.
    /// </summary>
    [Fact]
    public void Chapa_de_topo_do_montante_leva_a_forca_pela_flexao()
    {
        static BraceSection Box(double b, double t) => new(BraceShape.RectangularTube, 4 * t * (b - t), b, t, 0, b);
        const double plate = 0.0125, fy = 250e3;
        var expected = plate * plate * fy / (2 * 0.042) * 4 * 0.096 / 1.10;
        Assert.Equal(expected, TubeCapDesign.TransferResistance(Box(0.2, 0.008), Box(0.1, 0.004), plate), 0.01 * expected);
        Assert.Equal(4 * 0.096 * 0.004 * fy / 1.10, TubeCapDesign.TransferResistance(Box(0.1, 0.004), Box(0.1, 0.004), plate), 0.01 * 350);

        // Pilar I: as paredes do tubo cruzam a alma ou ficam ao lado dela; a chapa mais grossa leva mais.
        var column = new BraceSection(BraceShape.ISection, 0.005, 0.3, 0.006, 0, 0.1, 0.009);
        Assert.True(TubeCapDesign.TransferResistance(column, Box(0.1, 0.004), 0.019) > TubeCapDesign.TransferResistance(column, Box(0.1, 0.004), plate));

        var l = new TubeCapLayout(0.23, plate, 0.006, 0.006);
        Assert.True(TubeCapDesign.Check(Box(0.2, 0.008), Box(0.1, 0.004), l, 0, 0.95 * expected, 0).Verdict!.Ok);
        Assert.False(TubeCapDesign.Check(Box(0.2, 0.008), Box(0.1, 0.004), l, 0, 1.05 * expected, 0).Verdict!.Ok);
        Assert.True(TubeCapDesign.Size(Box(0.2, 0.008), Box(0.1, 0.004), 0, 1.05 * expected, 0).Plate > plate);
    }
}
