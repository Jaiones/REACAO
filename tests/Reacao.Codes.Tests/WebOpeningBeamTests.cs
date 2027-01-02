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

    /// <summary>
    /// Viga mista do exemplo 1 do Apêndice D (p. 215 a 223): VS 400 com abertura de 500 × 250 mm, laje maciça de 10 cm, f_ck = 18 MPa,
    /// b_ef = 180 cm, conector de 63,63 kN a cada 30 cm (o autor conta 2 sobre a abertura, arredondando para cima). Nos conectores
    /// do momento ele usa 0,7/0,9 da resistência. O momento e as forças no concreto são os do texto. A cortante não: ele soma
    /// C_l·d_l (eq. 4-25) onde o equilíbrio da própria eq. 4-21 subtrai, e usa a altura inteira do tê; os valores abaixo são a
    /// conta à mão com a eq. 4-21 e a alma sem a mesa.
    /// </summary>
    [Fact]
    public void Viga_mista_exemplo_D1()
    {
        ISection vs400 = new(0.400, 0.200, 0.0125, 0.0063, 0.375, 73.63e-4, 21545e-8, 1668e-8, 29e-8, 1077e-6, 1190e-6, true);
        WebOpeningGeometry hole = new(0.50, 0.25, 0, false);
        static WebOpeningSlab Slab(int studs, double reduction) => new(1.80, 0.10, 0, 0.66 * 18e3, 0.0919 * Math.Sqrt(1.8) * 1e4, 63.63 * reduction, studs, 0.25);

        Assert.Empty(WebOpeningBeam.OutOfRange(vs400, Mr250, hole, aspectLimit: 6));
        Assert.Contains(WebOpeningBeam.OutOfRange(vs400, Mr250, hole), w => w.Contains("5,6"));

        // Conectores até o apoio: 5 e 10 na abertura 1, 16 na abertura 2.
        foreach (var (studs, moment) in new[] { (5, 305.57), (10, 328.31), (16, 352.38) })
            Assert.Equal(moment, WebOpeningBeam.Capacity(vs400, Mr250, hole, Slab(studs, 0.7 / 0.9)).Moment, 0.01 * moment);

        var five = WebOpeningBeam.Capacity(vs400, Mr250, hole, Slab(5, 1));
        Assert.Equal((318.15, 190.89), (Math.Round(five.Concrete.High, 2), Math.Round(five.Concrete.Low, 2)));
        Assert.Equal((0.0926, 0.0045), (Math.Round(five.Concrete.HighArm, 4), Math.Round(five.Concrete.LowArm, 4)));
        Assert.Equal(59.06, five.TopTee, 0.05);
        Assert.Equal(17.22, five.BottomTee, 0.05);

        // 10 conectores: a mesa do tê limita C_h, e a alma do tê escoa inteira (eq. 4-32).
        var ten = WebOpeningBeam.Capacity(vs400, Mr250, hole, Slab(10, 1));
        Assert.Equal(605.31, ten.Concrete.High, 0.01);
        Assert.Equal(93.24, ten.TopTee, 0.05);
        // 2/3 de V_pl da alma mais a laje: 236,25 + 36,99 kN.
        Assert.Equal(273.24, ten.MaxShear, 0.05);

        // Abertura para cima: menos braço no tê de cima, mais momento; reforço: os dois sobem.
        var up = WebOpeningBeam.Capacity(vs400, Mr250, hole with { Height = 0.20, Eccentricity = 0.02 }, Slab(5, 1));
        var down = WebOpeningBeam.Capacity(vs400, Mr250, hole with { Height = 0.20, Eccentricity = -0.02 }, Slab(5, 1));
        Assert.True(up.Moment > down.Moment);
        var bars = WebOpeningBeam.Capacity(vs400, Mr250, hole with { BarWidth = 0.02, BarThickness = 0.01, BarExtension = 0.15 }, Slab(5, 1));
        Assert.True(bars.Moment > five.Moment && bars.Shear > five.Shear);

        // Espaçamento na mista: 2·d também (eq. 5-34).
        Assert.Equal(0.8, WebOpeningBeam.ClearSpacing(hole, hole, 0.1, 0.4), 9);
    }
}
