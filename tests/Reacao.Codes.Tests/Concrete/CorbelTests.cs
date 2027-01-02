using Reacao.Codes.Concrete;
using Reacao.Codes.Concrete.Beams;
using Reacao.Codes.Concrete.Corbels;
using Reacao.Codes.Concrete.Foundations;

namespace Reacao.Codes.Tests.Concrete;

/// <summary>
/// Consolo curto e dente Gerber pelo modelo de bielas e tirantes da ABNT NBR 6118:2023 (22.3 e 22.5): conferido pelas
/// equações de equilíbrio do próprio modelo (solução fechada), sem exemplo numérico de livro.
/// </summary>
public class CorbelTests
{
    private static readonly ConcreteDesignParameters C30 = new(30);

    [Fact]
    public void Short_corbel_tie_balances_the_moment_at_the_compressed_node()
    {
        // Fd = 300 kN a 0,25 m da face, Hd = 60 kN, consolo 30 × 50 com d = 0,45, apoio de 0,15 m.
        var r = Corbel.Design(300, 60, 0.25, 0.30, 0.50, 0.45, 0.15, C30, gammaN: 1);
        var fcd1 = StrutAndTie.StrutStrength(StrutNode.Ccc, C30);
        var x = r.Tie / (0.30 * fcd1);
        Assert.Equal(0.45 - x / 2, r.Lever, 9);
        Assert.Equal(300 * 0.25 + 60 * (r.Lever + 0.05), r.Tie * r.Lever, 6);
        // A biela equilibra o nó: componente horizontal T − Hd e vertical Fd.
        Assert.Equal(300 / (r.Tie - 60), r.TanTheta, 9);
        var sin = Math.Sin(Math.Atan(r.TanTheta));
        var cos = Math.Cos(Math.Atan(r.TanTheta));
        Assert.Equal(Math.Max(300 / sin / (0.30 * (0.15 * sin + 0.10 * cos)), 300 / (0.30 * 0.15)), r.StrutStress, 6);
        Assert.Equal(StrutAndTie.StrutStrength(StrutNode.Cct, C30), r.StrutLimit, 9);
        Assert.Equal(Math.Max(r.Tie / (500_000 / 1.15), Math.Max(RectangularBeamFlexure.MinimumSteel(0.30, 0.50, 0.45, C30, 500_000 / 1.15),
            0.04 * 30 / 500 * 0.30 * 0.45)), r.TieSteel, 12); // ω = ρ·fyk/fck ≥ 0,04 (NBR 9062, 7.3.5.2)
        Assert.Equal(0.4 * r.TieSteel, r.Stitching, 12);
        Assert.Equal(0, r.Suspension);
        Assert.True(r.AngleOk && r.StrutOk && !r.VeryShort);
    }

    [Fact]
    public void Bearing_contact_governs_the_node_under_a_short_pad()
    {
        // Mesmo consolo com a = 0,12 m e aparelho de 6 cm: a biela íngreme tem largura maior que o aparelho, e quem esgota
        // o nó CCT é o contato, 300/(0,30·0,06) = 16,7 MPa contra fcd3 = 0,72·(1 − 30/250)·30/1,4 = 13,6 MPa (22.3.2).
        var r = Corbel.Design(300, 0, 0.12, 0.30, 0.50, 0.45, 0.06, C30, gammaN: 1);
        var (sin, cos) = (Math.Sin(Math.Atan(r.TanTheta)), Math.Cos(Math.Atan(r.TanTheta)));
        Assert.True(300 / sin / (0.30 * (0.06 * sin + 0.10 * cos)) < r.StrutLimit);
        Assert.Equal(300 / (0.30 * 0.06), r.StrutStress, 6);
        Assert.False(r.StrutOk);
    }

    [Fact]
    public void Short_corbel_tie_matches_the_precast_code_formula()
    {
        // Comparação com um método publicado independente: a fórmula do tirante dos consolos curtos da ABNT NBR 9062:2017
        // (7.3, 0,5 < a/d ≤ 1), As = (0,1 + a/d)·Fd/fyd + Hd/fyd, como transcrita em V. C. Santos, TCC, UnB, 2022, eq. 27
        // e 28. Mesmo consolo do teste acima: as bielas e tirantes da NBR 6118 dão o tirante a menos de 10 % dela.
        var r = Corbel.Design(300, 60, 0.25, 0.30, 0.50, 0.45, 0.15, C30, gammaN: 1);
        var fyd = 500_000 / 1.15;
        var precast = (0.1 + 0.25 / 0.45) * 300 / fyd + 60 / fyd;
        Assert.InRange(r.TieSteel / precast, 0.90, 1.10);
    }

    [Fact]
    public void Gerber_suspends_the_whole_load_and_long_corbel_is_refused()
    {
        var g = Corbel.Gerber(200, 40, 0.10, 0.05, 0.20, 0.35, 0.30, 0.10, C30);
        Assert.Equal(1.2 * 200 / (500_000 / 1.15), g.Suspension, 12); // γn = 1,2 (NBR 6118:2023, 22.2)
        Assert.True(Corbel.Design(200, 0, 0.10, 0.20, 0.35, 0.30, 0.10, C30).VeryShort);
        Assert.Throws<ArgumentException>(() => Corbel.Design(200, 0, 0.40, 0.20, 0.35, 0.30, 0.10, C30));
    }

    [Fact]
    public void Very_short_corbel_uses_shear_friction_and_the_minimum_horizontal_force_of_the_precast_code()
    {
        // ABNT NBR 9062:2017. Fd = 200 kN sobre elastômero: Hd ≥ 0,16·Fd = 32 kN (7.3.9 c). a/d = 0,10/0,30 ≤ 0,5:
        // As,tir = 0,8·200/(434,8·1,4) + 32/434,8 = 2,629 + 0,736 = 3,365 cm² (7.3.5.4, μ = 1,4 monolítico).
        // τwd = 200/(0,20·0,30) = 3,33 MPa; τwu = 3,0 + 0,9·(3,365/600)·434,8 = 5,19 MPa, limitado a
        // 0,27·(1 − 30/250)·fcd = 5,09 MPa (7.3.4.2). Costura: 0,5·Asv/d em 2/3·d = 0,876 cm², abaixo dos 40 % do tirante
        // (1,346 cm²) da NBR 6118, que governam.
        Assert.Equal(32, Corbel.MinimumHorizontal(200, CorbelSupport.Elastomer), 12);
        var r = Corbel.Design(200, 0, 0.10, 0.20, 0.35, 0.30, 0.10, C30, gammaN: 1, support: CorbelSupport.Elastomer);
        var fyd = 500_000 / 1.15;
        Assert.True(r.VeryShort);
        Assert.Equal(0.8 * 200 / (fyd * 1.4) + 32 / fyd, r.TieSteel, 12);
        Assert.Equal(3.365, r.TieSteel * 1e4, 3);
        Assert.Equal(3333.3, r.ShearStress, 1);
        Assert.Equal(0.27 * 0.88 * 30_000 / 1.4, r.ShearLimit, 6);
        Assert.Equal(0.4 * r.TieSteel, r.Stitching, 12);

        // Junta rugosa (μ = 1,0) pede mais tirante; apoio a seco dá Hd = 0,8·Fd.
        Assert.True(Corbel.Design(200, 0, 0.10, 0.20, 0.35, 0.30, 0.10, C30, gammaN: 1, support: CorbelSupport.Elastomer, friction: 1.0).TieSteel > r.TieSteel);
        Assert.Equal(160, Corbel.MinimumHorizontal(200, CorbelSupport.DryJoint), 12);
    }

    [Fact]
    public void Gerber_strut_runs_to_the_hanger_steel_and_loads_carry_the_additional_factor()
    {
        // NBR 6118:2023, 22.5.2.2 a e Figura 22.6: no dente Gerber a biela se apoia na suspensão, dentro da viga. O dente com
        // a carga a 10 cm da face e a suspensão a 7,5 cm dela é o consolo com a = 17,5 cm; γn = 1,2 (22.2) multiplica Fd e Hd.
        var g = Corbel.Gerber(100, 10, 0.10, 0.075, 0.20, 0.35, 0.30, 0.10, C30);
        var same = Corbel.Design(120, 12, 0.175, 0.20, 0.35, 0.30, 0.10, C30, indirect: true, gammaN: 1);
        Assert.Equal(same, g);
        Assert.Throws<ArgumentException>(() => Corbel.Gerber(100, 10, 0.10, 0, 0.20, 0.35, 0.30, 0.10, C30));
        Assert.Throws<ArgumentException>(() => Corbel.Design(100, 10, 0.10, 0.20, 0.35, 0.30, 0.10, C30, gammaN: 0.9));

        // Do eixo da suspensão à carga pode passar de d: quem limita é a inclinação da biela (22.3.1).
        Assert.False(Corbel.Gerber(50, 0, 0.25, 0.30, 0.20, 0.35, 0.30, 0.10, C30).AngleOk);
    }

    [Fact]
    public void Very_short_corbel_never_gets_less_tie_than_the_strut_model()
    {
        // El Debs, Concreto pré-moldado, 2000, 4.4.4, p. 142: a armadura do consolo muito curto não fica abaixo da do curto.
        // Fd = 300 kN, Hd = 0,4·Fd: pelo atrito, 0,8·300/(434,8·1,4) + 120/434,8 = 6,70 cm²; a biela pede mais.
        CorbelResult At(double a) => Corbel.Design(300, 120, a, 0.30, 0.50, 0.45, 0.15, C30, gammaN: 1);
        var (below, above) = (At(0.2249), At(0.2251));
        Assert.True(below.VeryShort && !above.VeryShort);
        Assert.True(below.TieSteel > 0.8 * 300 / (500_000 / 1.15 * 1.4) + 120 / (500_000 / 1.15));
        Assert.Equal(below.TieSteel, above.TieSteel, 6); // sem salto em a/d = 0,5
    }

    [Fact]
    public void Layout_gives_bars_and_the_sizes_they_need()
    {
        // ABNT NBR 9062:2017, 7.3.3, à mão: consolo 30 × 50, d = 45 cm, a = 25 cm, aparelho de 15 cm, cobrimento de 3 cm, com
        // As = 7,0 cm². Seis φ12,5 (7,36 cm²) gastam menos que quatro φ16 (8,04) e dez φ10 (7,85), que nem cabem numa camada.
        var r = Corbel.Design(300, 60, 0.25, 0.30, 0.50, 0.45, 0.15, C30) with { TieSteel = 7.0e-4, Stitching = 2.8e-4 };
        var l = CorbelLayout.Of(r, 0.25, 0.30, 0.50, 0.45, 0.15, 0.03)!;
        Assert.Equal((0.0125, 6, 1), (l.Diameter, l.Count, l.Layers));
        Assert.Equal((0.30 - 2 * 0.0363 - 0.0125) / 5, l.Spacing, 9); // 4,3 cm, até 15 φ = 18,75 cm (7.3.3.6)
        Assert.Equal(0.50 - 0.0363 - 0.00625, l.EffectiveDepth, 9);
        Assert.Equal(0.03 + 3.5 * 0.0125, l.EdgeDistance, 9); // alça com φ < 20 mm (7.3.3.4 b)
        Assert.Equal(0.25 + 0.075 + 0.07375, l.Length, 9);
        Assert.Equal(0.25 - 0.07375, l.TipHeight, 9); // h/2 − a2 (7.3.3.1)
        Assert.Equal((0.008, 3), (l.StitchDiameter, l.StitchCount)); // 3 × 2 × 0,50 = 3,0 cm² em 30 cm, a cada 10 cm (7.3.3.12)
        Assert.Equal(0.0015 * 0.30 * 0.50, l.VerticalSteel, 12); // 7.3.7.2

        // Ancoragem em má aderência (NBR 6118, 9.4.2): fbd = 2,25·0,7·0,7·0,3·30^(2/3)/1,4 = 2,281 MPa e ℓb = 12,5/4·434,8/2,281 = 59,6 cm.
        Assert.Equal(0.596 * 7.0 / 7.363, l.TieAnchorage(r, C30, false), 0.001);
        Assert.Equal(0.7 * 0.596 * 7.0 / 7.363, l.TieAnchorage(r, C30, true), 0.001);
        Assert.Equal(1.5 * 0.596 * 8 / 12.5, l.StitchPenetration(C30), 0.001); // NBR 9062, 7.4.5.1

        // Alça com φ de 20 mm ou mais pede 5 φ (7.3.3.4 c); em 15 cm de largura o φ para em 1/8, 18,75 mm (7.3.3.6).
        Assert.Equal(0.03 + 5 * 0.020, CorbelLayout.Of(r with { TieSteel = 12.5e-4 }, 0.25, 0.20, 0.50, 0.45, 0.15, 0.03)!.EdgeDistance, 9);
        Assert.Null(CorbelLayout.Of(r with { TieSteel = 20e-4 }, 0.25, 0.15, 0.50, 0.45, 0.15, 0.03));
        // Pilar que só dá 30 cm à ancoragem: mais alças, porque ℓb,nec cai com As,calc/As,ef; em 10 cm nada cabe e volta o de menor aço.
        var held = CorbelLayout.Of(r, 0.25, 0.30, 0.50, 0.45, 0.15, 0.03, (C30, 0.30))!;
        Assert.True(held.TieAnchorage(r, C30, true) <= 0.30 && held.Count * held.Diameter * held.Diameter > l.Count * l.Diameter * l.Diameter);
        Assert.Equal(l, CorbelLayout.Of(r, 0.25, 0.30, 0.50, 0.45, 0.15, 0.03, (C30, 0.10)));
    }

    [Fact]
    public void Gerber_takes_the_minimum_horizontal_force_of_the_bearing()
    {
        // NBR 9062:2017, 7.4.2 e 7.3.9 a: o dente a seco leva 0,8·Fd, também sem Hd informada; γn = 1,2.
        var dry = Corbel.Gerber(100, 0, 0.10, 0.05, 0.20, 0.35, 0.30, 0.10, C30, support: CorbelSupport.DryJoint);
        Assert.Equal(0.8 * 1.2 * 100, dry.Horizontal, 9);
        Assert.Equal(Corbel.Gerber(100, 80, 0.10, 0.05, 0.20, 0.35, 0.30, 0.10, C30), dry);
    }

    [Fact]
    public void Torsion_loads_one_plane_of_struts_more()
    {
        // 100 kN com 3 kN·m: e = 3 cm. Consolo de 30 cm, planos a 24 cm: 1 + 2·3/24 = 1,25, e no contato 30/24 = 1,25.
        var t = Corbel.Twisted(100, 20, 4, 3, 0.16, 0.30, 0.24, 9);
        Assert.Equal((125, 0.03), (t.Fd, t.Eccentricity));
        // Hd = 20 + 2·4·0,16/0,24. a' = √(0,16² + 0,03²), com a torção acidental ℓ/300 (El Debs, 2000, 3.3 e 4.6.3).
        Assert.Equal(20 + 2 * 4 * 0.16 / 0.24, t.Hd, 9);
        Assert.Equal(0.16279, t.A, 5);
        // e = 12 cm: governa o plano, 1 + 2·12/24 = 2; o equilíbrio dos dois planos dá Fd no de um lado e zero no outro.
        Assert.Equal(200, Corbel.Twisted(100, 20, 0, 12, 0.16, 0.30, 0.24, 9).Fd, 9);
        Assert.Equal(100, Corbel.Twisted(100, 20, 0, 0, 0.16, 0.30, 0.24, 9).Fd, 9);
    }
}
