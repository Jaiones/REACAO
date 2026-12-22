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
}
