using Reacao.Codes.Nbr;
using Xunit;

namespace Reacao.Codes.Tests;

/// <summary>
/// Duas vigas mistas de um projeto publicado: E. D. de Paula Junior, <i>Projeto de estruturas mistas de aço e concreto</i>,
/// monografia de especialização, UFMG, 2016 (repositorio.ufmg.br), pela NBR 8800:2008. Fôrma MF-75, f_ck = 30 MPa,
/// f_y = 350 MPa, construção não escorada, interação parcial.
/// </summary>
public class OpenAccessCompositeBeamTests
{
    private static readonly SteelGrade Fy350 = new(350e3, 450e3);
    private static readonly CompositeSlab Slab = new(0.085, 30e3, 26_072e3, 0.075, SlabKind.DeckPerpendicular);

    // Propriedades impressas na fonte.
    private static readonly ISection Ps350 = new(0.350, 0.150, 0.008, 0.00635, 0.334, 45.21e-4, 8990.78e-8, 450.71e-8, 8.11e-8, 513.76e-6, 587.50e-6, Welded: true);
    private static readonly ISection Ps600 = new(0.600, 0.200, 0.0095, 0.008, 0.581, 84.48e-4, 46203.29e-8, 1269.15e-8, 21.67e-8, 1540.11e-6, 1797.07e-6, Welded: true);

    /// <summary>Viga com ΣQ_Rd fixo: o conector de 2024 resiste menos (R_p = 0,75 sempre), então R_g ajusta a soma à da fonte.</summary>
    private static CompositeBeam Beam(ISection s, double span, double side, int studs, double sumQ)
    {
        var stud = new StudConnector(0.019, 415e3);
        var one = stud.Rp * stud.Area * stud.Fu / StudConnector.GammaCs;
        return new(s, Fy350, Slab, span, side, side, stud with { Rg = sumQ / (studs * one) }, studs, Shored: false);
    }

    [Fact]
    public void Viga_secundaria_PS_350()
    {
        var beam = Beam(Ps350, 8, 1.5, 11, 719.23);
        var full = Nbr8800CompositeBeam.Resistance(beam with { StudsPerHalfSpan = 40 }, 278.88);
        var r = Nbr8800CompositeBeam.Resistance(beam, 278.88);
        Assert.Equal(2.0, r.EffectiveWidth, 9);
        Assert.Equal(1438.47, r.FullInteractionForce, 0.1);
        Assert.Equal(453.49, full.Resistance, 0.02);
        Assert.Equal(357.00, r.Resistance, 0.02);
        Assert.Equal(33_429.86, full.EffectiveInertiaLongTerm * 1e8, 1.0);
        Assert.Equal(26_271.82, r.EffectiveInertiaLongTerm * 1e8, 1.0);
        Assert.True(r.InteractionOk);

        double Deflection(double construction, double brief, double lasting) =>
            Nbr8800CompositeBeam.Deflection(beam, r, construction, brief, lasting).Value * 100;
        Assert.Equal(3.56, Deflection(12, 0, 0), 2);
        Assert.Equal(0.46, Deflection(0, 0, 4.5), 2);
        Assert.Equal(0.37, Deflection(0, 0, 3.6), 0.006);
        Assert.Equal(0.43, Deflection(0, 5.4, 0), 0.012); // 0,441: única diferença, 2,6%
    }

    [Fact]
    public void Viga_principal_PS_600()
    {
        var beam = Beam(Ps600, 9, 4, 16, 1424.64);
        var full = Nbr8800CompositeBeam.Resistance(beam with { StudsPerHalfSpan = 60 }, 836.64);
        var r = Nbr8800CompositeBeam.Resistance(beam, 836.64);
        Assert.Equal(2.25, r.EffectiveWidth, 9);
        Assert.Equal(2688.0, r.FullInteractionForce, 0.1);
        Assert.Equal(1148.33, full.Resistance, 0.05);
        Assert.Equal(1002.99, r.Resistance, 0.1);
        Assert.Equal(119_726, full.EffectiveInertiaLongTerm * 1e8, 2.0);
        Assert.Equal(99_728, r.EffectiveInertiaLongTerm * 1e8, 2.0);
    }

    [Fact]
    public void Costura_da_laje_desconta_a_laje_sobre_a_mesa()
    {
        // A fonte faz a conta por lado: 90 kN/m contra 65 + A_s·f_sd, ou 0,57 cm²/m. O Reação soma os dois lados e desconta a
        // compressão da laje sobre a mesa (L.5.3.4): 128,6 kN/m em vez de 180, e basta a armadura mínima, 2 × 1,5 cm²/m.
        var beam = Beam(Ps350, 8, 1.5, 11, 719.23) with { Slab = Slab with { Thickness = 0.075 } };
        var r = Nbr8800CompositeBeam.Resistance(beam, 278.88);
        CalcCheck(3.0e-4, true, 0.0011);
        CalcCheck(1.4e-4, false, 0.0011);

        void CalcCheck(double steel, bool ok, double tolerance)
        {
            var v = Nbr8800CompositeBeam.SlabLongitudinalShear(beam, r, Nbr8800CompositeBeam.ShearSurface.SectionAA(0.075, 0.150), 4, steel, 500e3);
            Assert.InRange(v.Symbols.Single(s => s.Name == "v_Sd").Value / 128.6, 1 - tolerance, 1 + tolerance);
            Assert.Equal(ok, v.Verdict!.Ok);
        }
    }
}
