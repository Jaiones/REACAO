using Reacao.Codes.Stability;

namespace Reacao.Codes.Tests.Stability;

/// <summary>
/// Estabilidade global (roteiro 4.4a): γz e α da NBR 6118:2023 (15.5.2, 15.5.3, 15.7.2) e B2 da NBR 8800:2024
/// (4.10.4, C.2.3). Valores calculados à mão pelas expressões dos itens citados; o pilar em balanço confere com a
/// solução fechada u = H·h³/(3·EI) (Timoshenko e Gere, Theory of Elastic Stability, 2. ed., 1961, 1.2).
/// </summary>
public class GlobalStabilityTests
{
    /// <summary>
    /// Três pavimentos a 3, 6 e 9 m, P_d = 1000 kN e H_d = 20 kN cada, u = 5, 12 e 18 mm:
    /// ΔM = 1000·0,035 = 35 kN·m; M_1 = 20·18 = 360 kN·m; γz = 1/(1 − 35/360) = 1,10769 → processo aproximado,
    /// majoração 0,95·γz = 1,05231.
    /// </summary>
    [Fact]
    public void GamaZ_de_tres_pavimentos()
    {
        var r = GlobalStability.GammaZ([new(3, 1000, 20, 0.005), new(6, 1000, 20, 0.012), new(9, 1000, 20, 0.018)]);
        Assert.Equal(1.0 / (1.0 - 35.0 / 360.0), r.GammaZ, 9);
        Assert.Equal(GammaZClass.Approximate, r.Class);
        Assert.Equal(0.95 * r.GammaZ, r.HorizontalFactor, 12);
        Assert.NotNull(r.Trail.Find("nbr6118.gamaz.majoracao"));
    }

    /// <summary>
    /// Pilar em balanço de 4 m, EI = 20 000 kN·m², H = 10 kN no topo: u = 10·64/60000 = 0,010667 m.
    /// Com P = 300 kN, γz = 1/(1 − P·h²/(3·EI)) = 1/(1 − 0,08) = 1,08696 → nós fixos.
    /// </summary>
    [Fact]
    public void GamaZ_do_pilar_em_balanco()
    {
        const double h = 4, ei = 20000, hd = 10, p = 300;
        var u = hd * h * h * h / (3 * ei);
        var r = GlobalStability.GammaZ([new(h, p, hd, u)]);
        Assert.Equal(1.0 / (1.0 - p * h * h / (3 * ei)), r.GammaZ, 12);
        Assert.Equal(GammaZClass.FixedNodes, r.Class);
        Assert.Equal(1.0, r.HorizontalFactor);
    }

    [Fact]
    public void GamaZ_instavel_recusa()
    {
        Assert.Throws<ArgumentException>(() => GlobalStability.GammaZ([new(3, 1000, 1, 0.01)]));
        Assert.Throws<ArgumentException>(() => GlobalStability.GammaZ([]));
        // Deslocamento contra a força horizontal: ΔM = 1000·(−0,01) = −10 e M₁ = 3, que dariam γz = 1/(1 + 10/3) = 0,23,
        // "nós fixos". A 15.5.3 da NBR 6118 não prevê γz < 1: recusa.
        var e = Assert.Throws<ArgumentException>(() => GlobalStability.GammaZ([new(3, 1000, 1, -0.01)]));
        Assert.Contains("ΔM negativo", e.Message);
    }

    /// <summary>
    /// Pilar equivalente: F = 60 kN uniforme em 9 m, topo a 18 mm → EI = 60·729/(8·0,018) = 303 750 kN·m².
    /// α = 9·√(3000/303750) = 0,89443; n = 3 → α1 = 0,5 → nós móveis. Com n = 5 e só pilares-parede, α1 = 0,7.
    /// </summary>
    [Fact]
    public void Alfa_com_pilar_equivalente()
    {
        var ei = GlobalStability.EquivalentStiffness(60, 9, 0.018);
        Assert.Equal(303750, ei, 6);
        var r = GlobalStability.Alpha(9, 3000, ei, 3);
        Assert.Equal(9 * Math.Sqrt(3000 / 303750.0), r.Alpha, 12);
        Assert.Equal(0.5, r.Limit, 12);
        Assert.False(r.FixedNodes);
        Assert.Equal(0.7, GlobalStability.Alpha(9, 3000, ei, 5, BracingSystem.WallsOnly).Limit);
        Assert.Equal(0.5, GlobalStability.Alpha(9, 3000, ei, 5, BracingSystem.FramesOnly).Limit);
        Assert.Equal(0.6, GlobalStability.Alpha(9, 3000, ei, 5).Limit);
    }

    /// <summary>
    /// Andar de 3 m, Δh = 5 mm, ΣN_Sd = 3000 kN, ΣH_Sd = 60 kN, toda a carga nos pilares de pórticos rígidos
    /// (ΣN_pr = ΣN_Sd, R_s = 1 − 0,15 = 0,85; NBR 8800:2024, C.2.3): termo = (1/0,85)·(0,005/3)·50 = 0,098039;
    /// B2 = 1,10870 → média deslocabilidade (limites 1,10 e 1,40, 4.10.4). Com EI e EA a 80 % (imperfeições de material), os
    /// limites passam a 1,13 e 1,55 (4.10.4.5) e o mesmo andar é de pequena deslocabilidade. Sem pórticos (R_s = 1):
    /// B2 = 1/(1 − 0,083333) = 1,09091 → pequena. Metade da carga nos pórticos: R_s = 0,925.
    /// </summary>
    [Fact]
    public void B2_e_classificacao()
    {
        var medium = GlobalStability.Sway([new(3, 0.005, 3000, 60, 3000), new(3, 0.002, 2000, 40, 2000)]);
        Assert.Equal(1.0 / (1.0 - 0.005 / 3 * 50 / 0.85), medium.Ratio, 12);
        Assert.Equal(SwayClass.Medium, medium.Class);
        Assert.Equal(2, medium.B2.Count);
        Assert.Equal(SwayClass.Small, GlobalStability.Sway([new(3, 0.005, 3000, 60, 3000)], withReducedStiffness: true).Class);

        var small = GlobalStability.Sway([new(3, 0.005, 3000, 60)]);
        Assert.Equal(1.0 / (1.0 - 0.005 / 3 * 50), small.Ratio, 12);
        Assert.Equal(SwayClass.Small, small.Class);

        Assert.Equal(1.0 / (1.0 - 0.005 / 3 * 50 / 0.925), GlobalStability.Sway([new(3, 0.005, 3000, 60, 1500)]).Ratio, 12);
        Assert.Equal(SwayClass.Large, GlobalStability.Sway([new(3, 0.02, 3000, 60)]).Class);
        Assert.Throws<ArgumentException>(() => GlobalStability.Sway([new(3, 0.005, 3000, 60, 4000)]));
    }

    /// <summary>
    /// Andar da altura da treliça da cobertura no galpão IBLab (0,5 m): Δh = −0,009 mm contra ΣH = 2,07 kN, com
    /// ΣN = 41,4 kN, dá (Δh/h)·(ΣN/ΣH) = 3,6·10⁻⁴ e B2 = 1 (Anexo C, C.2.3: sem amplificação); ΣN = 0 também. Com o
    /// termo grande (carga vertical que vence a rigidez), o deslocamento contra a força continua recusado.
    /// </summary>
    [Fact]
    public void B2_com_deslocamento_contra_a_forca_desprezivel_e_1()
    {
        var r = GlobalStability.Sway([new(5.5, 0.010, 26, 12.8), new(0.5, -0.000009, 41.4, 2.07), new(0.5, -0.000017, 0, 0.96)]);
        Assert.Equal(1.0 / (1.0 - 0.010 / 5.5 * 26 / 12.8), r.B2[0], 12);
        Assert.Equal(1.0, r.B2[1], 12);
        Assert.Equal(1.0, r.B2[2], 12);
        Assert.Throws<ArgumentException>(() => GlobalStability.Sway([new(3, -0.01, 50000, 10)]));
    }

    [Fact]
    public void Wind_versus_global_sway_follows_the_three_cases_of_11_3_3_4_1()
    {
        // NBR 6118:2023, 11.3.3.4.1, conta fechada: H = 6 m, n = 4 → θ1 = 1/(100·√6), θa = θ1·√((1 + 1/4)/2);
        // P = 1000 kN nos pavimentos de 3 e 6 m → M_desaprumo = θa·9000 = 29,05 kN·m.
        StoreyData[] Storeys(double h) => [new(3, 1000, h, 0), new(6, 1000, h, 0)];
        var thetaA = 1 / (100 * Math.Sqrt(6)) * Math.Sqrt(1.25 / 2);
        var wind = GlobalStability.WindVersusSway(Storeys(20), 6, 4);
        Assert.Equal(thetaA, wind.ThetaA, 12);
        Assert.Equal(thetaA * 9000, wind.SwayMoment, 9);
        Assert.Equal(180, wind.WindMoment, 9);
        Assert.Equal(SwayRule.WindOnly, wind.Rule); // 0,3·180 = 54 > 29,05
        Assert.Equal(SwayRule.Both, GlobalStability.WindVersusSway(Storeys(1), 6, 4).Rule); // 0,3·9 < 29,05 e 9 ≥ 0,3·29,05
        Assert.Equal(SwayRule.SwayOnly, GlobalStability.WindVersusSway(Storeys(0.9), 6, 4).Rule); // 8,1 < 8,72
        // Prédio baixo: θ1 limitado a 1/200 (H = 1 m daria 1/100).
        Assert.Equal(1.0 / 200 * Math.Sqrt(1.25 / 2), GlobalStability.WindVersusSway([new(1, 10, 1, 0)], 1, 4).ThetaA, 12);
    }

    /// <summary>
    /// Com a 2ª ordem calculada, a classificação usa a razão medida entre os deslocamentos de 2ª e de 1ª ordem (NBR 8800:2024,
    /// 4.10.4.8), que o B2 (C.2.3) só estima. O andar do caso vem do prédio de concreto que motivou a mudança (valores
    /// anônimos): h = 4,30 m, Δh₁ = 3,786 mm, Δh₂ = 3,852 mm, ΣN = 899 kN e ΣH = 0,593 kN; a fórmula dava termo 1,33
    /// ("instável"), e a razão é 1,017.
    /// </summary>
    [Fact]
    public void Measured_second_order_ratio_replaces_the_B2_estimate()
    {
        StoreyDrift storey = new(4.30, 3.786e-3, 899, 0.593, 899);
        Assert.Throws<ArgumentException>(() => GlobalStability.Sway([storey]));
        var measured = GlobalStability.Sway([storey with { SecondOrderDrift = 3.852e-3 }]);
        Assert.Equal(3.852 / 3.786, measured.Ratio, 12);
        Assert.Equal(SwayClass.Small, measured.Class);
        Assert.Equal("4.10.4.8", measured.Trail.Steps[0].Norm!.Item);

        // Andar que quase não anda: ΣN·Δh₂ até 0,05·ΣH·h não amplifica nada, por maior que seja a razão (μm sobre μm).
        Assert.Equal(1, GlobalStability.Sway([new(4.30, 5e-6, 517, 18.5, 517, 4.9e-5)]).Ratio);

        // Razão sem sentido (sinais opostos): volta à estimativa pelo B2, com o Δh₁.
        var fallback = GlobalStability.Sway([new(3, 0.005, 3000, 60, 0, -0.5)]);
        Assert.Equal(1.0 / (1.0 - 0.005 / 3 * 50), fallback.Ratio, 12);
    }
}
