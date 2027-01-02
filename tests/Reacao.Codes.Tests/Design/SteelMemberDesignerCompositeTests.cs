using Reacao.Catalogs;
using Reacao.Catalogs.Materials;
using Reacao.Catalogs.Profiles;
using Reacao.Codes.Design;
using Reacao.Codes.Methods;
using Reacao.Codes.Nbr;
using Reacao.Core.Model;
using CodeSteel = Reacao.Codes.Nbr.SteelGrade;
using CompositeConnection = Reacao.Catalogs.Profiles.CompositeConnection;

namespace Reacao.Codes.Tests.Design;

/// <summary>
/// Compostas laminadas na fachada (NBR 8800:2024): dois U em I (5.3.6 com K_i = 0,75 quando há presilhas; D.2.1 soldados,
/// soma dos dois U sem solda contínua), caixão soldado de dois U e I com chapas laterais (D.2.7, caixão soldado) e I com
/// platabandas (D.2.2, I monossimétrico). A fachada monta a seção e chama as funções da norma, que têm testes próprios.
/// Viga de 4 m com M = 20 kN·m no meio e V = 10 kN nas pontas.
/// </summary>
public class SteelMemberDesignerCompositeTests
{
    private static readonly CodeSteel A572 = new(345e3, 450e3, 200e6, 77e6);

    private static readonly SectionForces[] Span = [new(0, 0, 0, 10, 0, 0, 0), new(2, 0, 0, 0, 0, 20, 0), new(4, 0, 0, -10, 0, 0, 0)];

    private static (ProfileCatalog Catalog, CatalogProfile Profile) Find(string designation) => ProfileCatalogs.All
        .SelectMany(c => c.Profiles.Select(p => (Catalog: c, Profile: p))).First(t => t.Profile.Designation == designation);

    private sealed class Forces(SectionForces[] stations) : IDesignForces
    {
        public IReadOnlyList<DesignCombination> Combinations { get; } = [new("ELU", true)];

        public IReadOnlyList<SectionForces> Stations(int memberId, string combination) => stations;
    }

    /// <summary>Seção do núcleo como o editor grava a composta (CompositeReferences.ToSection), com os dados em mm.</summary>
    private static Section Composite(string designation, CompositeArrangement arrangement, CompositeConnection connection, CompositeData data, Dictionary<string, double> mm)
    {
        var (catalog, profile) = Find(designation);
        return new CompositeSection(profile, arrangement, connection, data).ToCoreSection() with
        {
            Profile = new CatalogReference(catalog.Name, profile.Designation) { Arrangement = arrangement.ToString(), Connection = connection.ToString(), Data = mm },
        };
    }

    private static MemberCheckResult Check(Section section, SectionForces[]? stations = null)
    {
        var model = new StructuralModel();
        var a = model.AddNode(1, 0, 0, 0);
        var b = model.AddNode(2, 4, 0, 0);
        var design = new MemberDesign { LateralBuckling = new() { Top = new() { UnbracedLength = 4 }, Bottom = new() { UnbracedLength = 4 } } };
        model.AddMember(new Member(1, a, b, section, SteelGrades.A572Grade50.ToCoreMaterial()) { Design = design });
        var r = Assert.Single(new SteelMemberDesigner().Check(model, new Forces(stations ?? Span)));
        Assert.Equal(SteelDesignCode.Nbr8800, r.Code);
        return r;
    }

    private static double Flexure(MemberCheckResult r) => r.Checks.Single(c => c.Id == "nbr8800.flexao.x").Utilization;

    [Fact]
    public void Dois_U_em_I_soldados_e_com_presilhas()
    {
        var (_, profile) = Find("U 152 x 12,2");
        var u = (Reacao.Catalogs.Sections.TaperedChannelSection)profile.Section;
        var q = profile.Properties;
        var welded = Composite("U 152 x 12,2", CompositeArrangement.DoubleI, CompositeConnection.Welded, new CompositeData(), []);
        var h = u.D - 2 * u.Tf - 2 * u.RootRadius;
        var both = new Reacao.Codes.Nbr.ISection(u.D, 2 * u.Bf, u.Tf, 2 * u.Tw, h, welded.Area, 2 * q.Ix, welded.InertiaZ, 2 * q.J, 2 * q.Wx, 2 * q.Zx);

        Assert.Equal(20 / Nbr8800Flexure.Resistance(both, A572, 4).Resistance, Flexure(Check(welded)), 9);

        // Presilhas a cada 500 mm: flexão pela soma dos dois U e compressão de barra composta (5.3.6).
        var battens = Composite("U 152 x 12,2", CompositeArrangement.DoubleI, CompositeConnection.BattenPlates,
            new CompositeData { Separation = 10, BattenWidth = 100, BattenHeight = 120, BattenThickness = 8, BattenSpacing = 500 },
            new() { ["Separation"] = 10, ["BattenSpacing"] = 500 });
        var one = new Reacao.Codes.Nbr.ISection(u.D, u.Bf, u.Tf, u.Tw, h, q.Area, q.Ix, q.Iy, q.J, q.Wx, q.Zx, Channel: true);
        Assert.Equal(20 / (2 * Nbr8800Flexure.Resistance(one, A572, 4).Resistance), Flexure(Check(battens)), 9);
        var strut = Check(battens, [new(0, -100, 0, 0, 0, 0, 0), new(4, -100, 0, 0, 0, 0, 0)]);
        Assert.Contains(strut.Checks.Single(c => c.Id == "nbr8800.compressao").Trail.All(), t => t.Norm?.Item?.StartsWith("5.3.6", StringComparison.Ordinal) == true);
    }

    [Fact]
    public void Caixao_de_dois_U_e_I_com_chapas_laterais()
    {
        var (_, uProfile) = Find("U 152 x 12,2");
        var u = (Reacao.Catalogs.Sections.TaperedChannelSection)uProfile.Section;
        var box = Composite("U 152 x 12,2", CompositeArrangement.DoubleBox, CompositeConnection.Welded, new CompositeData(), []);
        Assert.Equal(20 / Nbr8800FlexureShapes.Box(new BoxSection(2 * u.Bf, u.D, u.Tf, u.Tw, false), A572, 4).Resistance, Flexure(Check(box)), 9);

        var (_, w) = Find("W 460 x 52,0");
        var i = (Reacao.Catalogs.Sections.ISection)w.Section;
        var side = Composite("W 460 x 52,0", CompositeArrangement.SidePlates, CompositeConnection.Welded,
            new CompositeData { PlateThickness = 10 }, new() { ["PlateThickness"] = 10 });
        Assert.Equal(20 / Nbr8800FlexureShapes.Box(new BoxSection(i.Bf + 0.02, i.D, i.Tf, 0.01, false), A572, 4).Resistance, Flexure(Check(side)), 9);
    }

    [Fact]
    public void I_com_platabanda_so_em_cima_muda_com_o_sentido_do_momento()
    {
        var (_, w) = Find("W 460 x 52,0");
        var i = (Reacao.Catalogs.Sections.ISection)w.Section;
        var plated = Composite("W 460 x 52,0", CompositeArrangement.FlangePlates, CompositeConnection.Welded,
            new CompositeData { PlateWidth = 200, PlateThickness = 12 }, new() { ["PlateWidth"] = 200, ["PlateThickness"] = 12 });
        var bTop = (i.Bf * i.Tf + 0.2 * 0.012) / (i.Tf + 0.012);
        var sagging = new MonoISection(i.D + 0.012, bTop, i.Tf + 0.012, i.Bf, i.Tf, i.Tw);
        var hogging = new MonoISection(i.D + 0.012, i.Bf, i.Tf, bTop, i.Tf + 0.012, i.Tw);

        Assert.Equal(20 / Nbr8800FlexureShapes.MonoSymmetricI(sagging, A572, 4).Resistance, Flexure(Check(plated)), 9);
        var negative = Check(plated, [new(0, 0, 0, 10, 0, 0, 0), new(2, 0, 0, 0, 0, -20, 0), new(4, 0, 0, -10, 0, 0, 0)]);
        Assert.Equal(20 / Nbr8800FlexureShapes.MonoSymmetricI(hogging, A572, 4).Resistance, Flexure(negative), 9);
        var strut = Check(plated, [new(0, -100, 0, 0, 0, 0, 0), new(4, -100, 0, 0, 0, 0, 0)]);
        Assert.Contains(strut.Checks.Single(c => c.Id == "nbr8800.compressao").Trail.All(), t => t.Norm?.Item == "5.3.5.2");
    }

    /// <summary>
    /// Caixão de dois U 152 × 12,2 e caixão do W 460 × 52,0 com chapas laterais de 10 mm, por filete: meia V·Q/I da peça presa
    /// (resistência dos materiais; no caixão de 2U, V perpendicular à junta e Q = A·d de um U) mais o fluxo da torção T/(2·A_m)
    /// (Bredt), A_m pela linha média.
    /// </summary>
    [Fact]
    public void Solda_do_caixao_leva_a_cortante_e_o_fluxo_da_torcao()
    {
        static SectionForces[] At(double vy, double vz, double t) => [new(0, 0, vy, vz, t, 0, 0), new(4, 0, vy, vz, t, 0, 0)];
        static Reacao.Codes.Trail.CalcStep Seam(MemberCheckResult r) => r.Checks.Single(c => c.Id == "nbr8800.composta.soldacontinua").Trail;

        var (_, channel) = Find("U 152 x 12,2");
        var u = (Reacao.Catalogs.Sections.TaperedChannelSection)channel.Section;
        var box = Composite("U 152 x 12,2", CompositeArrangement.DoubleBox, CompositeConnection.Welded, new CompositeData(), []);
        var d = u.Bf - channel.Properties.CentroidX;
        Assert.Equal(2 * (channel.Properties.Iy + channel.Properties.Area * d * d), box.InertiaZ, 1e-3 * box.InertiaZ);
        var shear = 50 * channel.Properties.Area * d / box.InertiaZ / 2;
        var twist = 5 / (2 * (2 * u.Bf - u.Tw) * (u.D - u.Tf));
        Assert.Equal(shear, Seam(Check(box, At(50, 0, 0))).Value, 1e-3 * shear);
        Assert.Equal(shear + twist, Seam(Check(box, At(50, 0, 5))).Value, 0.01 * (shear + twist));
        Assert.Equal(twist, Seam(Check(box, At(0, 80, 5))).Value, 0.01 * twist);
        Assert.DoesNotContain(Check(box, At(0, 80, 0)).Checks, c => c.Id == "nbr8800.composta.soldacontinua");

        var (_, w) = Find("W 460 x 52,0");
        var i = (Reacao.Catalogs.Sections.ISection)w.Section;
        var side = Composite("W 460 x 52,0", CompositeArrangement.SidePlates, CompositeConnection.Welded,
            new CompositeData { PlateThickness = 10 }, new() { ["PlateThickness"] = 10 });
        var flow = 80 * i.Bf * i.Tf * (i.D - i.Tf) / 2 / side.InertiaY / 2 + 5 / (2 * (i.Bf + 0.01) * (i.D - i.Tf));
        Assert.Equal(flow, Seam(Check(side, At(0, 80, 5))).Value, 0.01 * flow);
    }

    /// <summary>
    /// Solda contínua da platabanda de cima (200 x 12 mm sobre o W 460 x 52,0) e do U de capa: q = V·Q/I da resistência dos
    /// materiais, metade em cada filete, contra 0,6·0,707·w·f_w/1,35 (NBR 8800:2024, Tabela 9). Com V pequeno fica a perna mínima
    /// da Tabela 11 (5 mm para 10,8 mm de mesa); com V = 1500 kN a perna cresce.
    /// </summary>
    [Fact]
    public void Solda_continua_leva_o_fluxo_de_cisalhamento_da_peca_presa()
    {
        var (catalog, w) = Find("W 460 x 52,0");
        var i = (Reacao.Catalogs.Sections.ISection)w.Section;
        var plated = Composite("W 460 x 52,0", CompositeArrangement.FlangePlates, CompositeConnection.Welded,
            new CompositeData { PlateWidth = 200, PlateThickness = 12 }, new() { ["PlateWidth"] = 200, ["PlateThickness"] = 12 });
        static SectionForces[] At(double v) => [new(0, 0, 0, v, 0, 0, 0), new(2, 0, 0, 0, 0, 2 * v, 0), new(4, 0, 0, -v, 0, 0, 0)];
        static MemberCheck Seam(MemberCheckResult r) => r.Checks.Single(c => c.Id == "nbr8800.composta.soldacontinua");
        var arm = (i.D + 0.012) / 2;
        var q = 0.0024 * arm * w.Properties.Area / (w.Properties.Area + 0.0024);
        double Half(double v) => v * q / plated.InertiaY / 2;
        static double Fillet(double leg) => 0.6 * Math.Sqrt(0.5) * leg * 485e3 / 1.35;

        var light = Check(plated, At(10));
        Assert.Equal(Half(10) / Fillet(0.005), Seam(light).Utilization, 9);
        Assert.Contains(light.Notes, n => n.Id == "COMPOSTA_SOLDA_CONTINUA" && n.Message.Contains("filete de 5 mm") && !PendingChecks.IsPending(n));

        var leg = Math.Ceiling(Half(1500) / Fillet(0.001)) / 1000;
        Assert.InRange(leg, 0.006, i.Tf - 0.0015);
        var heavy = Seam(Check(plated, At(1500)));
        Assert.Equal(leg, heavy.Trail.Symbols.Single(x => x.Name == "w").Value, 9);
        Assert.Equal(Half(1500) / Fillet(leg), heavy.Utilization, 9);

        var (_, u) = Find("U 254 x 22,8");
        var capped = new CompositeSection(w, CompositeArrangement.CapChannel, CompositeConnection.Welded, new CompositeData(), u).ToCoreSection() with
        {
            Profile = new CatalogReference(catalog.Name, w.Designation) { Arrangement = "CapChannel", Connection = "Welded", Data = new Dictionary<string, double>(), Second = u.Designation },
        };
        double ai = w.Properties.Area, au = u.Properties.Area, y = i.D / 2 + u["tw"] * 1e-3 - u.Properties.CentroidX;
        // Conferência do centro do U: a inércia da composta pelos eixos paralelos com o mesmo y é a da seção.
        Assert.Equal(w.Properties.Ix + u.Properties.Iy + y * y * ai * au / (ai + au), capped.InertiaY, 1e-3 * capped.InertiaY);
        Assert.Equal(100 * au * y * ai / (ai + au) / capped.InertiaY / 2, Seam(Check(capped, At(100))).Trail.Value, 6);

        var boxed = Composite("W 460 x 52,0", CompositeArrangement.SidePlates, CompositeConnection.Welded, new CompositeData { PlateThickness = 10 }, new() { ["PlateThickness"] = 10 });
        Assert.Equal(100 * i.Bf * i.Tf * (i.D - i.Tf) / 2 / boxed.InertiaY / 2, Seam(Check(boxed, At(100))).Trail.Value, 6);
    }

    /// <summary>
    /// I com U de capa (viga de rolamento; Fisher, AISC Design Guide 7, 2ª ed., 2004, viga com U sobre a mesa
    /// superior como I monossimétrico): em M_y, a mesa superior equivalente de espessura t_f + t_w,U conserva a área da
    /// mesa mais o U, como nas platabandas, e vale a Tabela D.1 (D.2.8). Em M_z resistem o I e o U no eixo forte dele,
    /// contas à mão com Z = Z_y,I + Z_x,U e W = (I_y,I + I_x,U)/(d_U/2).
    /// </summary>
    [Fact]
    public void I_com_U_de_capa_verifica_como_monossimetrico_e_soma_o_U_em_Mz()
    {
        var (_, w) = Find("W 460 x 52,0");
        var (_, u) = Find("U 254 x 22,8");
        var i = (Reacao.Catalogs.Sections.ISection)w.Section;
        var (dc, bc, twc, tfc) = (u["d"] * 1e-3, u["bf"] * 1e-3, u["tw"] * 1e-3, u["tf"] * 1e-3);
        var (catalog, _) = Find("W 460 x 52,0");
        var capped = new CompositeSection(w, CompositeArrangement.CapChannel, CompositeConnection.Welded, new CompositeData(), u).ToCoreSection() with
        {
            Profile = new CatalogReference(catalog.Name, w.Designation) { Arrangement = "CapChannel", Connection = "Welded", Data = new Dictionary<string, double>(), Second = u.Designation },
        };

        var bTop = (i.Bf * i.Tf + u.Properties.Area) / (i.Tf + twc);
        var sagging = new MonoISection(i.D + twc, bTop, i.Tf + twc, i.Bf, i.Tf, i.Tw);
        Assert.Equal(20 / Nbr8800FlexureShapes.MonoSymmetricI(sagging, A572, 4).Resistance, Flexure(Check(capped)), 9);

        // M_z = 10 kN·m da força transversal da ponte.
        var lateral = Check(capped, [new(0, 0, 0, 0, 0, 0, 0), new(2, 0, 0, 0, 0, 0, 10), new(4, 0, 0, 0, 0, 0, 0)]);
        var q = w.Properties;
        var z = i.Tf * i.Bf * i.Bf / 2 + (i.D - 2 * i.Tf) * i.Tw * i.Tw / 4 + u.Properties.Zx;
        var wz = (q.Iy + u.Properties.Ix) / (dc / 2);
        var expected = Math.Min(z, 1.5 * wz) * 345e3 / 1.10; // mesas compactas: M_pl, limitado a 1,5·W·f_y
        Assert.True(i.Bf / (2 * i.Tf) < 0.38 * Math.Sqrt(200e6 / 345e3) && bc / tfc < 0.38 * Math.Sqrt(200e6 / 345e3));
        Assert.Equal(10 / expected, lateral.Checks.Single(c => c.Id == "nbr8800.flexao.y").Utilization, 9);

        // Sem o U, a capa não existe: o I sozinho tem bem menos em M_z.
        var one = new Reacao.Codes.Nbr.ISection(i.D, i.Bf, i.Tf, i.Tw, i.D - 2 * i.Tf - 2 * i.R, q.Area, q.Ix, q.Iy, q.J, q.Wx, q.Zx);
        Assert.True(Nbr8800FlexureShapes.MinorAxis(one, A572).Resistance < expected / 3);
    }

    [Fact]
    public void Dois_I_em_caixao_somam_os_dois_e_cruz_usa_o_I_no_plano()
    {
        var (_, w) = Find("W 460 x 52,0");
        var i = (Reacao.Catalogs.Sections.ISection)w.Section;
        var q = w.Properties;
        var one = new Reacao.Codes.Nbr.ISection(i.D, i.Bf, i.Tf, i.Tw, i.D - 2 * i.Tf - 2 * i.R, q.Area, q.Ix, q.Iy, q.J, q.Wx, q.Zx);

        // Caixão de dois I soldados: cada I com metade do momento e a própria FLT (D.2.1), a favor da segurança.
        var box = Composite("W 460 x 52,0", CompositeArrangement.DoubleBox, CompositeConnection.Welded, new CompositeData(), []);
        Assert.Equal(20 / (2 * Nbr8800Flexure.Resistance(one, A572, 4).Resistance), Flexure(Check(box)), 9);

        // Cruz: no eixo x resiste o I em pé; o girado fica de fora. Compressão pela seção inteira.
        var cross = Composite("W 460 x 52,0", CompositeArrangement.DoubleCross, CompositeConnection.Welded, new CompositeData(), []);
        Assert.Equal(20 / Nbr8800Flexure.Resistance(one, A572, 4).Resistance, Flexure(Check(cross)), 9);
        var strut = Check(cross, [new(0, -100, 0, 0, 0, 0, 0), new(4, -100, 0, 0, 0, 0, 0)]);
        Assert.Single(strut.Checks, c => c.Id == "nbr8800.compressao");
    }

    /// <summary>
    /// Dois I afastados com presilhas: coluna com enlace (NBR 8800:2024, 5.3.6.4), com a flambagem no eixo das presilhas
    /// pelo modelo de cisalhamento de Timoshenko e Gere (Theory of Elastic Stability, 2. ed., 1961, seção 2.18):
    /// N_e = N_e0/(1 + N_e0·γ1), γ1 = a²/(24·E·I1) + a·b/(12·E·I_b). Conta à mão com W 200 x 46,1 (Q = 1) e presilhas
    /// esbeltas, para o eixo das presilhas governar; χ por 5.3.3. Sem altura ou espessura das presilhas, fica não verificada.
    /// </summary>
    [Fact]
    public void Dois_I_afastados_com_presilhas_pela_rigidez_das_presilhas()
    {
        const double gap = 0.2, a = 1.0, tb = 0.003, hb = 0.05, E = 200e6, L = 4;
        var (_, w) = Find("W 200 x 46,1");
        var i = (Reacao.Catalogs.Sections.ISection)w.Section;
        var q = w.Properties;
        var mm = new Dictionary<string, double> { ["Separation"] = gap * 1e3, ["BattenSpacing"] = a * 1e3, ["BattenHeight"] = hb * 1e3, ["BattenThickness"] = tb * 1e3, ["BattenWidth"] = 500 };
        var apart = Composite("W 200 x 46,1", CompositeArrangement.DoubleBox, CompositeConnection.BattenPlates,
            new CompositeData { Separation = gap * 1e3, BattenSpacing = a * 1e3, BattenHeight = hb * 1e3, BattenThickness = tb * 1e3, BattenWidth = 500 }, mm);
        var r = Check(apart, [new(0, -100, 0, 0, 0, 0, 0), new(4, -100, 0, 0, 0, 0, 0)]);

        var b = i.Bf + gap;
        var izComposite = 2 * (q.Iy + q.Area * b * b / 4);
        Assert.Equal(1.0, apart.InertiaZ / izComposite, 3); // a seção gravada é a dos eixos paralelos
        var ne0 = Math.PI * Math.PI * E * apart.InertiaZ / (L * L);
        var gamma = a * a / (24 * E * q.Iy) + a * b / (12 * E * (2 * tb * hb * hb * hb / 12));
        var battened = ne0 / (1 + ne0 * gamma);
        var nex = Math.PI * Math.PI * E * apart.InertiaY / (L * L);
        Assert.True(battened < nex);
        var lambda0 = Math.Sqrt(apart.Area * 345e3 / battened);
        var chi = lambda0 <= 1.5 ? Math.Pow(0.658, lambda0 * lambda0) : 0.877 / (lambda0 * lambda0);
        Assert.Equal(100 / (chi * apart.Area * 345e3 / 1.10), r.Checks.Single(c => c.Id == "nbr8800.compressao").Utilization, 6);

        // Presilhas (EN 1993-1-1:2005, 6.4.1 e 6.4.3): V = V_Sd + π/L·N·(L/500)/(1 − N/N_e), T = V·a/(2·h_0) e T·h_0/2 em cada uma.
        double Moment(double v) => (v + Math.PI * 100 / 500 / (1 - 100 / battened)) * a / 4;
        Assert.Equal(Moment(0) / (345e3 * tb * hb * hb / 6 / 1.10), r.Checks.Single(c => c.Id == "nbr8800.composta.presilhas").Utilization, 6);
        // O filete só nos 50 mm de altura não serve: 6·M_p/h² passa da perna máxima (3 mm). A pendência diz.
        Assert.Contains(r.Notes, n => n.Id == "COMPOSTA_PRESILHAS_DIMENSIONAMENTO" && PendingChecks.IsPending(n));

        // Com a cortante da análise somada, a presilha reprova.
        var sheared = Check(apart, [new(0, -100, 5, 0, 0, 0, 0), new(4, -100, -5, 0, 0, 0, 0)]);
        var batten = sheared.Checks.Single(c => c.Id == "nbr8800.composta.presilhas");
        Assert.Equal(Moment(5) / (345e3 * tb * hb * hb / 6 / 1.10), batten.Utilization, 6);
        Assert.False(batten.Ok);

        mm.Remove("BattenHeight");
        var noData = Composite("W 200 x 46,1", CompositeArrangement.DoubleBox, CompositeConnection.BattenPlates, new CompositeData { Separation = gap * 1e3, BattenSpacing = a * 1e3 }, mm);
        Assert.Contains(Check(noData, [new(0, -100, 0, 0, 0, 0, 0)]).Notes, n => n.Id == "COMPOSTA_AFASTADA_PENDENTE");
    }

    /// <summary>
    /// Dois U 152 de abas para dentro, afastados 100 mm, com presilhas de 8 × 120 mm a cada 600 mm nas duas faces: coluna
    /// com enlace (5.3.6.4) pela flexibilidade do painel de Timoshenko e Gere (Theory of Elastic Stability, 2. ed., 1961,
    /// seção 2.18): γ1 = a²/(24·E·I1) + a·b/(12·E·I_b), com b entre os centros dos U.
    /// </summary>
    [Fact]
    public void Dois_U_em_caixao_afastados_com_presilhas_pela_rigidez_das_presilhas()
    {
        const double gap = 0.1, a = 0.6, tb = 0.008, hb = 0.12, E = 200e6, L = 4;
        var (_, profile) = Find("U 152 x 12,2");
        var u = (Reacao.Catalogs.Sections.TaperedChannelSection)profile.Section;
        var q = profile.Properties;
        var mm = new Dictionary<string, double> { ["Separation"] = gap * 1e3, ["BattenSpacing"] = a * 1e3, ["BattenHeight"] = hb * 1e3, ["BattenThickness"] = tb * 1e3, ["BattenWidth"] = 200 };
        var apart = Composite("U 152 x 12,2", CompositeArrangement.DoubleBox, CompositeConnection.BattenPlates,
            new CompositeData { Separation = gap * 1e3, BattenSpacing = a * 1e3, BattenHeight = hb * 1e3, BattenThickness = tb * 1e3, BattenWidth = 200 }, mm);

        // x̄ do U 152 x 12,2 é 13 mm (tabela do fabricante); b = 2·b_f + folga − 2·x̄.
        Assert.Equal(0.013, q.CentroidX, 3);
        var b = 2 * u.Bf + gap - 2 * q.CentroidX;
        Assert.Equal(1.0, apart.InertiaZ / (2 * (q.Iy + q.Area * b * b / 4)), 3);
        var ne0 = Math.PI * Math.PI * E * apart.InertiaZ / (L * L);
        var gamma = a * a / (24 * E * q.Iy) + a * b / (12 * E * (2 * tb * hb * hb * hb / 12));
        var battened = ne0 / (1 + ne0 * gamma);
        var nex = Math.PI * Math.PI * E * apart.InertiaY / (L * L);
        // Torção (5.3.5) com a J e o C_w dos dois U somados, sem o trabalho conjunto que as presilhas dariam (a favor da
        // segurança): r_0² = (I_x + I_y)/A na seção de dupla simetria. Aqui é ela que governa.
        var cw = 2 * q.Cw!.Value;
        var nez = (Math.PI * Math.PI * E * cw / (L * L) + 77e6 * 2 * q.J) / ((apart.InertiaY + apart.InertiaZ) / apart.Area);
        var ne = Math.Min(Math.Min(battened, nex), nez);
        Assert.Equal(nez, ne);
        var lambda0 = Math.Sqrt(apart.Area * 345e3 / ne);
        var chi = lambda0 <= 1.5 ? Math.Pow(0.658, lambda0 * lambda0) : 0.877 / (lambda0 * lambda0);
        var r = Check(apart, [new(0, -100, 0, 0, 0, 0, 0), new(4, -100, 0, 0, 0, 0, 0)]);
        Assert.Equal(100 / (chi * apart.Area * 345e3 / 1.10), r.Checks.Single(c => c.Id == "nbr8800.compressao").Utilization, 6);
        Assert.Contains(r.Checks, c => c.Id == "nbr8800.composta.espacamento");

        // Presilha de 120 mm: o filete mínimo de 5 mm (Tabela 11, chapa de 8 mm) na altura dela leva T e M_p; sem pendência.
        var (t, m) = (Math.PI * 100 / 500 / (1 - 100 / battened) * a / (2 * b), Math.PI * 100 / 500 / (1 - 100 / battened) * a / 4);
        Assert.True(Math.Sqrt(Math.Pow(t / hb, 2) + Math.Pow(6 * m / (hb * hb), 2)) < 0.6 * Math.Sqrt(0.5) * 0.005 * 485e3 / 1.35);
        Assert.Contains(r.Notes, n => n.Id == "COMPOSTA_PRESILHAS" && n.Message.Contains("filete de 5 mm"));
        Assert.DoesNotContain(r.Notes, n => n.Id == "COMPOSTA_PRESILHAS_DIMENSIONAMENTO");

        // Flexão: dois U, cada um com metade do momento e a sua FLT.
        var one = new Reacao.Codes.Nbr.ISection(u.D, u.Bf, u.Tf, u.Tw, u.D - 2 * u.Tf - 2 * u.RootRadius, q.Area, q.Ix, q.Iy, q.J, q.Wx, q.Zx, Channel: true);
        Assert.Equal(20 / (2 * Nbr8800Flexure.Resistance(one, A572, 4).Resistance), Flexure(Check(apart)), 9);
    }

    [Fact]
    public void Alveolares_pela_secao_liquida_e_nas_aberturas()
    {
        var (_, w) = Find("W 460 x 52,0");
        var i = (Reacao.Catalogs.Sections.ISection)w.Section;

        // Castelada com h_o = 300 mm: d_g = d + h_o/2, hexágono regular (ADR 0053; Darwin, DG2).
        var castellated = Composite("W 460 x 52,0", CompositeArrangement.Castellated, CompositeConnection.None,
            new CompositeData { OpeningHeight = 300 }, new() { ["OpeningHeight"] = 300 });
        var hex = new CastellatedSection(i.D + 0.15, i.Bf, i.Tf, i.Tw, OpeningShape.Hexagonal, 0.3, 0.6 / Math.Sqrt(3), 0.3 / Math.Sqrt(3), Math.Sqrt(3) * 0.3);
        var r = Check(castellated);
        Assert.Equal(20 / CastellatedBeam.LateralTorsional(hex, A572, 4).Resistance, Flexure(r), 9);
        var worst = Span.Max(f => CastellatedBeam.Check(hex, A572, new OpeningForces(f.My, f.Vz)).Utilization);
        Assert.Equal(worst, r.Checks.Single(c => c.Id == "alveolar").Utilization, 9);
        Assert.Contains(r.Notes, n => n.Id == "ALVEOLAR_GEOMETRIA_ADOTADA");

        // Celular com D = 400 mm e altura final de 650 mm, passo adotado de 1,25·D.
        var cellular = Composite("W 460 x 52,0", CompositeArrangement.Cellular, CompositeConnection.None,
            new CompositeData { OpeningHeight = 400, FinalDepth = 650 }, new() { ["OpeningHeight"] = 400, ["FinalDepth"] = 650 });
        var circle = new CastellatedSection(0.65, i.Bf, i.Tf, i.Tw, OpeningShape.Circular, 0.4, 0.4, 0, 0.5);
        Assert.Equal(20 / CastellatedBeam.LateralTorsional(circle, A572, 4).Resistance, Flexure(Check(cellular)), 9);

        // Passo e trecho reto gravados (mm): a_0 = 120 mm e passo 500 mm; corte a 60°, c = h_o/(2·√3).
        var given = Composite("W 460 x 52,0", CompositeArrangement.Castellated, CompositeConnection.None,
            new CompositeData { OpeningHeight = 300, OpeningPitch = 500, OpeningTopLength = 120 },
            new() { ["OpeningHeight"] = 300, ["OpeningPitch"] = 500, ["OpeningTopLength"] = 120 });
        var c = 0.3 / (2 * Math.Sqrt(3));
        var stored = new CastellatedSection(i.D + 0.15, i.Bf, i.Tf, i.Tw, OpeningShape.Hexagonal, 0.3, 0.12 + 2 * c, 0.12, 0.5);
        var g = Check(given);
        Assert.Equal(Span.Max(f => CastellatedBeam.Check(stored, A572, new OpeningForces(f.My, f.Vz)).Utilization), g.Checks.Single(x => x.Id == "alveolar").Utilization, 9);
        Assert.DoesNotContain(g.Notes, n => n.Id == "ALVEOLAR_GEOMETRIA_ADOTADA");
    }

    [Fact]
    public void Composta_fora_do_alcance_volta_nao_verificada()
    {
        var half = Composite("W 460 x 52,0", CompositeArrangement.HalfSection, CompositeConnection.None,
            new CompositeData { CutHeight = 200 }, new() { ["CutHeight"] = 200 });
        var model = new StructuralModel();
        model.AddMember(new Member(1, model.AddNode(1, 0, 0, 0), model.AddNode(2, 4, 0, 0), half, SteelGrades.A572Grade50.ToCoreMaterial()));

        var r = Assert.Single(new SteelMemberDesigner().Check(model, new Forces(Span)));

        Assert.Contains(r.Notes, n => n.Id == "SECAO_PENDENTE");
    }
}
