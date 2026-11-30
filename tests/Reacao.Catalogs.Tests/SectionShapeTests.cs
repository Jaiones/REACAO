using Reacao.Catalogs.Sections;
using static Reacao.Catalogs.Tests.Check;

namespace Reacao.Catalogs.Tests;

/// <summary>
/// Seções paramétricas contra soluções fechadas e exemplos de livro.
/// Fontes: Gere, Mecânica dos Materiais, cap. 12 e apêndice D (propriedades de áreas planas);
/// Pfeil e Pfeil, Estruturas de Aço, 8ª ed., Tabela A12 (módulo plástico e coeficiente de forma);
/// Timoshenko e Goodier, Teoria da Elasticidade, 3ª ed., capítulo de torção (barra de seção retangular).
/// </summary>
public class SectionShapeTests
{
    [Fact]
    public void Retangulo_formulas_fechadas()
    {
        // Gere, apêndice D, caso 1: A = bh, Ix = bh³/12, Iy = hb³/12.
        const double b = 0.2, h = 0.5;
        var p = new RectangleSection(b, h).Properties;

        Near(b * h, p.Area);
        Near(b * h * h * h / 12, p.Ix);
        Near(h * b * b * b / 12, p.Iy);
        Near(b * h * h / 6, p.Wx);
        Near(h / Math.Sqrt(12), p.Rx);
        Near(b / Math.Sqrt(12), p.Rmin);
        Near(0, p.Ixy);
        Near(0, p.PrincipalAngle);
        Near(b / 2, p.CentroidX);
        Near(h / 2, p.CentroidY);
        // Pfeil, Tabela A12: Z = bh²/4 e Z/W = 1,5.
        Near(b * h * h / 4, p.Zx);
        Near(1.5, p.Zx / p.Wx);
        Near(1.5, p.Zy / p.Wy);
    }

    [Theory]
    // Timoshenko e Goodier, torção de barras retangulares: J = k1·a·b³, com a o lado maior.
    [InlineData(1.0, 0.1406)]
    [InlineData(1.5, 0.196)]
    [InlineData(2.0, 0.229)]
    [InlineData(3.0, 0.263)]
    [InlineData(5.0, 0.291)]
    [InlineData(10.0, 0.312)]
    public void Retangulo_constante_de_torcao(double ratio, double k1)
    {
        const double b = 0.1;
        var a = ratio * b;
        var p = new RectangleSection(b, a).Properties;

        Near(k1, p.J / (a * b * b * b), relative: 3e-3);
        Near(p.J, new RectangleSection(a, b).Properties.J); // não depende da orientação
    }

    [Fact]
    public void Retangulo_muito_alongado_tende_a_um_terco()
    {
        var p = new RectangleSection(1.0, 0.001).Properties;
        Near(1.0 / 3, p.J / (1.0 * 1e-9), relative: 1e-3);
    }

    [Fact]
    public void Circulo_formulas_fechadas()
    {
        // Gere, apêndice D, caso 9: A = πd²/4, I = πd⁴/64, Ip = πd⁴/32.
        const double d = 0.3;
        var p = new CircleSection(d).Properties;

        Near(Math.PI * d * d / 4, p.Area);
        Near(Math.PI * Math.Pow(d, 4) / 64, p.Ix);
        Near(p.Ix, p.Iy);
        Near(Math.PI * Math.Pow(d, 4) / 32, p.J);
        Near(d / 4, p.Rx);
        Near(0, p.PrincipalAngle);
        // Pfeil, Tabela A12: Z = d³/6 e Z/W = 1,70.
        Near(d * d * d / 6, p.Zx);
        Near(1.70, p.Zx / p.Wx, relative: 2e-3);
    }

    [Fact]
    public void Tubo_circular_de_parede_fina()
    {
        // Pfeil, Tabela A12: tubo de parede fina, Z = t·d² e Z/W = 1,27 (t muito menor que d).
        const double d = 1.0, t = 0.001;
        var p = new CircularTubeSection(d, t).Properties;
        var dm = d - t;

        Near(Math.PI * dm * t, p.Area, relative: 1e-5);
        Near(Math.PI * dm * dm * dm * t / 8, p.Ix, relative: 1e-5);
        Near(t * dm * dm, p.Zx, relative: 1e-5);
        Near(1.27, p.Zx / p.Wx, relative: 5e-3);
        Near(2 * p.Ix, p.J);
    }

    [Fact]
    public void Tubo_circular_e_a_diferenca_de_dois_circulos()
    {
        const double d = 0.2, t = 0.02;
        var tube = new CircularTubeSection(d, t).Properties;
        var outer = new CircleSection(d).Properties;
        var inner = new CircleSection(d - 2 * t).Properties;

        Near(outer.Area - inner.Area, tube.Area);
        Near(outer.Ix - inner.Ix, tube.Ix);
        Near(outer.Zx - inner.Zx, tube.Zx);
        Near(outer.J - inner.J, tube.J);
    }

    [Fact]
    public void Tubo_retangular_e_a_diferenca_de_dois_retangulos()
    {
        const double b = 0.1, h = 0.2, t = 0.008;
        var tube = new RectangularTubeSection(b, h, t).Properties;
        var outer = new RectangleSection(b, h).Properties;
        var inner = new RectangleSection(b - 2 * t, h - 2 * t).Properties;

        Near(outer.Area - inner.Area, tube.Area);
        Near(outer.Ix - inner.Ix, tube.Ix);
        Near(outer.Iy - inner.Iy, tube.Iy);
        Near(outer.Zx - inner.Zx, tube.Zx);
        Near(outer.Zy - inner.Zy, tube.Zy);
        // Bredt (parede fina): J = 4·Am²·t / perímetro médio.
        var am = (b - t) * (h - t);
        Near(4 * am * am * t / (2 * (b - t + h - t)), tube.J);
    }

    [Fact]
    public void Perfil_I_soldado_por_eixos_paralelos()
    {
        // Seção I como retângulo cheio menos os dois vazios laterais (Gere, seção 12.5).
        const double d = 0.5, bf = 0.2, tw = 0.008, tf = 0.016;
        var p = new ISection(d, bf, tw, tf).Properties;
        var hw = d - 2 * tf;

        Near(bf * d - (bf - tw) * hw, p.Area);
        Near((bf * d * d * d - (bf - tw) * hw * hw * hw) / 12, p.Ix);
        Near((2 * tf * bf * bf * bf + hw * tw * tw * tw) / 12, p.Iy);
        Near(p.Ix / (d / 2), p.Wx);
        Near(bf * tf * (d - tf) + tw * hw * hw / 4, p.Zx);
        Near(tf * bf * bf / 2 + hw * tw * tw / 4, p.Zy);
        Near((2 * bf * tf * tf * tf + (d - tf) * tw * tw * tw) / 3, p.J);
        Near(p.Iy * (d - tf) * (d - tf) / 4, p.Cw!.Value);
        Near(0, p.Ixy);
    }

    [Fact]
    public void Perfil_Z_de_Gere_exemplos_12_6_e_12_7()
    {
        // Gere, Mecânica dos Materiais, cap. 12, Exemplos 12.6 e 12.7 (p. 619):
        // h = 200 mm, b = 90 mm, t = 15 mm. Ix = 29,29e6, Iy = 5,667e6, Ixy = -9,366e6 mm⁴;
        // I1 = 32,6e6, I2 = 2,4e6 mm⁴ e θp1 = 19,2°.
        var p = new ZSection(200, 90, 15).Properties;

        Near(29.29e6, p.Ix, relative: 5e-4);
        Near(5.667e6, p.Iy, relative: 5e-4);
        Near(-9.366e6, p.Ixy, relative: 5e-4);
        Near(32.6e6, p.I1, relative: 2e-3);
        Near(2.4e6, p.I2, relative: 2e-2);
        Near(19.2, p.PrincipalAngle * 180 / Math.PI, relative: 3e-3);
        Near(p.Ix + p.Iy, p.I1 + p.I2); // invariante
    }

    [Fact]
    public void Perfil_T_centroide_inercia_e_linha_neutra_plastica()
    {
        // Mesa 200 x 20 sobre alma 20 x 200 (mm): áreas iguais, então a linha neutra plástica
        // fica na junção e Zx = 4000·10 + 4000·100. Centroide e Ix pelo teorema dos eixos paralelos
        // (Gere, seções 12.3 e 12.5).
        var p = new TeeSection(220, 200, 20, 20).Properties;

        Near(8000, p.Area);
        Near(155, p.CentroidY);                 // (4000·100 + 4000·210)/8000
        Near(100, p.CentroidX);
        Near(20 * 200.0 * 200 * 200 / 12 + 4000 * 55 * 55 + 200 * 20.0 * 20 * 20 / 12 + 4000 * 55 * 55, p.Ix);
        Near(p.Ix / 155, p.Wx);
        Near(440_000, p.Zx, relative: 1e-9);
        Near(0, p.Ixy);
    }

    [Fact]
    public void Dois_perfis_T_formam_um_I()
    {
        const double d = 0.4, bf = 0.18, tw = 0.01, tf = 0.02;
        var i = new ISection(d, bf, tw, tf).Properties;
        var t = new TeeSection(d / 2, bf, tw, tf).Properties;
        var arm = d / 2 - (d / 2 - t.CentroidY); // do centroide do T até o meio do I

        Near(i.Area, 2 * t.Area);
        Near(i.Ix, 2 * (t.Ix + t.Area * arm * arm));
        Near(i.Iy, 2 * t.Iy);
        Near(i.Zx, 2 * t.Area * arm); // módulo plástico do I = momento estático das duas metades
    }

    [Fact]
    public void Dois_perfis_U_de_costas_formam_um_I()
    {
        const double d = 0.3, bf = 0.09, tw = 0.008, tf = 0.012;
        var u = new ChannelSection(d, bf, tw, tf).Properties;
        var i = new ISection(d, 2 * bf, 2 * tw, tf).Properties;

        Near(i.Area, 2 * u.Area);
        Near(i.Ix, 2 * u.Ix);
        Near(i.Zx, 2 * u.Zx);
        Near(i.Iy, 2 * (u.Iy + u.Area * u.CentroidX * u.CentroidX)); // eixos paralelos até a face da alma
        Near(0, u.Ixy);
        Assert.True(u.CentroidX < bf / 2);
    }

    [Fact]
    public void Cantoneira_de_abas_iguais_tem_eixos_principais_a_45_graus()
    {
        const double leg = 0.1, t = 0.01;
        var p = new AngleSection(leg, t).Properties;

        Near(t * (2 * leg - t), p.Area);
        Near(p.Ix, p.Iy);
        Near(p.CentroidX, p.CentroidY);
        Assert.True(p.Ixy < 0); // abas ao longo de +x e +y a partir do vértice
        Near(45, Math.Abs(p.PrincipalAngle) * 180 / Math.PI);
        Near(p.Ix - p.Ixy, p.I1);
        Near(p.Ix + p.Ixy, p.I2);
        Near(Math.Sqrt(p.I2 / p.Area), p.Rmin);
    }

    [Fact]
    public void Cantoneira_de_abas_desiguais_por_eixos_paralelos()
    {
        // L 150 x 100 x 10 (mm), dois retângulos: 100 x 10 e 10 x 140 (Gere, seções 12.3, 12.5 e 12.7).
        var p = new AngleSection(150, 100, 10).Properties;
        const double a1 = 1000, a2 = 1400;
        var cx = (a1 * 50 + a2 * 5) / 2400;
        var cy = (a1 * 5 + a2 * 80) / 2400;

        Near(2400, p.Area);
        Near(cx, p.CentroidX);
        Near(cy, p.CentroidY);
        Near(100 * 1000.0 / 12 + a1 * (5 - cy) * (5 - cy) + 10 * 140.0 * 140 * 140 / 12 + a2 * (80 - cy) * (80 - cy), p.Ix);
        Near(10 * 100.0 * 100 * 100 / 12 + a1 * (50 - cx) * (50 - cx) + 140 * 1000.0 / 12 + a2 * (5 - cx) * (5 - cx), p.Iy);
        Near(a1 * (50 - cx) * (5 - cy) + a2 * (5 - cx) * (80 - cy), p.Ixy);
    }

    [Fact]
    public void Dimensoes_invalidas_sao_recusadas()
    {
        Assert.Throws<ArgumentOutOfRangeException>(() => new RectangleSection(0, 1));
        Assert.Throws<ArgumentOutOfRangeException>(() => new CircleSection(-1));
        Assert.Throws<ArgumentOutOfRangeException>(() => new CircleSection(double.NaN));
        Assert.Throws<ArgumentException>(() => new CircularTubeSection(0.1, 0.05));
        Assert.Throws<ArgumentException>(() => new RectangularTubeSection(0.1, 0.2, 0.06));
        Assert.Throws<ArgumentException>(() => new ISection(0.2, 0.1, 0.01, 0.1));
        Assert.Throws<ArgumentException>(() => new ISection(0.2, 0.1, 0.01, 0.01, r: 0.05));
        Assert.Throws<ArgumentException>(() => new AngleSection(0.1, 0.1, 0.1));
    }

    [Fact]
    public void Nome_padrao_e_nome_informado()
    {
        Assert.Equal("Retângulo 0,2 x 0,5", new RectangleSection(0.2, 0.5).Name);
        Assert.Equal("V1", new RectangleSection(0.2, 0.5, "V1").Name);
    }
}
