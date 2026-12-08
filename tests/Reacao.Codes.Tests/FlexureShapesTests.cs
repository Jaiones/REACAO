using Reacao.Codes.Nbr;

namespace Reacao.Codes.Tests;

/// <summary>
/// Flexão das demais seções do Anexo D da NBR 8800:2024 e contenção de torção de vigas (4.12.3.6 e 4.12.3.7).
/// Os valores esperados foram calculados à mão, à parte, pelas expressões dos itens citados, com as propriedades das
/// chapas (sem raios de concordância), MR250, E = 200 GPa e γ_a1 = 1,10.
/// </summary>
public class FlexureShapesTests
{
    private static readonly SteelGrade Mr250 = new(250e3, 400e3);

    /// <summary>
    /// U soldado 300 × 100 × 9,5 × 6,3 mm, L_b = 3 m (Tabela D.1 com C_w de U de D.2.8-a): FLT = 74,15 kN·m,
    /// FLM com b/t = 10,5 (largura total, D.2.8-h) = 90,99 kN·m. Governa a FLT.
    /// </summary>
    [Fact]
    public void ChannelMajorAxis()
    {
        var plain = ISection.Welded3Plates(0.3, 0.1, 0.0095, 0.0063);
        var u = plain with { Iy = 3.6006796e-6, Channel = true };
        Assert.Equal(5.3012863e-8, u.Cw, 13);
        var r = Nbr8800Flexure.Resistance(u, Mr250, 3);
        Assert.Equal("FLT", r.Governing);
        Assert.Equal(74.15, r.Resistance, 2);
        Assert.Equal(90.99, r.States.Single(s => s.Name == "FLM").Resistance, 2);
    }

    /// <summary>
    /// I soldado monossimétrico: d = 600, mesa comprimida 250 × 16, tracionada 150 × 12,5, alma 6,3 mm, L_b = 4 m.
    /// α_y = 0,855; r_yTc = 62,2 mm; FLT (D.2.8-b) = 447,2 kN·m; FLM = FLA = 467,7 kN·m (patamar M_pl/γ_a1).
    /// </summary>
    [Fact]
    public void MonoSymmetricGirder()
    {
        var s = new MonoISection(0.6, 0.25, 0.016, 0.15, 0.0125, 0.0063);
        Assert.Equal(0.8552, s.AlphaY, 4);
        Assert.Equal(2.0577e-3, s.Zx, 7);
        Assert.Equal(0.06222, s.RyTc, 5);
        var r = Nbr8800FlexureShapes.MonoSymmetricI(s, Mr250, 4);
        Assert.Equal("FLT", r.Governing);
        Assert.Equal(447.24, r.Resistance, 2);
        Assert.Equal(467.66, r.States.Single(x => x.Name == "FLA").Resistance, 2);
        Assert.Throws<NotSupportedException>(() => Nbr8800FlexureShapes.MonoSymmetricI(new MonoISection(0.6, 0.40, 0.025, 0.10, 0.008, 0.0063), Mr250, 4)); // α_y > 0,9
    }

    /// <summary>
    /// W 460 × 52 em relação a y (D.2.8-c): b/t = 7,04 ≤ 0,38·√(E/f_y), patamar Z_y·f_y/γ_a1 = 29,76 kN·m (Z_y = 131,0 cm³
    /// das chapas), limitado por 5.4.2.2 a 1,5·W_y·f_y/γ_a1 = 28,44 kN·m.
    /// </summary>
    [Fact]
    public void IMinorAxis()
    {
        var w460 = new ISection(0.450, 0.152, 0.0108, 0.0076, 0.404, 66.6e-4, 21370e-8, 634e-8, 21.79e-8, 950e-6, 1096e-6);
        Assert.Equal(28.44, Nbr8800FlexureShapes.MinorAxis(w460, Mr250).Resistance, 2);

        // U em relação a y com a alma comprimida: a FLA com W_ef entra no lugar da FLM.
        var u = ISection.Welded3Plates(0.3, 0.1, 0.0095, 0.0063) with { Iy = 3.6006796e-6, Channel = true };
        var web = Nbr8800FlexureShapes.MinorAxis(u, Mr250, webCompressed: true);
        Assert.Equal("FLA", web.States.Single().Name);
        Assert.Equal("FLM", Nbr8800FlexureShapes.MinorAxis(u, Mr250).States.Single().Name);
    }

    /// <summary>
    /// T soldado 200 × 150 × 10 × 8 mm, L_b = 2 m (D.2.3). Ponta da alma tracionada: FLT 33,77, FLM 34,52, governa o
    /// teto de 5.4.2.2 (28,60 kN·m). Ponta da alma comprimida: FLT 19,06, FLA 18,58 kN·m.
    /// </summary>
    [Fact]
    public void TeeSection()
    {
        var t = new TeeSection(0.2, 0.15, 0.01, 0.008);
        Assert.Equal(1.21348e-5, t.Ix, 9);
        var tension = Nbr8800FlexureShapes.Tee(t, Mr250, 2, stemTipCompressed: false);
        Assert.Equal(33.77, tension.States.Single(s => s.Name == "FLT").Resistance, 2);
        Assert.Equal(34.52, tension.States.Single(s => s.Name == "FLM").Resistance, 2);
        Assert.Equal(28.60, tension.Resistance, 2);
        Assert.Equal("5.4.2.2", tension.Governing);

        var compression = Nbr8800FlexureShapes.Tee(t, Mr250, 2, stemTipCompressed: true);
        Assert.Equal(19.06, compression.States.Single(s => s.Name == "FLT").Resistance, 2);
        Assert.Equal(18.58, compression.Resistance, 2);
        Assert.Equal("FLA", compression.Governing);
    }

    /// <summary>
    /// Dupla cantoneira 2 L 64 × 6,3 com chapa de 9,5 mm, L_b = 1,5 m (D.2.4): ponta tracionada, 4,447 kN·m (teto de
    /// 1,5·f_y·W); ponta comprimida, FLT com f_y·W/M_cr = 0,157 → (1,92 − 1,17·√0,157)·f_y·W/γ_a1 = 4,319 kN·m.
    /// </summary>
    [Fact]
    public void DoubleAngleTee()
    {
        var l64 = BuiltUpSections.Angle.EqualLegs(0.064, 0.0063, 7.68e-4, 7.68e-4 * 0.0195 * 0.0195, 0.0183, 0.0124);
        Assert.Equal(4.447, Nbr8800FlexureShapes.DoubleAngle(l64, 0.0095, Mr250, 1.5, stemTipCompressed: false).Resistance, 3);
        var c = Nbr8800FlexureShapes.DoubleAngle(l64, 0.0095, Mr250, 1.5, stemTipCompressed: true);
        Assert.Equal(4.319, c.Resistance, 3);
        Assert.Equal("FLT", c.Governing);
    }

    /// <summary>
    /// Sólidas: retângulo 50 × 200 mm com L_b = 2 m (Tabela D.1): λ = 138,6 entre λ_p = 55,1 e λ_r = 1272 → 111,0 kN·m;
    /// no eixo de menor inércia, M_pl/γ_a1. Círculo Ø 50 (D.2.5): M_pl/γ_a1 = 4,73 kN·m, mas Z/W = 1,70 e governa o limite de 5.4.2.2,
    /// 1,5·W·f_y/γ_a1 = 4,18 kN·m.
    /// </summary>
    [Fact]
    public void SolidSections()
    {
        Assert.Equal(111.04, Nbr8800FlexureShapes.SolidRectangle(0.05, 0.2, Mr250, 2).Resistance, 2);
        Assert.Equal(0.2 * 0.05 * 0.05 / 4 * 250e3 / 1.1, Nbr8800FlexureShapes.SolidRectangle(0.2, 0.05, Mr250, 2).Resistance, 9);
        Assert.Equal(1.5 * Math.PI * Math.Pow(0.05, 3) / 32 * 250e3 / 1.1, Nbr8800FlexureShapes.SolidCircle(0.05, Mr250).Resistance, 9);
    }

    /// <summary>
    /// Tubo circular 168,3 × 6,4 (D.2.6): D/t = 26,3 ≤ λ_p = 56 → M_pl/γ_a1 = 38,15 kN·m. D/t acima de 0,45·E/f_y recusa.
    /// Tubo retangular 200 × 100 × 6,4 com L_b = 4 m (D.2.7 e Tabela D.1): mesa e alma compactas e λ = 96 &lt; λ_p = 102
    /// na FLT → 53,65 kN·m. Caixão 500 × 400, mesas de 8 e almas de 10 mm: b/t = 60 &gt; 1,49·√(E/f_y), b_ef = 368,5 mm
    /// (5.3.4.2 com χ = 1), M_Rd = f_y·W_ef/γ_a1 = 392,1 kN·m.
    /// </summary>
    [Fact]
    public void Tubes()
    {
        Assert.Equal(38.15, Nbr8800FlexureShapes.CircularTube(0.1683, 0.0064, Mr250).Resistance, 2);
        Assert.Throws<NotSupportedException>(() => Nbr8800FlexureShapes.CircularTube(0.5, 0.001, Mr250));
        Assert.Equal(53.65, Nbr8800FlexureShapes.Box(BoxSection.RectangularTube(0.1, 0.2, 0.0064), Mr250, 4).Resistance, 2);
        var box = Nbr8800FlexureShapes.Box(new BoxSection(0.5, 0.4, 0.008, 0.01, Tube: false), Mr250, 0);
        Assert.Equal(392.06, box.Resistance, 2);
        Assert.Equal("FLM", box.Governing);
    }

    /// <summary>
    /// Contenção de torção (4.12.3.6): M_Sd = 300 kN·m, L = 10 m, n = 2, C_b = 1, L_bb = 3,33 m, viga W 460 × 52
    /// (I_y = 634 cm⁴, h_o = 439,2 mm, t_w = 7,6 mm): M_br = 0,024·300·10/(2·3,33) = 10,8 kN·m; S_T = 1149,8 kN·m/rad.
    /// Sem enrijecedor, S_sec = 36,2 &lt; S_T: a contenção não é efetiva. Com enrijecedor de 9,5 × 100 mm,
    /// S_sec = 1225,9 e S_Tb = 18538 kN·m/rad.
    /// </summary>
    [Fact]
    public void TorsionalBracing()
    {
        var bare = Nbr8800.TorsionalBracing(300, 10, 2, 1, 10.0 / 3, 634e-8, 0.4392, 0.0076);
        Assert.Equal(10.8, bare.Force, 9);
        Assert.True(double.IsPositiveInfinity(bare.Stiffness));
        var stiffened = Nbr8800.TorsionalBracing(300, 10, 2, 1, 10.0 / 3, 634e-8, 0.4392, 0.0076, stiffenerThickness: 0.0095, stiffenerWidth: 0.1);
        Assert.Equal(18538, stiffened.Stiffness, 0);
        Assert.Equal("4.12.3.6", stiffened.Reference.Item);
        Assert.Equal("4.12.3.7", Nbr8800.TorsionalBracing(300, 0, 0, 1, 10.0 / 3, 634e-8, 0.4392, 0.0076, continuous: true).Reference.Item);
    }
}
