using Reacao.Catalogs;
using Reacao.Catalogs.Materials;
using Reacao.Catalogs.Profiles;
using Reacao.Codes.Design;
using Reacao.Codes.Nbr;
using Reacao.Connections.Design;
using Reacao.Connections.Model;
using Reacao.Core.Model;
using Xunit;

namespace Reacao.Connections.Tests;

/// <summary>Furos das ligações para a área líquida efetiva (NBR 8800:2024, 5.2.4 e 5.2.5).</summary>
public class ConnectionNetSectionsTests
{
    [Fact]
    public void Chapa_de_cisalhamento_fura_so_a_alma_e_da_o_ec_do_meio_perfil_U()
    {
        var model = ClassicTemplatesTests.TwoSidesModel();
        var plate = ConnectionDefaults.ShearPlate(model, 1, 1, 1, 3, SupportFace.ColumnWeb);
        model.Connections = [plate];
        var net = new ConnectionNetSections(model).At(3, atStart: false)!;
        var beam = model.Members.First(m => m.Id == 3);
        double D(string n) => ConnectionChecks.Dimension(beam, n)!.Value;
        var (d, bf, tf, tw) = (D("d"), D("bf"), D("tf"), D("tw"));

        // Uma linha reta por coluna de parafusos, com um furo na alma por linha de parafusos.
        Assert.Equal(plate.Bolts.Columns, net.Chains.Count);
        Assert.All(net.Chains, c => Assert.Equal(Enumerable.Repeat(tw, plate.Bolts.Rows), c.HoleThicknesses));
        Assert.Equal(Nbr8800Connections.Hole(plate.Bolts.Diameter, HoleKind.Standard).Width, net.HoleDimension, 1e-12);
        // Só a alma ligada: meio perfil em U (duas meias mesas e meia alma), e_c medido do plano da alma.
        var hw = d - 2 * tf;
        Assert.Equal((bf * tf * bf / 4 + tw / 2 * hw * tw / 4) / (bf * tf + tw / 2 * hw), net.Eccentricity!.Value, 1e-12);
        Assert.Equal(tw * hw, net.ConnectedArea!.Value, 1e-12);
        Assert.False(net.Welded);

        // A viga do outro lado não tem ligação gravada; a principal continua (não é ponta de tração da ligação).
        Assert.Null(new ConnectionNetSections(model).At(4, atStart: false));
        Assert.Null(new ConnectionNetSections(model).At(1, atStart: false));
    }

    /// <summary>
    /// Pfeil, W.; Pfeil, M., Estruturas de Aço, 8ª ed., problema 6.5.2 (p. 185): I 254 × 37,7 em MR250 com dois furos de
    /// 19 mm na mesa tracionada: A_fn = 9,17 cm² contra A_fg = 14,8 cm² e M_Rd = 91,2 kN·m.
    /// </summary>
    [Fact]
    public void Furos_na_mesa_tracionada_dao_o_momento_do_Pfeil()
    {
        var mr250 = new Reacao.Codes.Nbr.SteelGrade(250e3, 400e3);
        var r = Nbr8800Flexure.FlangeRupture(14.8e-4, 2 * 0.0225 * 0.0125, 405e-6, mr250)!;
        Assert.Equal(91.2, r.Value, 0.2);
        // Um furo só: f_u·A_fn = 480 kN acima de f_y·A_fg = 370 kN, e vale a seção bruta.
        Assert.Null(Nbr8800Flexure.FlangeRupture(14.8e-4, 0.0225 * 0.0125, 405e-6, mr250));
        // f_y/f_u acima de 0,8: Y_t = 1,10.
        Assert.NotNull(Nbr8800Flexure.FlangeRupture(1, 0.05, 1, new Reacao.Codes.Nbr.SteelGrade(350e3, 400e3)));
    }

    private sealed class EndMoment(double my, double mz) : IDesignForces
    {
        public IReadOnlyList<DesignCombination> Combinations { get; } = [new DesignCombination("ELU1", true)];

        public double? Deflection(int memberId, string combination) => null;

        public SectionForces ForcesAt(double x) => new(x, 1, 0, 0, 0, my * (1 - x / 5), mz * (1 - x / 5));

        SectionForces? IDesignForces.ForcesAt(int memberId, string combination, double x) => ForcesAt(x);

        public IReadOnlyList<SectionForces> Stations(int memberId, string combination) => [ForcesAt(0), ForcesAt(5)];
    }

    /// <summary>
    /// Viga VS 300 × 23 em MR250 com furos de M20 só numa das mesas junto ao pilar (NBR 8800:2024, 5.4.2.6): a verificação
    /// entra quando a mesa furada é a tracionada e não entra com o momento de sinal contrário, também no perfil deitado
    /// (alma no z local, momento em torno do z).
    /// </summary>
    [Theory]
    [InlineData(true, false)]
    [InlineData(false, false)]
    [InlineData(true, true)]
    [InlineData(false, true)]
    public void Furo_na_mesa_reduz_so_o_momento_que_a_traciona(bool top, bool lying)
    {
        var model = ConnectionGeneratorTests.Model();
        var old = model.GetMember(2);
        var section = new Section("VS 300 x 23", 0.006, 1e-4, 1e-5, 1e-7) { Profile = new CatalogReference(ProfileCatalogs.Nbr5884.Name, "VS 300 x 23"), AxisOnLocalY = lying ? SectionAxis.Y : SectionAxis.X };
        var node = model.GetNode(1);
        var beam = new Member(2, node, old.Start.Id == 1 ? old.End : old.Start, section, SteelGrades.MR250.ToCoreMaterial()) { Design = new MemberDesign { LateralBuckling = new LateralBuckling { Top = new() { UnbracedLength = 0.5 }, Bottom = new() { UnbracedLength = 0.5 } } } };
        model.ReplaceMember(beam);
        double D(string n) => ConnectionChecks.Dimension(beam, n)!.Value;
        var (h, bf) = (D("d"), D("bf"));
        var side = (top ? 1 : -1) * h / 2;
        var at = lying ? new PartPlacement(2, 0.4, side, 0, PartPlane.XZ) : new PartPlacement(2, 0.4, 0, side, PartPlane.XY);
        var bolts = new BoltGroup(0.020, "ASTM F3125 A325", 2, 3, 0.060, 0.070, (bf - 0.060) / 2, 0.040);
        model.Connections = [new GenericConnection(1, 1, 1, 2, SupportFace.ColumnFlange, [new BoltOperation(1, bolts, at, [-2])])];

        var net = new ConnectionNetSections(model);
        var rows = net.FlangeHoles(2);
        var hole = 2 * (Nbr8800Connections.Hole(0.020, HoleKind.Standard).Width + 0.002);
        Assert.NotEmpty(rows);
        Assert.All(rows, r => Assert.Equal(top, r.Positive));
        Assert.All(rows, r => Assert.Equal(hole, r.Holes, 12));
        Assert.Empty(net.FlangeHoles(1));

        // Tracionam o lado positivo do eixo da alma: My < 0 em pé e Mz < 0 deitado (docs/convencoes.md).
        MemberCheckResult Run(double m) => new SteelMemberDesigner(net).Check(model, lying ? new EndMoment(0, m) : new EndMoment(m, 0), [2], TestContext.Current.CancellationToken).Single();
        var tension = top ? -10.0 : 10.0;
        var check = Run(tension).Checks.Single(c => c.Id == "nbr8800.flexao.furos");
        var p = ProfileCatalogs.FindAll("VS 300 x 23").First(q => q.Designation == "VS 300 x 23").Properties;
        Assert.Equal(400e3 * (1 - hole / bf) * p.Wx / 1.10, check.Trail.Value, 1e-6 * check.Trail.Value);
        Assert.Equal(10 * (1 - rows.Min(r => r.X) / 5) / check.Trail.Value, check.Utilization, 6);
        Assert.DoesNotContain(Run(-tension).Checks, c => c.Id == "nbr8800.flexao.furos");
        // A força axial com momento também usa o momento resistente reduzido.
        double Combined(double m) => Run(m).Checks.Single(c => c.Id == "nbr8800.interacao").Utilization;
        Assert.True(Combined(tension) > 1.01 * Combined(-tension), $"{Combined(tension)} {Combined(-tension)}");
    }

    [Fact]
    public void Chapa_de_extremidade_soldada_liga_a_secao_toda()
    {
        var model = ClassicTemplatesTests.TwoSidesModel();
        model.Connections = [ClassicTemplates.DoubleSidedEndPlate(model, 1, 1, 1, 3, 4)];
        var net = new ConnectionNetSections(model).At(4, atStart: false)!;
        Assert.True(net.Welded);
        Assert.Empty(net.Chains);
        Assert.Null(net.Eccentricity);
    }

    /// <summary>
    /// Cantoneira parafusada na cartela por uma aba (NBR 8800:2024, 5.2.4.1 e 5.2.5-c): um furo por seção,
    /// A_n = A_g − (d_furo + 2 mm)·t, ℓ_c do primeiro ao último parafuso e C_t = 1 − e_c/ℓ_c, não menor que A_c/A_g com a
    /// aba ligada; tem de dar a mesma tração que a verificação da cartela usa.
    /// </summary>
    [Fact]
    public void Cantoneira_na_cartela_da_um_furo_por_secao_e_o_ec_da_aba()
    {
        var model = BracingDesignTests.Frame(BracingDesignTests.Profile(Reacao.Catalogs.Profiles.ProfileShape.Angle, 60, 80, "b"));
        model.Connections = BracingTemplates.Generate(model, new ConnectionPreference()).Connections;
        var c = model.Connections.OfType<GenericConnection>().Single(x => x.SupportedMember == 3);
        var (_, s, l, _) = BracingTemplates.Read(model, c)!;
        var net = new ConnectionNetSections(model).At(3, atStart: false)!;

        var hole = Nbr8800Connections.Hole(l.Diameter, HoleKind.Standard).Width + 0.002;
        Assert.Equal(s.Area - hole * s.Thickness, net.NetArea(s.Area), 12);
        var lc = (l.Bolts - 1) * l.Pitch;
        Assert.Equal(Math.Max(1 - s.Eccentricity / lc, s.Width * s.Thickness / s.Area), net.Ct(s.Area), 12);
        Assert.Null(new ConnectionNetSections(model).At(3, atStart: true));

    }

    /// <summary>
    /// Diagonal de cobertura parafusada direto na mesa da viga, sem cartela (BracingTemplates.Direct): a mesma linha de
    /// furos da cartela, um furo por seção (5.2.4.1) e C_t = 1 − e_c/ℓ_c, não menor que A_c/A_g (5.2.5-c).
    /// </summary>
    [Fact]
    public void Cantoneira_parafusada_direto_na_mesa_le_a_linha_de_furos()
    {
        var model = new StructuralModel();
        var steel = Reacao.Catalogs.Materials.SteelGrades.MR250.ToCoreMaterial();
        var node = model.AddNode(1, 3, 0, 4);
        var beam = new Section("VS 450 x 51", 0.006, 1e-4, 1e-5, 1e-7) { Profile = new CatalogReference(Reacao.Catalogs.Profiles.ProfileCatalogs.Nbr5884.Name, "VS 450 x 51") };
        model.AddMember(new Member(1, model.AddNode(2, 0, 0, 4), node, beam, steel));
        model.AddMember(new Member(2, node, model.AddNode(3, 6, 0, 4), beam, steel));
        model.AddMember(new Member(3, model.AddNode(4, 6, 4, 4), node, BracingDesignTests.Profile(Reacao.Catalogs.Profiles.ProfileShape.Angle, 60, 80, "b"), steel));
        var l = new BraceLayout(2, 0.016, 0.05, 0.03, 0.008, 0, 0, 0);
        model.Connections = [BracingTemplates.Direct(model, 1, 1, 3, 1, l)];
        var s = BracingTemplates.ReadDirect(model, (GenericConnection)model.Connections[0])!.Value.Section;

        var net = new ConnectionNetSections(model).At(3, atStart: false)!;
        var hole = Nbr8800Connections.Hole(0.016, HoleKind.Standard).Width + 0.002;
        Assert.Equal(s.Area - hole * s.Thickness, net.NetArea(s.Area), 12);
        Assert.Equal(Math.Max(1 - s.Eccentricity / 0.05, s.Width * s.Thickness / s.Area), net.Ct(s.Area), 12);
        Assert.Equal(0.016, net.BoltDiameter);
    }

    /// <summary>
    /// Cumeeira com corrente no mesmo nó: as vigas 1 e 2 se encontram na cumeeira (ligação soldada), e a corrente fura a
    /// alma da 1 e lista a 2 como continuação. A corrente não leva a força normal das vigas: a ponta das duas é a da
    /// cumeeira (soldada, A_n = A_g e C_t = 1), mesmo para a 1, que termina apoiando a outra.
    /// </summary>
    [Fact]
    public void Corrente_no_no_da_cumeeira_nao_toma_o_lugar_da_ligacao()
    {
        var model = new StructuralModel();
        var steel = Reacao.Catalogs.Materials.SteelGrades.MR250.ToCoreMaterial();
        var apex = model.AddNode(1, 5, 0, 6);
        var beam = new Section("VS 450 x 51", 0.006, 1e-4, 1e-5, 1e-7) { Profile = new CatalogReference(Reacao.Catalogs.Profiles.ProfileCatalogs.Nbr5884.Name, "VS 450 x 51") };
        model.AddMember(new Member(1, model.AddNode(2, 0, 0, 5.5), apex, beam, steel));
        model.AddMember(new Member(2, apex, model.AddNode(3, 10, 0, 5.5), beam, steel));
        var rod = new Section("Redondo 9,53", 7.1e-5, 4e-10, 4e-10, 8e-10);
        model.AddMember(new Member(3, apex, model.AddNode(4, 5, 1.5, 6), rod, steel));
        var sag = new GenericConnection(1, 1, 1, 3, SupportFace.ColumnWeb, [new HoleOperation(1, -1, 0, 0, 0.011)], [2]) { Template = nameof(PurlinTemplates.SagRod) };
        var ridge = new GenericConnection(2, 1, 1, 2, SupportFace.ColumnFlange, [new WeldOperation(1, -2, 1, true, new FilletWeld(0.006, 0.8, 485e3))]);
        model.Connections = [sag, ridge];

        var net = new ConnectionNetSections(model);
        Assert.True(net.At(2, atStart: true)!.Welded);
        Assert.True(net.At(1, atStart: false)!.Welded);
    }

    /// <summary>
    /// Tubo parafusado com chapa no rasgo (NBR 8800:2024, 5.2.4.1 e 5.2.5-d): A_n = A_g − 2·t·(t_chapa + 2 mm) e
    /// C_t = [1 + (e_c/ℓ_c)^3,2]^−10 com ℓ_c o comprimento do rasgo; o mesmo que a verificação da cartela usa.
    /// </summary>
    [Theory]
    [InlineData(Reacao.Catalogs.Profiles.ProfileShape.CircularTube, "d")]
    [InlineData(Reacao.Catalogs.Profiles.ProfileShape.RectangularTube, "h")]
    public void Tubo_na_cartela_tira_o_rasgo_e_usa_o_ct_do_tubo(Reacao.Catalogs.Profiles.ProfileShape shape, string key)
    {
        var model = BracingDesignTests.Frame(BracingDesignTests.Profile(shape, 80, 120, key));
        model.Connections = BracingTemplates.Generate(model, new ConnectionPreference()).Connections;
        var c = model.Connections.OfType<GenericConnection>().Single(x => x.SupportedMember == 3);
        var (_, s, l, _) = BracingTemplates.Read(model, c)!;
        var net = new ConnectionNetSections(model).At(3, atStart: false)!;

        Assert.True(net.Tube);
        Assert.Equal(s.Area - 2 * s.Thickness * (l.Tab + 0.002), net.NetArea(s.Area), 12);
        Assert.Equal(Math.Pow(1 + Math.Pow(s.Eccentricity / l.WeldLength, 3.2), -10), net.Ct(s.Area), 12);
        Assert.True(net.Ct(s.Area) < 1);
    }
}
