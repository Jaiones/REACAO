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
}
