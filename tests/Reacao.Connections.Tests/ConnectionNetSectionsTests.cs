using Reacao.Catalogs;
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
