using Reacao.Catalogs.Profiles;
using Reacao.Catalogs.Sections;
using static Reacao.Catalogs.Tests.Check;

namespace Reacao.Catalogs.Tests;

/// <summary>
/// Seções compostas contra tabelas publicadas e soluções fechadas.
/// Fontes: AISC, Companion to the Steel Construction Manual, Volume 1: Design Examples, versão 15.1 (2019), Exemplo D.6
/// (p. D-17 a D-19) e Exemplo E.5 (p. E-30 a E-35), com as propriedades da Tabela 1-15 (Double Angles) do Steel
/// Construction Manual, 15ª ed.; J. M. Maia, Dimensionamento da estrutura principal de um galpão utilizando perfis de aço
/// formados a frio, monografia de especialização, UFMG, Tabela 4.1 (p. 8); Gere, Mecânica dos Materiais, cap. 12
/// (eixos paralelos) e cap. 3 (tubos de parede fina, fórmula de Bredt; citada de memória).
/// </summary>
public class CompositeSectionTests
{
    private const double Inch = 0.0254;

    private static CatalogProfile P(string designation) => ProfileCatalogs.FindAll(designation).First();

    [Fact]
    public void Cantoneira_dupla_em_T_AISC_exemplo_D6()
    {
        // 2L4×4×1/2 com 3/8 in de separação: Ag = 7,50 in², rx = 1,21 in, ry = 1,83 in, ȳ = 1,18 in.
        // Base: L 101,60 × 12,70 da ArcelorMittal (raios de laminação diferentes dos americanos: tolerância de 2 %).
        var c = new CompositeSection(P("L 101,60 x 12,70"), CompositeArrangement.DoubleTee, CompositeConnection.BattenPlates,
            new CompositeData { Separation = 9.525 });
        var q = c.Properties;
        Near(7.50 * Inch * Inch, q.Area, 0.02);
        Near(1.21 * Inch, q.Rx, 0.02);
        Near(1.83 * Inch, q.Ry, 0.02);
        Near(1.18 * Inch, q.CentroidY, 0.02); // ȳ medido das costas da aba horizontal
        Near(0, q.Ixy, absolute: 1e-12);
        Near(2 * c.Piece.J, q.J);
        Assert.Equal(c.Profile.Properties.Rmin, c.Piece.Rmin);
        Assert.False(c.IsClosed);
    }

    [Fact]
    public void Cantoneira_dupla_monossimetrica_AISC_exemplo_E5()
    {
        // 2L4×3½×3/8 LLBB com 3/4 in: Ag = 5,36 in², rx = 1,25 in, ry = 1,69 in, r̄o = 2,33 in, H = 0,813.
        // r̄o e H dependem do centro de cisalhamento, no cruzamento das linhas médias das abas.
        const string json = """
        {"catalogo": "AISC", "fabricante": "teste", "fonte": "AISC 15ª ed.", "unidade": "mm",
         "familias": [{"familia": "L", "formato": "L", "cotas": ["a", "b", "t", "r1", "r2"],
                       "perfis": [["L4x3-1/2x3/8", 101.6, 88.9, 9.525, 9.525, 0]]}]}
        """;
        var angle = ProfileCatalog.Load(new MemoryStream(System.Text.Encoding.UTF8.GetBytes(json))).Find("L4x3-1/2x3/8");
        var c = new CompositeSection(angle, CompositeArrangement.DoubleTee, CompositeConnection.BattenPlates, new CompositeData { Separation = 19.05 });
        var q = c.Properties;
        Near(5.36 * Inch * Inch, q.Area, 0.015);
        Near(1.25 * Inch, q.Rx, 0.015);
        Near(1.69 * Inch, q.Ry, 0.015);
        var y0 = q.ShearCenterY!.Value - q.CentroidY;
        Near(0, q.ShearCenterX!.Value - q.CentroidX, absolute: 1e-12);
        var ro2 = y0 * y0 + (q.Ix + q.Iy) / q.Area;
        Near(2.33 * Inch, Math.Sqrt(ro2), 0.015);
        Near(0.813, 1 - y0 * y0 / ro2, 0.015);

        // Aba curta encostada (SLBB): a aba de 3½ in fica na vertical e o rx muda.
        var slbb = new CompositeSection(angle, CompositeArrangement.DoubleTee, CompositeConnection.BattenPlates,
            new CompositeData { Separation = 19.05, SwapLegs = true });
        Near(q.Area, slbb.Properties.Area, 1e-9);
        Assert.True(slbb.Properties.Rx < q.Rx);
    }

    [Fact]
    public void U_enrijecido_em_caixao_com_solda_descontinua_Maia_tabela_4_1()
    {
        // Mesmo Cx 250 × 85 × 25 × 2,25 da Tabela 4.1 (Maia): A, Ix e Iy não dependem da ligação. Com a solda
        // descontínua não há fluxo de cisalhamento contínuo na junta, então a célula não fecha: J e Cw somam as peças.
        var weld = new CompositeData { WeldLength = 50, WeldSpacing = 300, WeldLeg = 3 };
        var c = new CompositeSection(P("Ue 250 x 85 x 25 x 2,25"), CompositeArrangement.DoubleBox, CompositeConnection.IntermittentWeld, weld);
        var q = c.Properties;
        const double cm4 = 1e-8;
        Near(20.48e-4, q.Area, 0.01);
        Near(1947.19 * cm4, q.Ix, 0.01);
        Near(951.94 * cm4, q.Iy, 0.01);
        Near(2 * c.Piece.J, q.J);
        Near(2 * c.Piece.Cw!.Value, q.Cw!.Value);
        Assert.False(c.IsClosed);
        Assert.False(c.ActsTogether);
        Assert.True(new CompositeSection(c.Profile, CompositeArrangement.DoubleBox, CompositeConnection.Welded).ActsTogether);
        Assert.Equal("soldada descontínua", CompositeSection.ConnectionLabel(c.Connection));

        // Dados do cordão: obrigatórios, e o espaçamento centro a centro não fica abaixo do trecho.
        Assert.Throws<ArgumentException>(() => new CompositeSection(c.Profile, CompositeArrangement.DoubleBox, CompositeConnection.IntermittentWeld));
        Assert.Throws<ArgumentException>(() => new CompositeSection(c.Profile, CompositeArrangement.DoubleBox, CompositeConnection.IntermittentWeld,
            weld with { WeldSpacing = 40 }));
        Assert.Throws<ArgumentException>(() => new CompositeSection(c.Profile, CompositeArrangement.DoubleBox, CompositeConnection.IntermittentWeld,
            weld with { Separation = 10 })); // soldado direto: peças encostadas
    }

    [Fact]
    public void Solda_descontinua_oferecida_onde_ha_solda_continua_e_pecas_separadas()
    {
        foreach (var shape in Enum.GetValues<ProfileShape>())
            foreach (var o in CompositeSection.OptionsFor(shape))
            {
                var both = o.Connections.Contains(CompositeConnection.Welded) && o.Connections.Contains(CompositeConnection.Generic);
                Assert.Equal(both, o.Connections.Contains(CompositeConnection.IntermittentWeld));
                Assert.Equal(both, o.Data.Contains(nameof(CompositeData.WeldLeg)));
            }
    }

    [Fact]
    public void U_enrijecido_em_caixao_soldado_Maia_tabela_4_1()
    {
        // Cx 250 × 85 × 25 × 2,25 (dois Ue encostados pelos enrijecedores): A = 20,48 cm², Ix = 1947,19 cm⁴,
        // Iy = 951,94 cm⁴, ry = 6,82 cm, It = 1830,72 cm⁴ (Bredt, aproximado), Cw = 0.
        var c = new CompositeSection(P("Ue 250 x 85 x 25 x 2,25"), CompositeArrangement.DoubleBox, CompositeConnection.Welded);
        var q = c.Properties;
        const double cm4 = 1e-8;
        Near(20.48e-4, q.Area, 0.01);
        Near(1947.19 * cm4, q.Ix, 0.01);
        Near(951.94 * cm4, q.Iy, 0.01);
        Near(0.0682, q.Ry, 0.01);
        Near(1830.72 * cm4, q.J, 0.03); // a monografia desconta os cantos; aqui a linha média tem cantos vivos
        Assert.Equal(0, q.Cw);
        Assert.True(c.IsClosed);
        Near(q.CentroidX, q.ShearCenterX!.Value);

        // Com presilhas ou união genérica as peças continuam abertas: J e Cw são a soma das duas.
        var open = new CompositeSection(c.Profile, CompositeArrangement.DoubleBox, CompositeConnection.Generic).Properties;
        Near(q.Ix, open.Ix, 1e-9);
        Near(2 * c.Piece.J, open.J);
        Near(2 * c.Piece.Cw!.Value, open.Cw!.Value);
        Assert.True(q.J > 1000 * open.J);
    }

    [Fact]
    public void U_em_caixao_com_chapas_continuas_e_costas_com_costas()
    {
        var upn = P("UPN 100");
        var (d, bf, tw) = (upn["d"] / 1000, upn["bf"] / 1000, upn["tw"] / 1000);
        const double g = 0.04, tp = 0.008;
        var c = new CompositeSection(upn, CompositeArrangement.DoubleBox, CompositeConnection.ContinuousPlates,
            new CompositeData { Separation = 40, PlateThickness = 8 }).Properties;
        var u = upn.Properties;
        var width = 2 * bf + g;
        // Eixos paralelos (Gere, cap. 12): dois U e duas chapas.
        Near(2 * u.Area + 2 * width * tp, c.Area, 1e-9);
        Near(2 * u.Ix + 2 * (width * tp * tp * tp / 12 + width * tp * Math.Pow(d / 2 + tp / 2, 2)), c.Ix, 1e-9);
        var am = (width - tw) * (d + tp);
        Near(4 * am * am / (2 * (d + tp) / tw + 2 * (width - tw) / tp), c.J, 0.01); // + abas abertas, pela linha média

        var back = new CompositeSection(upn, CompositeArrangement.DoubleI, CompositeConnection.BattenPlates, new CompositeData { Separation = 10 }).Properties;
        var xc = u.CentroidX + 0.005; // centroide de cada U a partir do meio da chapa de ligação
        Near(2 * (u.Iy + u.Area * xc * xc), back.Iy, 1e-9);
        Near(back.CentroidX, back.ShearCenterX!.Value, 1e-9); // dupla simetria
    }

    [Fact]
    public void I_com_chapas_nas_mesas_e_laterais()
    {
        var w = P("W 310 x 32,7");
        var q = w.Properties;
        double d = w["d"] / 1000, bf = w["bf"] / 1000, tf = w["tf"] / 1000;
        const double b = 0.15, t = 0.0125;

        // Chapas iguais nas duas mesas: dupla simetria; eixos paralelos (Gere, cap. 12).
        var both = new CompositeSection(w, CompositeArrangement.FlangePlates, CompositeConnection.Welded,
            new CompositeData { PlateWidth = 150, PlateThickness = 12.5, BottomPlateWidth = 150, BottomPlateThickness = 12.5 }).Properties;
        Near(q.Area + 2 * b * t, both.Area, 1e-9);
        Near(q.Ix + 2 * (b * t * t * t / 12 + b * t * Math.Pow(d / 2 + t / 2, 2)), both.Ix, 1e-9);
        Near(q.Iy + 2 * t * b * b * b / 12, both.Iy, 1e-9);
        Near(both.CentroidY, both.ShearCenterY!.Value, 1e-9);

        // Só a chapa de cima: perde a dupla simetria e o centro de cisalhamento sobe para a mesa mais rígida.
        var top = new CompositeSection(w, CompositeArrangement.FlangePlates, CompositeConnection.Welded,
            new CompositeData { PlateWidth = 150, PlateThickness = 12.5 }).Properties;
        Assert.True(top.ShearCenterY > top.CentroidY);
        Assert.True(top.Cw < both.Cw);

        // Chapas laterais fecham o caixão: J de Bredt pela linha média.
        var box = new CompositeSection(w, CompositeArrangement.SidePlates, CompositeConnection.Welded, new CompositeData { PlateThickness = 8 });
        var am = (bf + 0.008) * (d - tf);
        Near(4 * am * am / (2 * (d - tf) / 0.008 + 2 * (bf + 0.008) / tf), box.Properties.J, 1e-3); // duas células: alma sem fluxo
        Near(q.Area + 2 * 0.008 * d, box.Properties.Area, 1e-9);
        Assert.True(box.IsClosed);
    }

    [Fact]
    public void I_em_cruz_caixao_e_meio_perfil()
    {
        var w = P("W 310 x 32,7");
        var q = w.Properties;
        double d = w["d"] / 1000, bf = w["bf"] / 1000, tw = w["tw"] / 1000, tf = w["tf"] / 1000;

        // Cruz: a alma do segundo perde o trecho de largura tw que cruza a alma do primeiro.
        var cross = new CompositeSection(w, CompositeArrangement.DoubleCross, CompositeConnection.Welded).Properties;
        Near(2 * q.Area - tw * tw, cross.Area, 1e-6);
        Near(cross.Ix, cross.Iy, 1e-6);
        Near(cross.CentroidX, cross.ShearCenterX!.Value, 1e-9);
        Near(2 * q.Cw!.Value, cross.Cw!.Value, 0.01); // linha média: almas pelo centro, cada I empena como sozinho

        // Caixão de dois I com as mesas encostadas.
        var box = new CompositeSection(w, CompositeArrangement.DoubleBox, CompositeConnection.Welded).Properties;
        Near(2 * (q.Iy + q.Area * bf * bf / 4), box.Iy, 1e-9);
        var am = bf * (d - tf);
        Near(4 * am * am / (2 * (d - tf) / tw + 2 * bf / tf), box.J, 0.01); // + meias mesas abertas
        Assert.Throws<ArgumentException>(() => new CompositeSection(w, CompositeArrangement.DoubleBox, CompositeConnection.Welded, new CompositeData { Separation = 10 }));

        // Meio perfil cortado no meio da altura: metade exata da área, T com o centro de cisalhamento na mesa.
        var tee = new CompositeSection(w, CompositeArrangement.HalfSection, CompositeConnection.None, new CompositeData { CutHeight = w["d"] / 2 });
        var t = tee.Properties;
        Near(q.Area / 2, t.Area, 1e-9);
        Near(t.Height - tf / 2, t.ShearCenterY!.Value, 1e-9);
        Near((bf * Math.Pow(tf, 3) + (d / 2 - tf) * Math.Pow(tw, 3)) / 3, t.J, 1e-12);
        Assert.Same(t, tee.Piece);
    }

    [Fact]
    public void Cantoneiras_em_caixa_vertices_e_quadruplas()
    {
        var l = P("L 30 x 30 x 3,00");
        var p = l.Properties;
        const double a = 0.030;

        // Duas cantoneiras laminadas formando um quadrado de lado b + t: seção fechada de célula b × b pela linha média.
        var lb = P("L 101,60 x 12,70");
        var box = new CompositeSection(lb, CompositeArrangement.DoubleBox, CompositeConnection.Welded);
        double bb = 0.1016, tb = 0.0127;
        Near(2 * lb.Properties.Area, box.Properties.Area, 1e-9);
        Near(bb + tb, box.Properties.Width, 1e-9);
        Near(4 * Math.Pow(bb * bb, 2) / (4 * bb / tb), box.Properties.J, 0.02); // cantos da emenda pela linha média
        // Cantoneira dobrada em caixa: soldada fecha a célula; união genérica soma as peças.
        Assert.True(new CompositeSection(l, CompositeArrangement.DoubleBox, CompositeConnection.Welded).IsClosed);
        Assert.False(new CompositeSection(l, CompositeArrangement.DoubleBox, CompositeConnection.Generic).IsClosed);
        Near(0, box.Properties.Cw!.Value, absolute: 0);

        // Pelos vértices: simétrica em relação ao centro, eixos principais inclinados.
        var star = new CompositeSection(l, CompositeArrangement.DoubleStar, CompositeConnection.Welded, new CompositeData { Separation = 8 }).Properties;
        Assert.NotEqual(0, star.Ixy);
        Assert.NotEqual(0, star.PrincipalAngle);
        Near(star.CentroidX, star.ShearCenterX!.Value, 1e-9);
        Near(star.CentroidY, star.ShearCenterY!.Value, 1e-9);

        // Quádruplas: área quatro vezes, inércia pelos eixos paralelos, dupla simetria.
        var rolled = P("L 101,60 x 12,70");
        var r = rolled.Properties;
        var data = new CompositeData { Separation = 10, SeparationY = 20 };
        foreach (var arrangement in new[] { CompositeArrangement.QuadrupleCross, CompositeArrangement.QuadrupleBox, CompositeArrangement.QuadrupleI })
        {
            var q = new CompositeSection(rolled, arrangement, CompositeConnection.BattenPlates, data).Properties;
            Near(4 * r.Area, q.Area, 1e-9);
            Near(0, q.Ixy, absolute: 1e-12);
            Near(4 * r.J, q.J, 1e-12);
            Near(q.CentroidY, q.ShearCenterY!.Value, 1e-9);
        }
        var cross = new CompositeSection(rolled, CompositeArrangement.QuadrupleCross, CompositeConnection.BattenPlates, data).Properties;
        var dy = r.CentroidY + 0.010; // do eixo x do conjunto ao centroide de cada cantoneira
        Near(4 * (r.Ix + r.Area * dy * dy), cross.Ix, 1e-9);

        var channel = new CompositeSection(l, CompositeArrangement.DoubleChannel, CompositeConnection.Generic, new CompositeData { Separation = 10 }).Properties;
        Near(2 * a + 0.010, channel.Width, 1e-9);
    }

    [Fact]
    public void Tubos_duplos_e_quadruplos_somam_secoes_fechadas()
    {
        var tube = P("Tubo 15 x 15 x 0,95");
        var p = tube.Properties;
        var q = new CompositeSection(tube, CompositeArrangement.Quadruple, CompositeConnection.Generic,
            new CompositeData { Separation = 5, SeparationY = 10 }).Properties;
        Near(4 * p.Area, q.Area, 1e-9);
        Near(4 * (p.Ix + p.Area * Math.Pow(0.0075 + 0.005, 2)), q.Ix, 1e-9);
        Near(4 * p.J, q.J, 1e-12);
    }

    [Fact]
    public void Disposicoes_validas_por_formato()
    {
        static CompositeArrangement[] Of(ProfileShape s) => CompositeSection.OptionsFor(s).Select(o => o.Arrangement).ToArray();

        Assert.Equal([CompositeArrangement.Single, CompositeArrangement.DoubleBox, CompositeArrangement.DoubleCross,
            CompositeArrangement.SidePlates, CompositeArrangement.FlangePlates, CompositeArrangement.HalfSection, CompositeArrangement.CapChannel,
            CompositeArrangement.Haunch, CompositeArrangement.Castellated, CompositeArrangement.Cellular, CompositeArrangement.CompositeSlab],
            Of(ProfileShape.ParallelFlangeI));
        Assert.Equal(Of(ProfileShape.ParallelFlangeI), Of(ProfileShape.MonosymmetricI));
        Assert.Equal([CompositeArrangement.Single, CompositeArrangement.DoubleBox, CompositeArrangement.DoubleI], Of(ProfileShape.ColdFormedLippedChannel));
        Assert.Equal(9, Of(ProfileShape.Angle).Length);
        Assert.Equal([CompositeArrangement.Single, CompositeArrangement.DoubleTee, CompositeArrangement.DoubleChannel, CompositeArrangement.DoubleStar,
            CompositeArrangement.DoubleVertex, CompositeArrangement.DoubleBox], Of(ProfileShape.ColdFormedAngle));
        Assert.Equal([CompositeArrangement.Single, CompositeArrangement.DoubleTeeFlanges, CompositeArrangement.DoubleTeeStems], Of(ProfileShape.Tee));
        Assert.Equal(6, Of(ProfileShape.TimberRectangle).Length);
        Assert.Equal([CompositeArrangement.Single, CompositeArrangement.Double, CompositeArrangement.Quadruple], Of(ProfileShape.CircularTube));
        Assert.Equal([CompositeArrangement.Single], Of(ProfileShape.ConcreteRectangle));
        Assert.Contains(CompositeConnection.ContinuousPlates, CompositeSection.OptionsFor(ProfileShape.TaperedFlangeChannel)[1].Connections);
        Assert.Contains(nameof(CompositeData.BattenSpacing), CompositeSection.OptionsFor(ProfileShape.Angle)[1].Data);

        // Disposição ou ligação fora da lista não monta.
        var w = P("W 310 x 32,7");
        Assert.Throws<ArgumentException>(() => new CompositeSection(w, CompositeArrangement.DoubleTee, CompositeConnection.Welded));
        Assert.Throws<ArgumentException>(() => new CompositeSection(w, CompositeArrangement.DoubleCross, CompositeConnection.BattenPlates));
        Assert.Throws<ArgumentException>(() => new CompositeSection(w, CompositeArrangement.HalfSection, CompositeConnection.None, new CompositeData { CutHeight = 5 }));

        // Simples devolve o próprio perfil, com o contorno montado para o desenho.
        var single = new CompositeSection(w, CompositeArrangement.Single, CompositeConnection.None);
        Assert.Same(w.Properties, single.Properties);
        Assert.Equal("W 310 x 32,7", single.Name);
        Assert.NotNull(new CompositeSection(w, CompositeArrangement.DoubleCross, CompositeConnection.Welded).Properties.Contour);
    }
}
