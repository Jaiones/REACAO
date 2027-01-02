using Reacao.Codes.Methods;
using Reacao.Codes.Nbr;

namespace Reacao.Codes.Tests;

/// <summary>
/// Abertura na alma de viga de aço contra os exemplos resolvidos de Veríssimo, "Análise e comportamento de vigas de aço e
/// vigas mistas com aberturas na alma", dissertação, UFMG, 1996, Apêndice C, p. 182 a 205 (f_y = 250 MPa, E = 205 GPa). O autor
/// usa φ = 0,90; a NBR 8800:2024 usa 1/γ_a1 = 1/1,10: por isso R cai por 0,99.
/// </summary>
public class WebOpeningBeamTests
{
    private static readonly SteelGrade Mr250 = new(250e3, 400e3, 205e6);

    // VS 450 x 80 (Z = 1905 cm³) e VS 600 x 111 (Z = 3448 cm³), com as propriedades do texto.
    private static readonly ISection Vs450 = new(0.450, 0.200, 0.019, 0.0063, 0.412, 102e-4, 38989e-8, 2533e-8, 95e-8, 1733e-6, 1905e-6, true);
    private static readonly ISection Vs600 = new(0.600, 0.300, 0.016, 0.008, 0.568, 141.4e-4, 94091e-8, 7202e-8, 91e-8, 3136e-6, 3448e-6, true);

    private static readonly WebOpeningGeometry First = new(0.51, 0.28, 0, false);
    private static readonly WebOpeningGeometry Fourth = new(0.60, 0.30, 0.03, false);

    private const double Phi = 0.9 * 1.1;

    [Fact]
    public void Exemplo_1_abertura_retangular_sem_e_com_reforco()
    {
        var bare = WebOpeningBeam.Capacity(Vs450, Mr250, First);
        Assert.Equal(445.38, bare.Moment, 0.05);
        Assert.Equal(19.76, bare.TopTee, 0.05);
        Assert.Equal(39.52, bare.Shear, 0.05);
        Assert.Equal(259.56, bare.MaxShear, 0.05);
        Assert.Empty(WebOpeningBeam.OutOfRange(Vs450, Mr250, First));
        Assert.Equal(2.32, WebOpeningBeam.Check(Vs450, Mr250, First, new(228.64, 82)).Value / Phi, 0.01);

        var bars = First with { BarWidth = 0.019, BarThickness = 0.019, BarExtension = 0.1275 };
        var stiff = WebOpeningBeam.Capacity(Vs450, Mr250, bars);
        Assert.Empty(WebOpeningBeam.OutOfRange(Vs450, Mr250, bars));
        Assert.Equal(476.25, stiff.Moment, 0.05); // passa de M_pl e fica nele
        Assert.Equal(112.87, stiff.Shear, 0.15);
        Assert.Equal(0.88, WebOpeningBeam.Check(Vs450, Mr250, bars, new(228.64, 82)).Value / Phi, 0.01);
    }

    [Fact]
    public void Exemplo_3_te_comprimido_no_meio_do_vao()
    {
        var step = WebOpeningBeam.Check(Vs450, Mr250, First, new(330.88, 0));
        var tee = Assert.Single(step.Steps);
        double Of(string name) => tee.Symbols.Single(s => s.Name == name).Value;
        Assert.Equal(42.16e-4, Of("A_t"), 0.01e-4);
        Assert.Equal(1.49e-2, Of("r_t"), 0.01e-2);
        Assert.Equal(783, Of("N_Sd"), 1.0);
        Assert.Equal(0.38, Of("λ_0"), 0.005);
        // O exemplo usa a curva c da NBR 8800:1986 (ρ = 0,91); a curva única de 2024 dá 0,658^(λ0²) = 0,94.
        Assert.Equal(0.94, Of("χ"), 0.005);
        // Com reforço, a flambagem do tê é improvável e não entra.
        Assert.Empty(WebOpeningBeam.Check(Vs450, Mr250, First with { BarWidth = 0.019, BarThickness = 0.019, BarExtension = 0.1275 }, new(330.88, 0)).Steps);
    }

    [Fact]
    public void Exemplo_4_abertura_excentrica()
    {
        var bare = WebOpeningBeam.Capacity(Vs600, Mr250, Fourth);
        Assert.Equal(799.00, bare.Moment, 0.05);
        Assert.Equal(45.41, bare.TopTee, 0.05);
        Assert.Equal(95.23, bare.BottomTee, 0.2);
        Assert.Equal(306.72, bare.MaxShear, 0.05);
        Assert.Equal(1.27, WebOpeningBeam.Check(Vs600, Mr250, Fourth, new(204.28, 160)).Value / Phi, 0.01);
        Assert.Equal(0.92, WebOpeningBeam.Check(Vs600, Mr250, Fourth, new(431.32, 104)).Value / Phi, 0.01);

        var bars = Fourth with { BarWidth = 0.016, BarThickness = 0.016, BarExtension = 0.15 };
        var stiff = WebOpeningBeam.Capacity(Vs600, Mr250, bars);
        Assert.Equal(839.20, stiff.Moment, 0.05);
        Assert.Equal(78.18, stiff.TopTee, 0.2);
        Assert.Equal(140.96, stiff.BottomTee, 0.3);
        Assert.Equal(0.82, WebOpeningBeam.Check(Vs600, Mr250, bars, new(204.28, 160)).Value / Phi, 0.01);
    }

    [Fact]
    public void Limites_circular_e_espacamento()
    {
        Assert.Contains(WebOpeningBeam.OutOfRange(Vs450, Mr250, First with { Height = 0.33 }), w => w.Contains("0,7·d"));
        Assert.Contains(WebOpeningBeam.OutOfRange(Vs450, Mr250, First with { Length = 0.60 }), w => w.Contains("5,6"));
        Assert.Contains(WebOpeningBeam.OutOfRange(Vs450, Mr250, First with { BarWidth = 0.019, BarThickness = 0.019, BarExtension = 0.10 }), w => w.Contains("a_o/4"));

        // Circular: a cortante é a da retangular de 0,45·D × 0,9·D, e o momento, o da altura D (eqs. 5-24).
        var round = WebOpeningBeam.Capacity(Vs450, Mr250, new(0.28, 0.28, 0, true));
        Assert.Equal(WebOpeningBeam.Capacity(Vs450, Mr250, new(0.45 * 0.28, 0.9 * 0.28, 0, false)).Shear, round.Shear, 1e-9);
        Assert.Equal(445.38, round.Moment, 0.05);

        // Exemplo 2, p. 195: V_Sd = 82 kN, φ·V_pl = 0,9·389,34 kN: 15,58 cm pela cortante, e h_o = 28 cm governa.
        Assert.Equal(0.28, WebOpeningBeam.ClearSpacing(First, First, 82 / (0.9 * 389.34)), 1e-9);
        Assert.True(double.IsInfinity(WebOpeningBeam.ClearSpacing(First, First, 1)));
    }
}
