using Reacao.Catalogs;
using Reacao.Catalogs.Profiles;
using Reacao.Codes.Trail;
using Reacao.Connections.Design;
using Reacao.Connections.Model;
using Reacao.Core.Model;
using Xunit;
using SteelGrades = Reacao.Catalogs.Materials.SteelGrades;

namespace Reacao.Connections.Tests;

/// <summary>
/// Viga esconsa em planta: conta à mão da geometria (face/cos θ, recuo da quina da mesa) e da garganta do filete obtuso,
/// perna·cos[(90° + θ)/2]; limite de 60° a 120° entre as faces do filete da EN 1993-1-8, 4.3.2.1.
/// </summary>
public class BeamSkewTests
{
    private static StructuralModel Model(double degrees, EndConnection? end = null)
    {
        var model = new StructuralModel();
        var steel = SteelGrades.MR250.ToCoreMaterial();
        var node = model.AddNode(1, 0, 0, 3);
        Section P(string name) => ProfileCatalogs.All.SelectMany(c => c.Profiles).First(p => p.Designation == name).ToCoreSection();
        model.AddMember(new Member(1, model.AddNode(2, -6, 0, 3), node, P("VS 600 x 95"), steel));
        model.AddMember(new Member(2, node, model.AddNode(3, 6, 0, 3), P("VS 600 x 95"), steel));
        var (sin, cos) = Math.SinCos(degrees * Math.PI / 180);
        model.AddMember(new Member(3, node, model.AddNode(4, 6 * sin, 6 * cos, 3), P("VS 450 x 51"), steel) { ConnectionAtStart = end ?? EndConnection.Pinned });
        return model;
    }

    [Fact]
    public void A_ponta_recua_e_a_excentricidade_cresce()
    {
        // b_f = 200 mm, θ = 30°: (10 + 100·sen 30°)/cos 30° = 69,28 mm da face à ponta; chapa 90 + 59,28 → 150 mm; e = 150 − 35 = 115 mm.
        var model = Model(30);
        var c = ConnectionDefaults.ShearPlate(model, 1, 1, 1, 3, SupportFace.GirderWeb);
        var skew = BeamSkew.Of(model, c)!;
        Assert.Equal(0.06928, skew.Gap, 1e-5);
        Assert.Equal(0.150, c.Plate.Width, 1e-9);
        var trail = ConnectionChecks.Check(model, c, 60).Trail!;
        Assert.Equal(0.115, trail.All().Single(s => s.Id == "ligacao.chapa-cisalhamento.forca-parafuso").Symbols.Single(s => s.Name == "e").Value, 1e-9);
        // A primeira coluna fica a 115 mm do apoio: valem as contas da chapa longa.
        Assert.Contains(trail.All(), s => s.Id == "ligacao.chapa-cisalhamento.longa.flambagem");
        // Filete a 120°: s·cos 60°/cos 45° = 0,7071·s.
        Assert.Equal(0.70711 * c.Weld.Leg, trail.All().Single(s => s.Id == "ligacao.chapa-cisalhamento.esconsa").Value, 1e-6);

        // No desenho, a chapa começa na face da alma e a viga para no mesmo ponto da conta.
        var g = ConnectionTemplates.ToGeneric(model, c);
        var half = ConnectionChecks.Dimension(model.GetMember(1), "tw")!.Value / 2;
        Assert.Equal(half / Math.Cos(Math.PI / 6) + skew.Gap, g.Operations.OfType<CutOperation>().Single().Distance, 1e-9);
        // Nenhum canto da mesa cortada passa da face da alma da principal.
        Assert.Equal(half + 0.010, g.Operations.OfType<CutOperation>().Single().Distance * Math.Cos(Math.PI / 6) - 0.100 * 0.5, 1e-9);
    }

    [Fact]
    public void A_chapa_gravada_no_esquadro_vira_pendencia()
    {
        var model = Model(30);
        var (trail, problem) = ConnectionChecks.Check(model, ConnectionDefaults.ShearPlate(Model(0), 1, 1, 1, 3, SupportFace.GirderWeb), 60);
        Assert.Null(trail);
        Assert.Contains("chapa é curta", problem);
        Assert.Contains("esconsa", ConnectionChecks.Check(model, ConnectionDefaults.DoubleAngle(model, 1, 1, 1, 3, SupportFace.GirderWeb), 60).Problem);
    }

    [Fact]
    public void Ate_dois_graus_e_no_esquadro_e_acima_de_trinta_nao_sai_ligacao()
    {
        Assert.Null(BeamSkew.Of(Model(1.5), ConnectionDefaults.ShearPlate(Model(1.5), 1, 1, 1, 3, SupportFace.GirderWeb)));
        Assert.Equal(0.090, ConnectionDefaults.ShearPlate(Model(1.5), 1, 1, 1, 3, SupportFace.GirderWeb).Plate.Width, 1e-9);

        Assert.Single(ConnectionGenerator.GeneratePreferred(Model(30), new ConnectionPreference(false, false)).Connections);
        var steep = Model(45);
        Assert.Equal(nameof(ClassicTemplates.SkewedClipAngle), Assert.IsType<GenericConnection>(Assert.Single(ConnectionGenerator.GeneratePreferred(steep, new ConnectionPreference()).Connections)).Template);
        Assert.Empty(ConnectionGenerator.GeneratePreferred(Model(70), new ConnectionPreference()).Connections);
        // Contínua no cálculo: nenhum modelo rígido acompanha a viga esconsa.
        Assert.Empty(ConnectionGenerator.GeneratePreferred(Model(30, EndConnection.Rigid), new ConnectionPreference()).Connections);
        Assert.Contains("4.3.2.1", ConnectionChecks.Check(steep, ConnectionDefaults.ShearPlate(steep, 1, 1, 1, 3, SupportFace.GirderWeb), 60).Problem);
    }
}
