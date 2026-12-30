using Reacao.Catalogs.Profiles;
using Reacao.Catalogs.Sections;
using static Reacao.Catalogs.Tests.Check;

namespace Reacao.Catalogs.Tests;

/// <summary>
/// Seções de concreto paramétricas (ADR 0240) contra soluções fechadas.
/// Fontes: Gere, Mecânica dos Materiais, cap. 12, seções 12.3 a 12.5 (centroide, teorema dos eixos paralelos e
/// produto de inércia) e apêndice D (retângulo e círculo); Timoshenko e Goodier, Teoria da Elasticidade, 3ª ed.,
/// torção da barra circular e da retangular; ABNT NBR 6118:2023, item 8.2.2 (massa específica do concreto armado).
/// </summary>
public class ConcreteSectionTests
{
    private static Dictionary<string, double> Mm(params (string Name, double Cm)[] dims) =>
        dims.ToDictionary(d => d.Name, d => d.Cm * 10);

    /// <summary>Cotas do caixão celular em centímetros e o número de células.</summary>
    private static Dictionary<string, double> Box(double b, double h, double ts, double ti, double tw, double n) =>
        new(Mm(("b", b), ("h", h), ("ts", ts), ("ti", ti), ("tw", tw))) { ["n"] = n };

    [Fact]
    public void Retangular_pelas_formulas_do_retangulo()
    {
        var p = ConcreteSections.Create(ProfileShape.ConcreteRectangle, Mm(("b", 20), ("h", 50)));
        var q = p.Properties;
        const double b = 0.20, h = 0.50;

        Assert.Equal("Ret 20x50", p.Designation);
        Near(b * h, q.Area);
        Near(b * h * h * h / 12, q.Ix);
        Near(h * b * b * b / 12, q.Iy);
        Near(b * h * h / 4, q.Zx);
        Near(RectangleSection.TorsionConstant(b, h), q.J);
        // NBR 6118:2023, item 8.2.2: concreto armado com 2.500 kg/m³.
        Near(2500 * b * h, p.MassPerMeter);
        Assert.Equal(2500, p.Density);
        Near(b, q.Width);
        Near(h, q.Height);
    }

    [Fact]
    public void Circular_com_J_igual_ao_momento_polar()
    {
        var p = ConcreteSections.Create(ProfileShape.ConcreteCircle, Mm(("d", 40)));
        var q = p.Properties;
        const double d = 0.40;

        Assert.Equal("Cir Ø40", p.Designation);
        Near(Math.PI * d * d / 4, q.Area);
        Near(Math.PI * Math.Pow(d, 4) / 64, q.Ix);
        Near(Math.PI * Math.Pow(d, 4) / 32, q.J);
        Near(2500 * Math.PI * d * d / 4, p.MassPerMeter);
    }

    [Fact]
    public void Viga_T_por_eixos_paralelos_e_linha_neutra_plastica()
    {
        // bw = 20, h = 60, bf = 80, hf = 10 cm. Mesa (80 × 10) e alma (20 × 50).
        var p = ConcreteSections.Create(ProfileShape.ConcreteTee, Mm(("bw", 20), ("h", 60), ("bf", 80), ("hf", 10)));
        var q = p.Properties;
        const double bw = 0.20, h = 0.60, bf = 0.80, hf = 0.10;
        double af = bf * hf, aw = bw * (h - hf), a = af + aw;
        double yf = h - hf / 2, yw = (h - hf) / 2;
        var yc = (af * yf + aw * yw) / a;

        Assert.Equal("T 20x60 mesa 80x10", p.Designation);
        Near(a, q.Area);
        Near(yc, q.CentroidY);
        Near(bf * hf * hf * hf / 12 + af * (yf - yc) * (yf - yc) + bw * Math.Pow(h - hf, 3) / 12 + aw * (yw - yc) * (yw - yc), q.Ix);
        Near((hf * bf * bf * bf + (h - hf) * bw * bw * bw) / 12, q.Iy);
        Near(0, q.Ixy, absolute: 1e-12);
        Near(bf / 2, q.CentroidX);
        Near(bf, q.Width);
        Near(h, q.Height);

        // Linha neutra plástica: A/2 = 0,09 m² > mesa (0,08 m²), então corta a alma a 0,15 m do topo.
        var yp = hf + (a / 2 - af) / bw;
        Near(0.15, yp);
        var zx = af * (yp - hf / 2) + bw * (yp - hf) * (yp - hf) / 2 + bw * (h - yp) * (h - yp) / 2;
        Near(zx, q.Zx, relative: 1e-6);
        Near(0.0285, zx);
    }

    [Fact]
    public void Viga_L_com_produto_de_inercia()
    {
        // bw = 20, h = 50, bf = 60 (com a alma), hf = 12 cm; mesa para a direita da alma.
        var p = ConcreteSections.Create(ProfileShape.ConcreteL, Mm(("bw", 20), ("h", 50), ("bf", 60), ("hf", 12)));
        var q = p.Properties;
        const double bw = 0.20, h = 0.50, bf = 0.60, hf = 0.12;
        // Mesa: x de 0 a bf, y de h − hf a h. Alma: x de 0 a bw, y de 0 a h − hf.
        double af = bf * hf, aw = bw * (h - hf), a = af + aw;
        double xf = bf / 2, yf = h - hf / 2, xw = bw / 2, yw = (h - hf) / 2;
        double xc = (af * xf + aw * xw) / a, yc = (af * yf + aw * yw) / a;

        Near(a, q.Area);
        Near(xc, q.CentroidX);
        Near(yc, q.CentroidY);
        Near(bf * Math.Pow(hf, 3) / 12 + af * (yf - yc) * (yf - yc) + bw * Math.Pow(h - hf, 3) / 12 + aw * (yw - yc) * (yw - yc), q.Ix);
        Near(hf * Math.Pow(bf, 3) / 12 + af * (xf - xc) * (xf - xc) + (h - hf) * Math.Pow(bw, 3) / 12 + aw * (xw - xc) * (xw - xc), q.Iy);
        // Produto de inércia de cada retângulo é nulo nos próprios eixos: só a parcela de transporte.
        Near(af * (xf - xc) * (yf - yc) + aw * (xw - xc) * (yw - yc), q.Ixy);
        Assert.True(q.Ixy > 0);
        Assert.NotEqual(0, q.PrincipalAngle);
    }

    [Fact]
    public void Secao_I_de_mesas_desiguais()
    {
        // Viga pré-moldada: bw = 15, h = 100, mesa superior 60 × 12, inferior 40 × 20 cm.
        var p = ConcreteSections.Create(ProfileShape.ConcreteI,
            Mm(("bw", 15), ("h", 100), ("bfs", 60), ("hfs", 12), ("bfi", 40), ("hfi", 20)));
        var q = p.Properties;
        const double bw = 0.15, h = 1.00, bfs = 0.60, hfs = 0.12, bfi = 0.40, hfi = 0.20;
        double a1 = bfi * hfi, a2 = bw * (h - hfs - hfi), a3 = bfs * hfs, a = a1 + a2 + a3;
        double y1 = hfi / 2, y2 = hfi + (h - hfs - hfi) / 2, y3 = h - hfs / 2;
        var yc = (a1 * y1 + a2 * y2 + a3 * y3) / a;

        Assert.Equal("I 15x100 mesas 60x12 40x20", p.Designation);
        Near(a, q.Area);
        Near(yc, q.CentroidY);
        Near(bfi * Math.Pow(hfi, 3) / 12 + a1 * (y1 - yc) * (y1 - yc) + bw * Math.Pow(h - hfs - hfi, 3) / 12 + a2 * (y2 - yc) * (y2 - yc)
             + bfs * Math.Pow(hfs, 3) / 12 + a3 * (y3 - yc) * (y3 - yc), q.Ix);
        Near((hfi * Math.Pow(bfi, 3) + (h - hfs - hfi) * Math.Pow(bw, 3) + hfs * Math.Pow(bfs, 3)) / 12, q.Iy);
        Near(0, q.Ixy, absolute: 1e-12);
        Near(2500 * a, p.MassPerMeter);
    }

    [Fact]
    public void Torcao_pela_funcao_de_Prandtl_e_por_retangulos()
    {
        static double J(double a, double b) => RectangleSection.TorsionConstant(a, b);
        const double bw = 0.20, h = 0.60, bf = 0.80, hf = 0.10;
        var tee = FlangedConcreteSection.Tee(h, bw, bf, hf);

        // Estimativa por retângulos: (a) alma em toda a altura + dois balanços; (b) mesa inteira + alma abaixo. Vale a maior.
        var webFull = J(bw, h) + 2 * J((bf - bw) / 2, hf);
        var flangeFull = J(bf, hf) + J(bw, h - hf);
        Near(Math.Max(webFull, flangeFull), tee.TorsionByRectangles());
        // A função de Prandtl no contorno real fica acima: o encontro da mesa com a alma enrijece (Timoshenko e
        // Goodier, cap. 10). Nesta viga, cerca de 7 % acima da soma de retângulos.
        Assert.InRange(tee.Properties.J / webFull, 1.0, 1.15);

        // Mesa da largura da alma: a seção é o retângulo bw × h e J volta à série de Saint-Venant.
        var rect = FlangedConcreteSection.Tee(h, bw, bw, hf).Properties;
        Near(J(bw, h), rect.J, 0.01);
        Near(bw * h, rect.Area);
        Near(bw * h * h * h / 12, rect.Ix);
    }

    [Fact]
    public void Misula_interpola_as_cotas()
    {
        // Viga 20 × 40 com mísula até 20 × 80: no meio, 20 × 60 (cotas lineares, inércia pelo retângulo).
        var end = ConcreteSections.Create(ProfileShape.ConcreteRectangle, Mm(("b", 20), ("h", 80)));
        var span = ConcreteSections.Create(ProfileShape.ConcreteRectangle, Mm(("b", 20), ("h", 40)));
        var mid = ConcreteSections.Interpolate(span, end, 0.5);
        Assert.Equal("Ret 20x60", mid.Designation);
        Near(0.2 * Math.Pow(0.6, 3) / 12, mid.Properties.Ix);
        Assert.Equal(span.Designation, ConcreteSections.Interpolate(span, end, 0).Designation);
        Assert.Throws<ArgumentException>(() => ConcreteSections.Interpolate(span, ProfileCatalogs.FindAll("Cir Ø40").Single(), 0.5));
        Assert.Throws<ArgumentOutOfRangeException>(() => ConcreteSections.Interpolate(span, end, 1.5));
    }

    [Fact]
    public void Misulas_por_cota_ao_longo_da_barra()
    {
        // Viga 20 × 40 de 6 m, mísula de 1 m com +40 cm no início e de 0,5 m com +20 cm no fim, 2 trechos cada.
        // Alturas lineares na mísula; inércia do retângulo b·h³/12 (Gere, apêndice D) em cada ponto.
        var span = ConcreteSections.Create(ProfileShape.ConcreteRectangle, Mm(("b", 20), ("h", 40)));
        var s = ConcreteSections.HaunchStations(span, 6, (1, 400), (0.5, 200), divisions: 2);
        Assert.Equal([0, 0.5, 1, 5.5, 5.75, 6], s.Select(p => p.Position));
        Assert.Equal(["Ret 20x80", "Ret 20x60", "Ret 20x40", "Ret 20x40", "Ret 20x50", "Ret 20x60"], s.Select(p => p.Profile.Designation));
        Near(0.2 * Math.Pow(0.6, 3) / 12, s[1].Profile.Properties.Ix);

        // T: só a altura cresce, a mesa fica.
        var tee = ConcreteSections.Create(ProfileShape.ConcreteTee, Mm(("bw", 20), ("h", 60), ("bf", 80), ("hf", 12)));
        Assert.Equal("T 20x90 mesa 80x12", ConcreteSections.HaunchStations(tee, 5, (1, 300), (0, 0))[0].Profile.Designation);

        // Sem mísula: só as pontas. Erros: mísulas maiores que a barra, comprimento sem altura, seção sem h.
        Assert.Equal(2, ConcreteSections.HaunchStations(span, 6, (0, 0), (0, 0)).Count);
        Assert.Equal([0, 0.5, 1, 1.5, 2], ConcreteSections.HaunchStations(span, 2, (1, 100), (1, 100), divisions: 2).Select(p => p.Position)); // mísulas se encontram no meio
        Assert.Throws<ArgumentException>(() => ConcreteSections.HaunchStations(span, 1.5, (1, 100), (1, 100)));
        Assert.Throws<ArgumentException>(() => ConcreteSections.HaunchStations(span, 6, (1, 0), (0, 0)));
        Assert.Throws<ArgumentException>(() => ConcreteSections.HaunchStations(ProfileCatalogs.FindAll("Cir Ø40").Single(), 6, (1, 100), (0, 0)));
    }

    [Fact]
    public void Caixao_celular_e_de_paredes_diferentes()
    {
        // Uma célula de paredes iguais: o mesmo caixão de parede única (Ret 60x120 vazada 15).
        var single = ConcreteSections.Create(ProfileShape.ConcreteCellularBox, Box(60, 120, 15, 15, 15, 1));
        var tube = ConcreteSections.Create(ProfileShape.ConcreteHollowRectangle, Mm(("b", 60), ("h", 120), ("t", 15))).Properties;
        Assert.Equal("Caixão 60x120 lajes 15 15 almas 15 células 1", single.Designation);
        Near(tube.Area, single.Properties.Area);
        Near(tube.Ix, single.Properties.Ix);
        Near(tube.Iy, single.Properties.Iy);
        Near(tube.J, single.Properties.J);

        // Paredes diferentes, uma célula. Bredt (Timoshenko e Goodier, cap. 10): J = 4·Am² / Σ(s/t), na linha média.
        // Área e Ix pelos retângulos e eixos paralelos (Gere, cap. 12).
        double b = 3, h = 1.8, ts = 0.25, ti = 0.20, tw = 0.30;
        var p = ConcreteSections.Create(ProfileShape.ConcreteCellularBox, Box(300, 180, 25, 20, 30, 1)).Properties;
        double bm = b - tw, hm = h - ts / 2 - ti / 2;
        Near(4 * Math.Pow(bm * hm, 2) / (bm / ts + bm / ti + 2 * hm / tw), p.J, 1e-9);
        double hc = h - ts - ti, bc = b - 2 * tw;
        Near(b * h - bc * hc, p.Area, 1e-12);
        var yc = (b * h * h / 2 - bc * hc * (ti + hc / 2)) / p.Area;
        Near(yc, p.CentroidY, 1e-12);
        Near(b * h * h * h / 12 + b * h * Math.Pow(h / 2 - yc, 2) - bc * hc * hc * hc / 12 - bc * hc * Math.Pow(ti + hc / 2 - yc, 2), p.Ix, 1e-12);
        Assert.Equal(0, p.Cw);

        // Duas células simétricas de paredes iguais: a alma do meio não leva fluxo (simetria), J é o do contorno externo.
        var two = ConcreteSections.Create(ProfileShape.ConcreteCellularBox, Box(300, 180, 20, 20, 20, 2)).Properties;
        double bm2 = 2.8, hm2 = 1.6;
        Near(4 * Math.Pow(bm2 * hm2, 2) / (2 * (bm2 + hm2) / 0.2), two.J, 1e-9);
        Assert.True(ProfileCatalogs.FindAll("Caixão 300x180 lajes 20 20 almas 20 células 2").Single().Properties.Area is var a2 && Math.Abs(a2 - two.Area) < 1e-12);

        Assert.Throws<ArgumentException>(() => ConcreteSections.Create(ProfileShape.ConcreteCellularBox, Box(300, 180, 20, 20, 20, 1.5)));
        Assert.Throws<ArgumentException>(() => ConcreteSections.Create(ProfileShape.ConcreteCellularBox, Box(60, 180, 20, 20, 20, 3)));
    }

    [Fact]
    public void Secoes_vazadas_caixao_e_tubo()
    {
        // Caixão 60 × 120 cm, parede 15 cm: retângulo externo menos o vão de 30 × 90 cm.
        var box = ConcreteSections.Create(ProfileShape.ConcreteHollowRectangle, Mm(("b", 60), ("h", 120), ("t", 15)));
        var q = box.Properties;
        Assert.Equal("Ret 60x120 vazada 15", box.Designation);
        Near(0.60 * 1.20 - 0.30 * 0.90, q.Area);
        Near((0.60 * Math.Pow(1.20, 3) - 0.30 * Math.Pow(0.90, 3)) / 12, q.Ix);
        Near((1.20 * Math.Pow(0.60, 3) - 0.90 * Math.Pow(0.30, 3)) / 12, q.Iy);
        // Bredt pela linha média (Gere, Mecânica dos Materiais, cap. 3, tubos de parede fina; citada de memória):
        // J = 4·Am²·t / Lm, com Am = 0,45 × 1,05 m e Lm = 2 (0,45 + 1,05) m.
        Near(4 * Math.Pow(0.45 * 1.05, 2) * 0.15 / 3.0, q.J);
        Near(2500 * q.Area, box.MassPerMeter);

        // Tubo Ø80, parede 12,5 cm: anel, J = Ip exato.
        var tube = ConcreteSections.Create(ProfileShape.ConcreteHollowCircle, Mm(("d", 80), ("t", 125 / 10.0)));
        var r = tube.Properties;
        const double d = 0.80, di = 0.55;
        Near(Math.PI * (d * d - di * di) / 4, r.Area);
        Near(Math.PI * (Math.Pow(d, 4) - Math.Pow(di, 4)) / 64, r.Ix);
        Near(2 * r.Ix, r.J);

        // Parede que fecha o vão não forma seção.
        Assert.Throws<ArgumentException>(() => ConcreteSections.Create(ProfileShape.ConcreteHollowRectangle, Mm(("b", 30), ("h", 60), ("t", 15))));
        Assert.False(ConcreteSections.TryParse("Cir Ø40 vazada 20", out _));
    }

    [Fact]
    public void Pilar_U_pela_soma_de_retangulos()
    {
        // bw = hf = 20 cm, h = bf = 220 cm: o retângulo de fora menos o vão de 200 × 180 cm, encostado na ponta das mesas.
        var q = ConcreteSections.Create(ProfileShape.ConcreteU, Mm(("bw", 20), ("h", 220), ("bf", 220), ("hf", 20))).Properties;
        const double area = 2.2 * 2.2 - 2.0 * 1.8, xc = (2.2 * 2.2 * 1.1 - 2.0 * 1.8 * 1.2) / area;
        Near(area, q.Area);
        Near(xc, q.CentroidX);
        Near(1.1, q.CentroidY);
        Near(2.2 * Math.Pow(2.2, 3) / 12 - 2.0 * Math.Pow(1.8, 3) / 12, q.Ix);
        Near(Math.Pow(2.2, 4) / 12 + 4.84 * (1.1 - xc) * (1.1 - xc) - 1.8 * 8 / 12 - 3.6 * (1.2 - xc) * (1.2 - xc), q.Iy);
    }

    [Theory]
    [InlineData("Ret 20x50", ProfileShape.ConcreteRectangle)]
    [InlineData("ret 20 x 50", ProfileShape.ConcreteRectangle)]
    [InlineData("Ret 12,5x40", ProfileShape.ConcreteRectangle)]
    [InlineData("Cir Ø40", ProfileShape.ConcreteCircle)]
    [InlineData("Cir 40", ProfileShape.ConcreteCircle)]
    [InlineData("T 20x60 mesa 80x10", ProfileShape.ConcreteTee)]
    [InlineData("L 20x50 mesa 60x12", ProfileShape.ConcreteL)]
    [InlineData("U 20x220 mesa 220x20", ProfileShape.ConcreteU)]
    [InlineData("I 15x100 mesas 60x12 40x20", ProfileShape.ConcreteI)]
    [InlineData("Ret 60x120 vazada 15", ProfileShape.ConcreteHollowRectangle)]
    [InlineData("Cir Ø80 vazada 12,5", ProfileShape.ConcreteHollowCircle)]
    public void Designacao_volta_as_cotas(string designation, ProfileShape shape)
    {
        Assert.True(ConcreteSections.TryParse(designation, out var p));
        Assert.Equal(shape, p!.Shape);
        // A designação gerada pelas cotas lê de volta a mesma seção.
        Assert.True(ConcreteSections.TryParse(p.Designation, out var again));
        Assert.Equal(p.Dimensions, again!.Dimensions);
        // E o catálogo encontra pelo nome, que é o que o documento guarda.
        var found = Assert.Single(ProfileCatalogs.FindAll(designation));
        Assert.Equal(p.Designation, found.Designation);
    }

    [Fact]
    public void Cotas_impossiveis_sao_recusadas()
    {
        Assert.Equal(12.5 * 10, ConcreteSections.TryParse("Ret 12,5x40", out var r) ? r!["b"] : 0);
        Assert.False(ConcreteSections.TryParse("T 20x60 mesa 15x10", out _));   // mesa mais estreita que a alma
        Assert.False(ConcreteSections.TryParse("I 15x30 mesas 60x12 40x20", out _)); // mesas maiores que a altura
        Assert.False(ConcreteSections.TryParse("W 200 x 15", out _));
        Assert.False(ConcreteSections.TryParse("", out _));
        Assert.Throws<ArgumentException>(() => ConcreteSections.Create(ProfileShape.ConcreteTee, Mm(("bw", 20), ("h", 60), ("bf", 80))));
        Assert.Throws<ArgumentException>(() => ConcreteSections.Create(ProfileShape.ConcreteRectangle, Mm(("b", 0), ("h", 50))));
        Assert.Throws<ArgumentException>(() => ConcreteSections.Create(ProfileShape.ParallelFlangeI, Mm(("b", 20), ("h", 50))));
        // Perfil de aço continua vindo do catálogo, não do concreto.
        var steel = ProfileCatalogs.FindAll("W 200 x 15");
        Assert.NotEmpty(steel);
        Assert.DoesNotContain(steel, x => ConcreteSections.IsConcrete(x.Shape));
    }

    [Fact]
    public void Contorno_para_o_desenho_tem_a_area_da_secao()
    {
        foreach (var d in new[] { "Ret 20x50", "Cir Ø40", "T 20x60 mesa 80x10", "L 20x50 mesa 60x12", "I 15x100 mesas 60x12 40x20" })
        {
            var q = ProfileCatalogs.FindAll(d).Single().Properties;
            Assert.NotNull(q.Contour);
            Near(q.Area, q.Contour!.Area, relative: d.StartsWith("Cir") ? 2e-3 : 1e-9);
        }
    }

    [Fact]
    public void Biblioteca_mostra_o_concreto_com_os_formatos_parametricos()
    {
        var concrete = ProfileLibrary.Embedded.Group(Fabrication.Concrete);

        Assert.Equal("Concreto", concrete.Label);
        Assert.Equal(new[] { "Retangular", "Circular", "T", "L", "I", "Retangular vazada", "Circular vazada", "Caixão celular", "U" }, concrete.Shapes.Select(s => s.Label));
        Assert.All(concrete.Shapes, s =>
        {
            Assert.Empty(s.Series);
            Assert.NotNull(s.Parametric);
            Assert.Equal(Fabrication.Concrete, s.Parametric!.Fabrication);
        });
        Assert.Empty(ProfileLibrary.Embedded.MissingShapes(Fabrication.Concrete));
        // Os formatos de aço seguem sem formato paramétrico.
        Assert.All(ProfileLibrary.Embedded.Groups.Where(g => g.Fabrication is not (Fabrication.Concrete or Fabrication.Timber or Fabrication.Welded)).SelectMany(g => g.Shapes),
            s => Assert.Null(s.Parametric));

        var tee = concrete.Shapes.Single(s => s.Shape == ProfileShape.ConcreteTee).Parametric!;
        Assert.Equal(new[] { "bw", "h", "bf", "hf" }, tee.Dimensions.Select(d => d.Name));
        Assert.Equal("T 20x60 mesa 80x10", tee.Create(Mm(("bw", 20), ("h", 60), ("bf", 80), ("hf", 10))).Designation);
    }

    [Fact]
    public void Ponte_para_o_nucleo_e_catalogo_do_usuario()
    {
        var p = ProfileCatalogs.FindAll("T 20x60 mesa 80x10").Single();
        var s = p.ToCoreSection();
        Assert.Equal("T 20x60 mesa 80x10", s.Name);
        Near(p.Properties.Area, s.Area);
        Near(p.Properties.Ix, s.InertiaY);
        Near(p.Properties.Iy, s.InertiaZ);
        Assert.Null(s.Profile); // seção paramétrica: o documento guarda a designação

        // O mesmo formato pode vir num catálogo JSON (do usuário), com a fabricação Concreto por padrão.
        const string json = """
        {"catalogo": "Pré-moldados", "fabricante": "Usuário", "fonte": "teste", "unidade": "mm",
         "familias": [{"familia": "Vigas I", "formato": "concreto-I", "cotas": ["bw", "h", "bfs", "hfs", "bfi", "hfi"],
                       "perfis": [["VPI 100", 150, 1000, 600, 120, 400, 200]]}]}
        """;
        var catalog = ProfileCatalog.Load(new MemoryStream(System.Text.Encoding.UTF8.GetBytes(json)));
        Assert.Equal(Fabrication.Concrete, catalog.Families[0].Fabrication);
        var vpi = catalog.Find("VPI 100");
        var same = ProfileCatalogs.FindAll("I 15x100 mesas 60x12 40x20").Single();
        Near(same.Properties.Ix, vpi.Properties.Ix);
        Near(same.MassPerMeter, vpi.MassPerMeter);
        var library = new ProfileLibrary(new[] { catalog });
        Assert.Single(library.Series(Fabrication.Concrete, ProfileShape.ConcreteI));
    }

    [Fact]
    public void Perfis_soldados_PS_e_PSM_fora_das_tabelas()
    {
        // ABNT NBR 5884:2013, itens 5.1.4 e 5.2.2: séries PS e PSM, perfis soldados não tabelados, montados pelas cotas.
        // Área de chapas sem raios: A = Σ b·t (exata).
        Assert.True(ConcreteSections.TryParse("PS 400 x 200 x 8 x 12,5", out var ps));
        Assert.Equal(ProfileShape.ParallelFlangeI, ps!.Shape);
        Near((2 * 200 * 12.5 + (400 - 25) * 8) * 1e-6, ps.Properties.Area);
        Assert.Equal(7850, ps.Density);
        Assert.Equal("PS 400 x 200 x 8 x 12,5", ps.Designation);

        Assert.True(ConcreteSections.TryParse("PSM 400 x 200 x 12,5 x 150 x 9,5 x 8", out var psm));
        Assert.Equal(ProfileShape.MonosymmetricI, psm!.Shape);
        Near((200 * 12.5 + 150 * 9.5 + (400 - 12.5 - 9.5) * 8) * 1e-6, psm.Properties.Area);
        Assert.True(psm.Properties.CentroidY > 0.2); // mesa de cima maior
        Assert.False(ConcreteSections.TryParse("PS 400 x 200 x 8", out _));

        // Aparecem como paramétricos no grupo dos soldados, e só nele; o W laminado continua sem.
        var welded = ProfileLibrary.Embedded.Group(Fabrication.Welded).Shapes;
        Assert.NotNull(welded.Single(x => x.Shape == ProfileShape.ParallelFlangeI).Parametric);
        Assert.NotNull(welded.Single(x => x.Shape == ProfileShape.MonosymmetricI).Parametric);
        Assert.Null(ProfileLibrary.Embedded.Group(Fabrication.Rolled).Shapes.Single(x => x.Shape == ProfileShape.ParallelFlangeI).Parametric);
        Assert.Single(ProfileCatalogs.FindAll("PS 400 x 200 x 8 x 12,5"));
    }
}
