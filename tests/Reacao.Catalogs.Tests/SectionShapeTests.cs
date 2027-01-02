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
    public void Cantoneira_com_raios_de_laminacao_area_pela_formula_fechada()
    {
        // Cada concordância de 90° de raio r acrescenta (reentrante) ou tira (ponta) r²·(1 − π/4):
        // A = t·(a + b − t) + (1 − π/4)·(r1² − 2·r2²).
        const double a = 0.100, b = 0.075, t = 0.008, r1 = 0.010, r2 = 0.005;
        var sharp = new AngleSection(a, b, t).Properties;
        var rolled = new AngleSection(a, b, t, r1, r2).Properties;

        Near(t * (a + b - t), sharp.Area);
        Near(t * (a + b - t) + (1 - Math.PI / 4) * (r1 * r1 - 2 * r2 * r2), rolled.Area, relative: 1e-6);
        Near(sharp.Width, rolled.Width);
        Near(sharp.Height, rolled.Height);
        Assert.Throws<ArgumentException>(() => new AngleSection(a, b, t, r1, toeRadius: 0.009));
        Assert.Throws<ArgumentException>(() => new AngleSection(0.03, 0.03, 0.005, rootRadius: 0.03));
    }

    [Fact]
    public void Z_simples_dobrado_de_cantos_vivos_recai_no_Z_de_parede_fina()
    {
        // Com raio de dobra zero e abas iguais, o Z dobrado tem a linha média do Z de cantos vivos (ZSection).
        const double h = 0.200, b = 0.075, t = 0.003;
        var bent = new ColdFormedZSection(h, b, t, innerRadius: 0);
        var sharp = new ZSection(h, b, t).Properties;
        var p = bent.Properties;

        // Raio interno zero ainda arredonda a face externa da dobra (raio t): cada canto perde (1 − π/4)·t².
        Near(sharp.Area - 2 * (1 - Math.PI / 4) * t * t, p.Area, relative: 1e-6);
        Near(sharp.Ix, p.Ix, relative: 0.01);
        Near(sharp.Iy, p.Iy, relative: 0.01);
        // Centro de cisalhamento e Cw saem da mesma linha média de cantos vivos.
        Near(sharp.Cw!.Value, p.Cw!.Value, relative: 1e-6);
        // Com dobras arredondadas: A = t × comprimento desenvolvido.
        var rounded = new ColdFormedZSection(h, 0.080, 0.060, t, innerRadius: t);
        Near(t * rounded.DevelopedLength, rounded.Properties.Area, relative: 1e-6);
        Near(t * (0.080 + 0.060 + h - 2 * t - 2 * (2 - Math.PI / 2) * (t + t / 2)), rounded.Properties.Area, relative: 1e-6);
    }

    [Fact]
    public void Cantoneira_enrijecida_area_e_simetria()
    {
        // A = t × comprimento desenvolvido; com abas iguais a seção é simétrica em relação à bissetriz,
        // então Ix = Iy e o centroide fica sobre ela.
        const double leg = 0.060, d = 0.015, t = 0.002, ri = 0.002;
        var section = new ColdFormedLippedAngleSection(leg, leg, d, t, ri);
        var p = section.Properties;

        Near(t * section.DevelopedLength, p.Area, relative: 1e-6);
        // Quatro trechos retos (2 abas e 2 enrijecedores) e 3 dobras de 90° com raio médio ri + t/2.
        var rm = ri + t / 2;
        Near(t * (2 * leg + 2 * d - 3 * t - 3 * (2 - Math.PI / 2) * rm), p.Area, relative: 1e-6);
        Near(p.Ix, p.Iy, relative: 1e-9);
        Near(p.CentroidX, p.CentroidY);
        Assert.True(p.Area > new ColdFormedAngleSection(leg, leg, t, ri).Properties.Area);
        Assert.Throws<ArgumentException>(() => new ColdFormedLippedAngleSection(leg, leg, 0.058, t, ri));
    }

    [Fact]
    public void Cartola_de_almas_inclinadas_recai_na_cartola_de_almas_verticais()
    {
        // Com bt = bb as almas ficam verticais e a seção é a cartola da NBR 6355; lá o enrijecedor D é
        // medido do canto externo da dobra (face interna da alma), então a aba daqui vale D − t.
        const double bw = 0.100, bf = 0.060, d = 0.025, t = 0.002, ri = 0.002;
        var vertical = new ColdFormedHatSection(bw, bf, d, t, ri).Properties;
        var trapezoidal = new ColdFormedTrapezoidalHatSection(bw, bf, bf, d - t, t, ri).Properties;

        Near(vertical.Area, trapezoidal.Area);
        Near(vertical.Ix, trapezoidal.Ix);
        Near(vertical.Iy, trapezoidal.Iy);
        Near(vertical.Cw!.Value, trapezoidal.Cw!.Value, relative: 1e-9);

        // Almas inclinadas e enrijecedores: A = t × comprimento desenvolvido; simétrica em relação a y.
        var hat = new ColdFormedTrapezoidalHatSection(0.100, 0.050, 0.130, 0.025, 0.0016, 0.0016, lip: 0.012);
        var p = hat.Properties;
        Near(0.0016 * hat.DevelopedLength, p.Area, relative: 1e-6);
        Near(p.Width / 2, p.CentroidX);
        Near(0.130 + 2 * 0.025, p.Width, relative: 1e-9);
        Near(0.100, p.Height, relative: 1e-9);
        Assert.True(p.Area > new ColdFormedTrapezoidalHatSection(0.100, 0.050, 0.130, 0.025, 0.0016, 0.0016).Properties.Area);
    }

    [Fact]
    public void Trilho_de_faces_planas_por_trapezios()
    {
        // Sem raios, o trilho é a soma de dois trapézios (patim e boleto) e da alma. Com hp e hc medidos
        // no eixo: patim = B·hp − i·B²/4; boleto = C·hc − i·C²/4; alma entre os encontros das faces
        // inclinadas, de altura H − hc − hp + i·tw, mais o que as cunhas deixam de cobrir.
        const double h = 0.150, b = 0.130, c = 0.065, tw = 0.014, hc = 0.040, hp = 0.026, i = 0.25;
        var rail = new RailSection(h, b, c, tw, hc, hp, i);
        var p = rail.Properties;

        var footArea = b * hp - i * b * b / 4;
        var headArea = c * hc - i * c * c / 4;
        // A alma vai de hp − i·tw/2 a H − hc + i·tw/2; desconta as duas cunhas centrais já contadas.
        var webArea = tw * (h - hc - hp + i * tw) - 2 * (i * tw * tw / 4);
        Near(footArea + headArea + webArea, p.Area);
        Near(hp - i * b / 2, rail.BaseEdge);
        Near(hc - i * c / 2, rail.HeadEdge);
        Near(b / 2, p.CentroidX);
        Assert.True(p.CentroidY < h / 2);

        // Raio das faces da alma: a espessura cresce para fora da altura do centro do raio.
        var curved = new RailSection(h, b, c, tw, hc, hp, i, webRadius: 0.35, webRadiusHeight: 0.075).Properties;
        Assert.True(curved.Area > p.Area);
        // Coroamento: tira material do topo.
        var crowned = new RailSection(h, b, c, tw, hc, hp, i, crownRadius: 0.30).Properties;
        Assert.True(crowned.Area < p.Area);
        Near(h, crowned.Height);
        Assert.Throws<ArgumentException>(() => new RailSection(h, b, c, tw, 0.09, 0.07, i));
    }

    [Fact]
    public void Tubo_oblongo_e_tubo_retangular_com_raio_igual_a_metade_do_lado()
    {
        // Lados planos e extremos em semicírculo: A = t·[2·(h − b) + π·(b − t)], com b o lado menor.
        const double b = 0.030, h = 0.060, t = 0.0015;
        var p = new RectangularTubeSection(b, h, t, b / 2).Properties;
        Near(t * (2 * (h - b) + Math.PI * (b - t)), p.Area, relative: 1e-5);
    }

    [Fact]
    public void Perfil_I_monossimetrico_por_eixos_paralelos()
    {
        // Três retângulos e o teorema dos eixos paralelos (Gere, Mecânica dos Materiais, seção 12.5).
        // Centro de cisalhamento e Cw de I de mesas desiguais pela teoria de parede fina aberta
        // (Timoshenko e Gere, Theory of Elastic Stability, 2ª ed., seção 5.3).
        const double d = 0.45, bs = 0.15, ts = 0.008, bi = 0.25, ti = 0.0125, tw = 0.0063;
        var p = new MonosymmetricISection(d, bs, ts, bi, ti, tw).Properties;
        var hw = d - ts - ti;
        double a1 = bi * ti, a2 = hw * tw, a3 = bs * ts;
        double y1 = ti / 2, y2 = ti + hw / 2, y3 = d - ts / 2;
        var area = a1 + a2 + a3;
        var yc = (a1 * y1 + a2 * y2 + a3 * y3) / area;

        Near(area, p.Area);
        Near(yc, p.CentroidY);
        Near(bi / 2, p.CentroidX);
        Near(bi * ti * ti * ti / 12 + a1 * (yc - y1) * (yc - y1) + tw * hw * hw * hw / 12 + a2 * (yc - y2) * (yc - y2)
             + bs * ts * ts * ts / 12 + a3 * (yc - y3) * (yc - y3), p.Ix);
        Near((ti * bi * bi * bi + hw * tw * tw * tw + ts * bs * bs * bs) / 12, p.Iy);

        double h0 = d - ts / 2 - ti / 2, i1 = ts * bs * bs * bs / 12, i2 = ti * bi * bi * bi / 12;
        // Linha neutra plástica na alma, a yp da face inferior: bi·ti + tw·(yp − ti) = A/2.
        var yp = ti + (area / 2 - a1) / tw;
        Near(a1 * (yp - y1) + tw * (yp - ti) * (yp - ti) / 2 + tw * (d - ts - yp) * (d - ts - yp) / 2 + a3 * (y3 - yp), p.Zx, relative: 1e-6);
        Near(ti / 2 + h0 * i1 / (i1 + i2), p.ShearCenterY!.Value);
        Near(h0 * h0 * i1 * i2 / (i1 + i2), p.Cw!.Value);
        Near((bs * ts * ts * ts + bi * ti * ti * ti + h0 * tw * tw * tw) / 3, p.J);
    }

    [Fact]
    public void Perfil_I_monossimetrico_de_mesas_iguais_recai_no_I_simetrico()
    {
        const double d = 0.5, bf = 0.2, tw = 0.008, tf = 0.016;
        var mono = new MonosymmetricISection(d, bf, tf, bf, tf, tw).Properties;
        var sym = new ISection(d, bf, tw, tf).Properties;

        Near(sym.Area, mono.Area);
        Near(sym.Ix, mono.Ix);
        Near(sym.Iy, mono.Iy);
        Near(sym.Zx, mono.Zx, relative: 1e-6);
        Near(sym.J, mono.J);
        Near(d / 2, mono.ShearCenterY!.Value);
        // No I simétrico o Cw usa o Iy completo (com a alma); aqui só as mesas.
        Near(sym.Cw!.Value, mono.Cw!.Value, relative: 1e-3);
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
    public void Retangulo_de_cantos_arredondados_vira_circulo()
    {
        // Contorno com arcos: um tubo "quadrado" com raio de canto igual a meio lado é um tubo circular.
        const double d = 0.2, t = 0.01;
        var rounded = new RectangularTubeSection(d, d, t, r: d / 2).Properties;
        var circle = new CircularTubeSection(d, t).Properties;

        Near(circle.Area, rounded.Area, relative: 1e-6);
        Near(circle.Ix, rounded.Ix, relative: 1e-5);
        Near(circle.Iy, rounded.Iy, relative: 1e-5);
        Near(circle.Zx, rounded.Zx, relative: 1e-4);
        Near(circle.J, rounded.J, relative: 5e-3); // Bredt (parede fina) contra a solução exata
        Near(0, rounded.Ixy);
    }

    [Fact]
    public void Tubo_retangular_com_raio_nos_cantos()
    {
        const double b = 0.1, h = 0.15, t = 0.005, ro = 0.01, ri = ro - t;
        var p = new RectangularTubeSection(b, h, t, ro).Properties;
        var sharp = new RectangularTubeSection(b, h, t).Properties;

        Near(2 * t * (b + h - 2 * t) - (4 - Math.PI) * (ro * ro - ri * ri), p.Area, relative: 1e-7);
        Assert.True(p.Area < sharp.Area && p.Ix < sharp.Ix && p.Zx < sharp.Zx);
        Near(b / 2, p.CentroidX);
        Near(h / 2, p.ShearCenterY!.Value);
    }

    [Fact]
    public void Perfis_de_mesas_inclinadas()
    {
        // tf é a espessura no meio do balanço da mesa, então a área não depende da inclinação:
        // A = d·tw + 2(bf − tw)·tf, tanto no I quanto no U.
        const double d = 0.1524, tw = 0.00508, tf = 0.00871;
        var u = new TaperedChannelSection(d, 0.04877, tw, tf);
        var i = new TaperedISection(d, 0.08463, 0.00589, 0.00912);

        Near(d * tw + 2 * (0.04877 - tw) * tf, u.Properties.Area);
        Near(d * 0.00589 + 2 * (0.08463 - 0.00589) * 0.00912, i.Properties.Area);
        Near(tf - (0.04877 - tw) / 12, u.ToeThickness);
        Near(tf + (0.04877 - tw) / 12, u.RootThickness);
        Near(0, i.Properties.Ixy);
        Near(d / 2, u.Properties.CentroidY);

        // Sem inclinação, viram os perfis de mesas paralelas.
        var uFlat = new TaperedChannelSection(d, 0.04877, tw, tf, slope: 0).Properties;
        var uParallel = new ChannelSection(d, 0.04877, tw, tf).Properties;
        Near(uParallel.Area, uFlat.Area);
        Near(uParallel.Ix, uFlat.Ix);
        Near(uParallel.Iy, uFlat.Iy);
        Near(uParallel.Zx, uFlat.Zx);
        Near(uParallel.CentroidX, uFlat.CentroidX);
        var iFlat = new TaperedISection(d, 0.08463, 0.00589, 0.00912, slope: 0).Properties;
        var iParallel = new ISection(d, 0.08463, 0.00589, 0.00912).Properties;
        Near(iParallel.Ix, iFlat.Ix);
        Near(iParallel.Iy, iFlat.Iy);
        Near(iParallel.Zy, iFlat.Zy);

        // Com a mesma área, a inclinação leva material para perto da alma: Iy do U diminui.
        Assert.True(u.Properties.Iy < uParallel.Iy);
        Near(uParallel.Ix, u.Properties.Ix, relative: 2e-2);
    }

    [Fact]
    public void Perfil_U_centro_de_cisalhamento_e_empenamento_por_dois_caminhos()
    {
        // Fórmulas fechadas do U de parede fina (b e h pela linha média):
        // e = 3b²tf/(6b·tf + h·tw) e Cw = tf·b³·h²/12 · (3b·tf + 2h·tw)/(6b·tf + h·tw),
        // contra a integração numérica da área setorial na linha média.
        const double bw = 0.2, bf = 0.075, t = 0.003;
        var (e, cw) = ChannelSection.ThinWall(bw, bf, t, t);
        var line = new (double X, double Y)[] { (bf, t / 2), (t / 2, t / 2), (t / 2, bw - t / 2), (bf, bw - t / 2) };
        var (sc, cwNumeric, wn) = ThinWalledPath.Solve(line, t);

        Near(t / 2 - e, sc.X, relative: 1e-9);
        // Maior |ω| normalizado: na ponta da mesa, h·(b − e)/2 (Seaburg e Carter, AISC Design Guide 9, 1997, apêndice A).
        Near((bw - t) / 2 * Math.Max(bf - t / 2 - e, e), wn, relative: 1e-9);
        Near(bw / 2, sc.Y, relative: 1e-9);
        Near(cw, cwNumeric, relative: 1e-9);

        // O perfil formado a frio usa a integração; o centro de cisalhamento fica fora, atrás da alma.
        var p = new ColdFormedChannelSection(bw, bf, t, innerRadius: t).Properties;
        Assert.True(p.ShearCenterX < 0);
        Near(bw / 2, p.ShearCenterY!.Value);
        Near(cw, p.Cw!.Value, relative: 1e-9);
        Near(wn, new ColdFormedChannelSection(bw, bf, t, innerRadius: t).NormalizedWarping, relative: 1e-9);
        Near(0, p.Ixy);
    }

    [Fact]
    public void Perfil_Z_empenamento_e_centro_de_cisalhamento()
    {
        // Z de parede fina: Cw = t·b³·h²·(b + 2h)/(12·(2b + h)), com b e h pela linha média;
        // por simetria de ponto, o centro de cisalhamento coincide com o centroide.
        const double h = 0.2, b = 0.075, t = 0.003;
        var p = new ZSection(h, b, t).Properties;
        double bm = b - t / 2, hm = h - t;

        Near(t * bm * bm * bm * hm * hm * (bm + 2 * hm) / (12 * (2 * bm + hm)), p.Cw!.Value, relative: 1e-9);
        Near(p.CentroidX, p.ShearCenterX!.Value, absolute: 1e-12);
        Near(p.CentroidY, p.ShearCenterY!.Value, absolute: 1e-12);
    }

    [Fact]
    public void Perfis_formados_a_frio()
    {
        const double bw = 0.15, bf = 0.06, lip = 0.02, t = 0.002;
        var u = new ColdFormedChannelSection(bw, bf, t, innerRadius: t);
        var ue = new ColdFormedLippedChannelSection(bw, bf, lip, t, innerRadius: t);
        var l = new ColdFormedAngleSection(0.05, 0.05, t, innerRadius: t);

        // Comprimento desenvolvido: soma dos trechos externos menos, por dobra de 90°,
        // 2(ri + t) − (π/2)(ri + t/2).
        var bend = 2 * (t + t) - Math.PI / 2 * (t + t / 2);
        Near(bw + 2 * bf - 2 * bend, u.DevelopedLength);
        Near(bw + 2 * bf + 2 * lip - 4 * bend, ue.DevelopedLength);
        Near(0.05 + 0.05 - bend, l.DevelopedLength);
        Near(t * u.DevelopedLength, u.Properties.Area, relative: 1e-6);
        Near(t * ue.DevelopedLength, ue.Properties.Area, relative: 1e-6);
        Near(t * l.DevelopedLength, l.Properties.Area, relative: 1e-6);

        // Envolvente e simetria.
        Near(bf, ue.Properties.Width);
        Near(bw, ue.Properties.Height);
        Near(bw / 2, ue.Properties.CentroidY);
        Near(0, ue.Properties.Ixy);
        Assert.True(ue.Properties.Ix > u.Properties.Ix);   // os enrijecedores somam inércia
        Assert.True(ue.Properties.Cw > u.Properties.Cw);
        Assert.True(ue.Properties.ShearCenterX < u.Properties.ShearCenterX); // e afastam o centro de cisalhamento

        // Cantoneira: centro de cisalhamento no encontro das linhas médias e Cw nulo na linha média.
        Near(t / 2, l.Properties.ShearCenterX!.Value, absolute: 1e-12);
        Near(t / 2, l.Properties.ShearCenterY!.Value, absolute: 1e-12);
        Near(0, l.Properties.Cw!.Value, absolute: 1e-20);
        Near(45, Math.Abs(l.Properties.PrincipalAngle) * 180 / Math.PI, relative: 1e-9);

        // Com raio interno bem pequeno, o U dobrado tende ao U de cantos vivos por dentro.
        var sharp = new ChannelSection(bw, bf, t, t).Properties;
        var tiny = new ColdFormedChannelSection(bw, bf, t, innerRadius: 1e-9).Properties;
        Near(sharp.Area - 2 * (1 - Math.PI / 4) * t * t, tiny.Area, relative: 1e-6); // só os cantos externos arredondados
        Near(sharp.Ix, tiny.Ix, relative: 1e-2);
    }

    [Fact]
    public void Perfil_Z_enrijecido_formado_a_frio()
    {
        const double bw = 0.2, bf = 0.065, lip = 0.015, t = 0.002;
        var bend = 2 * (t + t) - Math.PI / 2 * (t + t / 2); // desconto por dobra de 90° com ri = t
        var z = new ColdFormedLippedZSection(bw, bf, lip, t, innerRadius: t);
        var p = z.Properties;

        // Solução fechada: A = t × comprimento desenvolvido.
        Near(bw + 2 * bf + 2 * lip - 4 * bend, z.DevelopedLength);
        Near(t * z.DevelopedLength, p.Area, relative: 1e-6);
        // Abas iguais: simetria de ponto, então o centro de cisalhamento coincide com o centroide,
        // que fica no meio da altura, e os eixos principais são inclinados.
        Near(bw / 2, p.CentroidY, relative: 1e-9);
        Near(p.CentroidX, p.ShearCenterX!.Value, absolute: 1e-12);
        Near(p.CentroidY, p.ShearCenterY!.Value, absolute: 1e-12);
        Assert.True(p.Ixy != 0 && Math.Abs(p.PrincipalAngle) > 0.05);
        Near(2 * bf - t, p.Width);
        Near(bw, p.Height);

        // Abas desiguais (terça Metsec): perde a simetria de ponto e ganha área com a aba maior.
        var unequal = new ColdFormedLippedZSection(bw, 0.065, 0.060, 0.014, 0.016, t, t);
        Near(bw + 0.065 + 0.060 + 0.014 + 0.016 - 4 * bend, unequal.DevelopedLength);
        Near(t * unequal.DevelopedLength, unequal.Properties.Area, relative: 1e-6);
        Assert.True(Math.Abs(unequal.Properties.CentroidY - bw / 2) > 1e-5);

        // Mesmo comprimento desenvolvido e mesma altura do U enrijecido: mesma área e mesmo Ix.
        var c = new ColdFormedLippedChannelSection(bw, bf, lip, t, innerRadius: t).Properties;
        Near(c.Area, p.Area, relative: 1e-9);
        Near(c.Ix, p.Ix, relative: 1e-9);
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
        Assert.Throws<ArgumentException>(() => new RectangularTubeSection(0.1, 0.2, 0.005, r: 0.06));
        Assert.Throws<ArgumentException>(() => new TaperedChannelSection(0.1, 0.2, 0.005, 0.006)); // mesa sem espessura na ponta
        Assert.Throws<ArgumentException>(() => new ColdFormedChannelSection(0.1, 0.004, 0.003, 0.003));
        Assert.Throws<ArgumentException>(() => new ColdFormedLippedChannelSection(0.1, 0.05, 0.06, 0.002, 0.002));
    }

    [Fact]
    public void Nome_padrao_e_nome_informado()
    {
        Assert.Equal("Retângulo 0,2 x 0,5", new RectangleSection(0.2, 0.5).Name);
        Assert.Equal("V1", new RectangleSection(0.2, 0.5, "V1").Name);
    }
}
