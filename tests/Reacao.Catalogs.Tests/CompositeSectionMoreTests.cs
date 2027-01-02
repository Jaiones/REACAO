using Reacao.Catalogs.Profiles;
using Reacao.Catalogs.Sections;
using static Reacao.Catalogs.Tests.Check;

namespace Reacao.Catalogs.Tests;

/// <summary>
/// Seções compostas soldadas (linha média única), com peças diferentes, alveolares, mistas, mísulas e de madeira.
/// Fontes: Timoshenko e Gere, Theory of Elastic Stability, 2ª ed., cap. 5 (Cw do I de parede fina, I·h²/4 por mesa);
/// AISC, Companion to the Steel Construction Manual, Vol. 1: Design Examples, v15.1 (2019), Exemplo E.13, p. E-70 a
/// E-71 (dois WT9×20: área, Iy, ry e J); Gere, Mecânica dos Materiais, cap. 12 (eixos paralelos) e cap. 3 (Bredt).
/// Citados de memória, menos o AISC.
/// </summary>
public class CompositeSectionMoreTests
{
    private const double Inch = 0.0254;

    private static CatalogProfile P(string designation) => ProfileCatalogs.FindAll(designation).First();

    private static CatalogProfile Json(string shape, string dims, string row) => ProfileCatalog.Load(new MemoryStream(System.Text.Encoding.UTF8.GetBytes(
        $$"""{"catalogo": "Teste", "fabricante": "teste", "fonte": "teste", "unidade": "mm", "familias": [{"familia": "X", "formato": "{{shape}}", "cotas": {{dims}}, "perfis": [{{row}}]}]}"""))).Families[0].Profiles[0];

    [Fact]
    public void Linha_media_ramificada_confere_com_o_caminho_simples_e_com_Bredt()
    {
        // U formado a frio: a linha média ramificada (uma única chapa) dá o mesmo que o caminho simples.
        var u = new ColdFormedChannelSection(0.15, 0.06, 0.002, 0.002);
        var g = new ThinWalledGraph();
        var line = u.MidLine;
        for (var i = 0; i + 1 < line.Length; i++) g.Add(line[i], line[i + 1], u.T);
        var r = g.Solve();
        var (sc, cw, _) = ThinWalledPath.Solve(line, u.T);
        Near(sc.X, r.ShearCenter.X, 1e-9);
        Near(sc.Y, r.ShearCenter.Y, 1e-9);
        Near(cw, r.Cw, 1e-9);
        Assert.Equal(0, r.Cells);

        // Caixão de uma célula: J = 4·Am²/∮ds/t (Bredt); simétrico, centro de cisalhamento no meio.
        var box = new ThinWalledGraph();
        (double, double)[] c = [(0, 0), (0.2, 0), (0.2, 0.3), (0, 0.3)];
        double[] t = [0.01, 0.006, 0.01, 0.006];
        for (var i = 0; i < 4; i++) box.Add(c[i], c[(i + 1) % 4], t[i]);
        var rb = box.Solve();
        Near(4 * Math.Pow(0.2 * 0.3, 2) / (2 * 0.2 / 0.01 + 2 * 0.3 / 0.006), rb.J, 1e-9);
        Near(0.1, rb.ShearCenter.X, 1e-9);
        Near(0.15, rb.ShearCenter.Y, 1e-9);
        Assert.Equal(1, rb.Cells);

        // Almas diferentes: o centro de cisalhamento vai para o lado da alma mais grossa.
        var skew = new ThinWalledGraph();
        t = [0.01, 0.012, 0.01, 0.004];
        for (var i = 0; i < 4; i++) skew.Add(c[i], c[(i + 1) % 4], t[i]);
        Assert.True(skew.Solve().ShearCenter.X > 0.1);
    }

    [Fact]
    public void U_soldados_costas_com_costas_empenam_como_I()
    {
        // Almas soldadas face a face viram uma alma só: Cw do I de parede fina = tf·(2·bf)³·h0²/24.
        var upn = P("UPN 100");
        double bf = upn["bf"] / 1000, tf = upn["tf"] / 1000, h0 = (upn["d"] - upn["tf"]) / 1000;
        var welded = new CompositeSection(upn, CompositeArrangement.DoubleI, CompositeConnection.Welded).Properties;
        Near(tf * Math.Pow(2 * bf, 3) * h0 * h0 / 24, welded.Cw!.Value, 1e-3);
        var battens = new CompositeSection(upn, CompositeArrangement.DoubleI, CompositeConnection.BattenPlates).Properties;
        Assert.True(welded.Cw > 3 * battens.Cw);
        // J: as duas almas trabalham como uma de espessura 2·tw.
        Assert.True(welded.J > battens.J);
    }

    [Fact]
    public void I_com_chapa_numa_mesa_vira_I_monossimetrico()
    {
        var w = P("W 310 x 32,7");
        double d = w["d"] / 1000, bf = w["bf"] / 1000, tf = w["tf"] / 1000;
        const double bs = 0.15, ts = 0.0125;
        var q = new CompositeSection(w, CompositeArrangement.FlangePlates, CompositeConnection.Welded,
            new CompositeData { PlateWidth = 150, PlateThickness = 12.5 }).Properties;
        // Mesa e chapa na mesma linha média: grupos de inércia em torno da alma e Cw = h0²·I1·I2/(I1 + I2).
        double i1 = tf * bf * bf * bf / 12 + ts * bs * bs * bs / 12, i2 = tf * bf * bf * bf / 12, h0 = d - tf;
        Near(h0 * h0 * i1 * i2 / (i1 + i2), q.Cw!.Value, 1e-6);
        // Centro de cisalhamento a h0·I2/(I1 + I2) da mesa de cima, medido para baixo.
        var top = q.Height - ts - tf / 2;
        Near(top - h0 * i2 / (i1 + i2), q.ShearCenterY!.Value, 1e-6);
    }

    [Fact]
    public void U_de_capa_sobre_a_mesa()
    {
        var w = P("W 310 x 32,7");
        var u = P("UPN 140");
        var q = new CompositeSection(w, CompositeArrangement.CapChannel, CompositeConnection.Welded, second: u).Properties;
        var (pw, pu) = (w.Properties, u.Properties);
        double d = w["d"] / 1000, twc = u["tw"] / 1000;
        // Eixos paralelos: o U deitado entra com o Iy dele; o centroide fica CentroidX abaixo das costas da alma.
        var yu = d / 2 + twc - pu.CentroidX;
        var yc = pu.Area * yu / (pw.Area + pu.Area);
        Near(pw.Area + pu.Area, q.Area, 1e-9);
        Near(pw.Ix + pw.Area * yc * yc + pu.Iy + pu.Area * (yu - yc) * (yu - yc), q.Ix, 1e-9);
        Assert.True(q.ShearCenterY > q.CentroidY); // sobe para a mesa reforçada
        Assert.Throws<ArgumentException>(() => new CompositeSection(w, CompositeArrangement.CapChannel, CompositeConnection.Welded));
        Assert.Throws<ArgumentException>(() => new CompositeSection(w, CompositeArrangement.CapChannel, CompositeConnection.Welded, second: P("UPN 100")));
    }

    [Fact]
    public void Misula_alveolares_e_laje()
    {
        var w = P("W 310 x 32,7");
        var p = w.Properties;
        double d = w["d"] / 1000, tw = w["tw"] / 1000;

        // Mísula com metade da altura: o T de baixo do perfil soma metade da área.
        var haunch = new CompositeSection(w, CompositeArrangement.Haunch, CompositeConnection.Welded, new CompositeData { HaunchDepth = w["d"] / 2 }).Properties;
        Near(1.5 * p.Area, haunch.Area, 1e-9);
        Near(1.5 * d, haunch.Height, 1e-9);

        // Castelada: altura final d + ho/2; no furo sai uma faixa de alma de altura ho/2.
        const double ho = 0.2;
        var cast = new CompositeSection(w, CompositeArrangement.Castellated, CompositeConnection.None, new CompositeData { OpeningHeight = 200 });
        Near(d + ho / 2, cast.Properties.Height, 1e-9);
        Near(p.Area - tw * ho / 2, cast.Properties.Area, 1e-9);
        Near(cast.Properties.Area + tw * ho, cast.Gross.Area, 1e-9);
        Assert.True(cast.Gross.Ix > cast.Properties.Ix);
        Assert.True(cast.Properties.Ix > p.Ix);
        // Passo e trecho reto só descrevem as aberturas: as propriedades no furo não mudam.
        Near(cast.Properties.Ix, new CompositeSection(w, CompositeArrangement.Castellated, CompositeConnection.None,
            new CompositeData { OpeningHeight = 200, OpeningPitch = 346, OpeningTopLength = 115 }).Properties.Ix, 1e-12);
        Assert.Throws<ArgumentException>(() => new CompositeSection(w, CompositeArrangement.Cellular, CompositeConnection.None,
            new CompositeData { OpeningHeight = 250, FinalDepth = 450, OpeningPitch = 250 }));
        var options = CompositeSection.OptionsFor(ProfileShape.ParallelFlangeI);
        Assert.Contains(nameof(CompositeData.OpeningTopLength), options.Single(o => o.Arrangement == CompositeArrangement.Castellated).Data);
        Assert.Contains(nameof(CompositeData.OpeningPitch), options.Single(o => o.Arrangement == CompositeArrangement.Cellular).Data);

        // Celular com altura final dada.
        var cell = new CompositeSection(w, CompositeArrangement.Cellular, CompositeConnection.None, new CompositeData { OpeningHeight = 250, FinalDepth = 450 });
        Near(0.45, cell.Properties.Height, 1e-9);
        Assert.Throws<ArgumentException>(() => new CompositeSection(w, CompositeArrangement.Cellular, CompositeConnection.None,
            new CompositeData { OpeningHeight = 440, FinalDepth = 450 }));

        // Laje homogeneizada: b/n × tc acima das nervuras.
        const double b = 1.5, tc = 0.1, hr = 0.075, n = 8;
        var slab = new CompositeSection(w, CompositeArrangement.CompositeSlab, CompositeConnection.ShearConnectors,
            new CompositeData { SlabWidth = 1500, SlabThickness = 100, RibHeight = 75, ModularRatio = 8 }).Properties;
        var ac = b / n * tc;
        var ys = d / 2 + hr + tc / 2;
        var yc = ac * ys / (p.Area + ac);
        Near(p.Area + ac, slab.Area, 1e-9);
        Near(p.Ix + p.Area * yc * yc + b / n * Math.Pow(tc, 3) / 12 + ac * Math.Pow(ys - yc, 2), slab.Ix, 1e-9);
    }

    [Fact]
    public void Dois_WT_pelas_mesas_AISC_exemplo_E13()
    {
        // Dois WT9×20: A = 11,8 in², Iy = 19,1 in⁴, ry = 1,27 in e J = 0,808 in⁴ (soma), que não dependem do
        // afastamento. O Ix do exemplo não serve aqui (a montagem do exemplo é outra): vai pelos eixos paralelos.
        // Peça de cantos vivos, sem as concordâncias: tolerância de 3 %.
        var wt = Json("T", """["d", "bf", "tw", "tf"]""", """["WT9x20", 227.33, 152.91, 8.001, 13.335]""");
        var q = new CompositeSection(wt, CompositeArrangement.DoubleTeeFlanges, CompositeConnection.BattenPlates,
            new CompositeData { Separation = 50.8 }).Properties;
        Near(11.8 * Math.Pow(Inch, 2), q.Area, 0.03);
        var t = wt.Properties;
        var y = 0.0254 + (t.Height - t.CentroidY); // da linha entre as mesas ao centroide de cada T
        Near(2 * (t.Ix + t.Area * y * y), q.Ix, 1e-9);
        Near(19.1 * Math.Pow(Inch, 4), q.Iy, 0.03);
        Near(1.27 * Inch, q.Ry, 0.03);
        Near(2 * wt.Properties.J, q.J, 1e-9);
        Near(q.CentroidY, q.ShearCenterY!.Value, 1e-9);

        var stems = new CompositeSection(wt, CompositeArrangement.DoubleTeeStems, CompositeConnection.Welded).Properties;
        Near(2 * wt.Properties.Area, stems.Area, 1e-9);
        Near(stems.CentroidY, stems.ShearCenterY!.Value, 1e-6);
    }

    [Fact]
    public void Perfis_diferentes_e_I_monossimetrico()
    {
        var u100 = P("UPN 100");
        var u120 = P("UPN 120");
        var q = new CompositeSection(u100, CompositeArrangement.DoubleI, CompositeConnection.Generic, new CompositeData { Separation = 10 }, u120).Properties;
        Near(u100.Properties.Area + u120.Properties.Area, q.Area, 1e-9);
        Near(u100.Properties.Ix + u120.Properties.Ix, q.Ix, 0.02); // centroides em alturas diferentes: só aproxima
        Assert.NotEqual(q.CentroidX, q.ShearCenterX!.Value);
        Assert.Throws<ArgumentException>(() => new CompositeSection(u100, CompositeArrangement.DoubleBox, CompositeConnection.Welded, second: u120));
        Assert.Throws<ArgumentException>(() => new CompositeSection(u100, CompositeArrangement.DoubleI, CompositeConnection.Generic, second: P("W 310 x 32,7")));

        // I monossimétrico: caixão soldado de dois VSM e chapas nas mesas.
        var vsm = P("VSM 150 x 16");
        var box = new CompositeSection(vsm, CompositeArrangement.DoubleBox, CompositeConnection.Generic);
        Near(2 * vsm.Properties.Area, box.Properties.Area, 1e-9);
        Near(vsm.Properties.ShearCenterY!.Value, box.Properties.ShearCenterY!.Value, 1e-9);
        var plated = new CompositeSection(vsm, CompositeArrangement.FlangePlates, CompositeConnection.Welded,
            new CompositeData { PlateWidth = 100, PlateThickness = 8 }).Properties;
        Assert.True(plated.Cw > vsm.Properties.Cw);
    }

    [Fact]
    public void Cantoneiras_pelos_vertices_tem_eixos_a_45_graus()
    {
        var l = P("L 101,60 x 12,70");
        var q = new CompositeSection(l, CompositeArrangement.DoubleVertex, CompositeConnection.BattenPlates, new CompositeData { Separation = 10 }).Properties;
        Near(q.Ix, q.Iy, 1e-9);
        Near(Math.PI / 4, Math.Abs(q.PrincipalAngle), 1e-9);
        Near(q.CentroidX, q.ShearCenterX!.Value, 1e-9);
    }

    [Fact]
    public void Madeira_pecas_compostas()
    {
        var web = ProfileCatalogs.FindAll("Mad 6x16").Single();
        var board = ProfileCatalogs.FindAll("Mad 30x4").Single();
        Assert.Equal(ProfileShape.TimberRectangle, web.Shape);
        Near(600 * 0.06 * 0.16, web.MassPerMeter, 1e-9);
        Assert.Contains(ProfileLibrary.Embedded.Group(Fabrication.Timber).Shapes, s => s.Shape == ProfileShape.TimberRectangle);

        // I colado: alma 6 × 16 e mesas 30 × 4 cm.
        var i = new CompositeSection(web, CompositeArrangement.TimberI, CompositeConnection.Glued, second: board).Properties;
        Near(0.06 * 0.16 + 2 * 0.3 * 0.04, i.Area, 1e-9);
        Near(0.06 * Math.Pow(0.16, 3) / 12 + 2 * (0.3 * Math.Pow(0.04, 3) / 12 + 0.3 * 0.04 * 0.1 * 0.1), i.Ix, 1e-9);

        // Caixão colado é célula fechada; pregado soma as peças.
        var glued = new CompositeSection(web, CompositeArrangement.TimberBox, CompositeConnection.Glued, second: board);
        var nailed = new CompositeSection(web, CompositeArrangement.TimberBox, CompositeConnection.Generic, second: board);
        Assert.True(glued.IsClosed);
        Assert.True(glued.Properties.J > 5 * nailed.Properties.J);

        // Tripla com espaçadores de 5 cm: eixos paralelos.
        var t = new CompositeSection(web, CompositeArrangement.Triple, CompositeConnection.Generic, new CompositeData { Separation = 50 }).Properties;
        var ip = 0.16 * Math.Pow(0.06, 3) / 12;
        Near(3 * ip + 2 * 0.06 * 0.16 * Math.Pow(0.06 + 0.05, 2), t.Iy, 1e-9);
        Near(3 * web.Properties.J, t.J, 1e-9);

        // Dupla colada encostada: um retângulo só na torção.
        var two = new CompositeSection(web, CompositeArrangement.Double, CompositeConnection.Glued).Properties;
        Near(RectangleSection.TorsionConstant(0.12, 0.16), two.J, 1e-9);
    }
}
