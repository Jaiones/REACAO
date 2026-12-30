using Reacao.Codes.Concrete;
using Reacao.Codes.Concrete.Beams;
using Reacao.Codes.Concrete.Corbels;
using Reacao.Codes.Concrete.Foundations;
using Reacao.Codes.Concrete.Stairs;
using Reacao.Codes.Concrete.Walls;

namespace Reacao.Codes.Tests.Concrete;

/// <summary>
/// Um muro, um consolo e uma escada calculados à mão, passo a passo, em docs/validacao.md, "Quinta rodada: contas próprias".
/// Conta própria pela NBR 6118:2023, pela NBR 6122:2019 e pela estática, e não memorial de terceiros: não achei exemplo
/// completo dessas três peças em acesso aberto. Os números abaixo são os da conta, digitados, e não refeitos pelo código.
/// </summary>
public class HandCheckedElementsTests
{
    private static void Near(double expected, double actual, double relative = 1e-3) => Assert.InRange(actual / expected, 1 - relative, 1 + relative);

    [Fact]
    public void Retaining_wall()
    {
        // Fuste 4,00 × 0,30; ponta 0,80; talão 1,90; base 0,45; γ = 18, φ = 30°, μ = 0,55, σadm = 200 kPa, q = 10 kPa, C25.
        var r = RetainingWall.Check(new(4, 0.30, 0.80, 1.90, 0.45), new(18, 30, 0.55, 200, 10), new ConcreteDesignParameters(25));
        Near(2.969, r.Overturning); // 359,56/121,13
        Near(1.486, r.Sliding); // 0,55·200,55/74,24: não passa por pouco
        Assert.False(r.StabilityOk);
        Near(108.44, r.MaxPressure);
        Near(126.93, r.StemMd);
        Near(12.30e-4, r.StemSteel);
        Near(40.50, r.ToeMd); // pesos e sobrecarga sobre o talão × 1,4
        Near(106.51, r.HeelMd); // pesos × 1,0, sem a sobrecarga sobre o talão, base descolada em 16 cm
        Near(85.87, r.StemVd);
        Near(153.17, r.StemVRd1);
        Near(97.80, r.ToeVd);
        Near(87.15, r.HeelVd); // pesos e sobrecarga sobre o talão × 1,4

        // Fissura com M de serviço 90,67 (fuste), 28,74 (ponta) e 72,9 kN·m/m (talão): em docs/validacao.md.
        var stem = r.StemBars!;
        Assert.Equal((0.016, 0.15), (stem.Diameter, stem.Spacing)); // 13,40 cm²/m, acima dos 12,4 com d = 25,2 cm
        Near(0.2877e-3, stem.Crack, 2e-3);
        Assert.Equal(0.16, stem.Bend, 9); // 41 cm retos ≥ 0,7·60,3·0,93 = 39: gancho de 8φ, mais 2φ da curva
        Assert.True(r.CrackOk && r.AnchorageOk);
        var toe = r.ToeBars!;
        Assert.Equal((0.0125, 0.18), (toe.Diameter, toe.Spacing)); // mínima de 6,75 cm²/m
        Near(0.0314e-3, toe.Crack, 3e-3);
        Near(0.1999e-3, r.HeelBars!.Crack, 3e-3);
    }

    [Fact]
    public void Retaining_wall_too_thin_for_the_crack_limit_or_the_anchorage()
    {
        RetainingWallResult Wall(double toe, double hb, double crack = 0.3e-3) =>
            RetainingWall.Check(new(4, 0.30, toe, 1.90, hb), new(18, 30, 0.55, 200, 10), new ConcreteDesignParameters(25), crackLimit: crack);
        // Limite menor pede barras mais finas ou mais aço; com 0,01 mm nenhuma serve.
        Assert.True(Wall(0.80, 0.45, 0.2e-3).StemBars!.Crack <= 0.2e-3);
        Assert.False(Wall(0.80, 0.45, 0.01e-3).CrackOk);
        // Fuste de 20 cm e base de 20 cm sem ponta: 16 cm retos e só 12 cm para a dobra; a φ 10 pede 37,7·0,97 − 16 + 2 = 22 cm.
        Assert.False(RetainingWall.Check(new(3, 0.20, 0, 1.80, 0.20), new(18, 30, 0.5, 200, 10), new ConcreteDesignParameters(25)).AnchorageOk);
        Assert.Null(Wall(0, 0.45).ToeBars);
        Assert.True(Wall(0, 0.45).CrackOk);
    }

    [Fact]
    public void Corbel_with_horizontal_force()
    {
        // Fd = 300, Hd = 60, a = 0,25, b = 0,30, h = 0,50, d = 0,45, aparelho de 0,15 m, C30.
        // Tirante pela equação do 2º grau de (T − Hd)·(d − T/(2·b·fcd1)) = Fd·a + Hd·(h − d).
        var r = Corbel.Design(300, 60, 0.25, 0.30, 0.50, 0.45, 0.15, new ConcreteDesignParameters(30), gammaN: 1);
        Near(243.68, r.Tie);
        Near(0.4247, r.Lever);
        Near(1.633, r.TanTheta);
        Near(6666.7, r.StrutStress); // contato; na biela, 6509
        Near(13577.1, r.StrutLimit);
        Near(5.605e-4, r.TieSteel);
        Near(2.242e-4, r.Stitching);
        Assert.False(r.VeryShort);
        Assert.True(r.AngleOk && r.StrutOk);
    }

    [Fact]
    public void Stair_with_landing()
    {
        // Lance de 2,80 m (espelho 17,5 cm, piso 28 cm) e patamar de 1,20 m, h = 14 cm, revestimento 1,0, uso 3,0 kN/m², C25.
        StairSegment[] spans = [new(2.8, 0.175, 0.28), StairSegment.Landing(1.2)];
        var concrete = new ConcreteDesignParameters(25);
        var r = Stair.Design(spans, 0.14, 1.0, 3.0, concrete);
        Near(10.315, r.Load);
        Near(27.48, r.Md);
        Near(28.17, r.Vd);
        Near(6.255e-4, r.Main.As);
        Near(75.01, r.VRd1);

        // Serviço com φ10 c/10 (7,85 cm²/m): a flecha à mão integra M·m com o comprimento inclinado só no lance e dá 19,2 mm;
        // a expressão fechada do Reação toma a inclinação no vão todo e fica até 4 % acima, limite 16 mm. Não passa.
        var s = Stair.Service(spans, 0.14, 1.0, 3.0, concrete, 24.15e6, Math.PI * 0.01 * 0.01 / 4 / 0.10, 0.01);
        Assert.InRange(s.Deflection, 19.20e-3, 19.20e-3 * 1.04);
        Near(16e-3, s.DeflectionLimit);
        Near(0.0886e-3, s.CrackWidth, 5e-3);
        Assert.False(s.Ok);
    }

    /// <summary>Área comprimida mínima de 2/3 (NBR 6122:2019, 7.6.2) na sapata. No muro, o fator 2 ao tombamento já a garante.</summary>
    [Fact]
    public void Footing_base_needs_two_thirds_in_contact()
    {
        // Sapata 2 × 2 × 0,6 (60 kN) com 440 kN, e = 0,6 m: contato 3·(1 − 0,6)/2 = 0,60; a pressão, 2·500/(3·2·0,4) = 416,7 kPa, passa em 500.
        var f = new FootingData(2, 2, 0.6, 0.4, 0.4, 0.04, 25, 500);
        Reacao.Codes.Design.MemberCheckResult Check(double m) => FoundationDesigner.Footing(1, f, [new("ELS", false, 440, m), new("ELU", true, 700)]);
        var lifted = Check(300);
        Assert.True(lifted.Checks.Single(c => c.Id == "SOLO").Utilization < 1);
        Assert.Equal(2 / 3.0 / 0.6, lifted.Checks.Single(c => c.Id == "AREA_COMPRIMIDA").Utilization, 9);
        Assert.DoesNotContain(Check(100).Checks, c => c.Id == "AREA_COMPRIMIDA"); // e = 0,2 < a/6: base toda comprimida
    }
}
