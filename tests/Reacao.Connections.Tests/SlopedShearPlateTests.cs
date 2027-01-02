using Reacao.Catalogs;
using Reacao.Catalogs.Materials;
using Reacao.Catalogs.Profiles;
using Reacao.Codes.Design;
using Reacao.Connections.Design;
using Reacao.Connections.Model;
using Reacao.Core.Model;
using Xunit;

namespace Reacao.Connections.Tests;

/// <summary>Chapa de cisalhamento de viga inclinada, no pilar e na alma de viga (banzo de escada em U). Antes a chapa saía reta e entrava no apoio.</summary>
public class SlopedShearPlateTests
{
    private static Section S(string d) => ProfileCatalogs.FindAll(d).First().ToCoreSection();

    private sealed class Ends(double v, double n) : IDesignForces
    {
        public IReadOnlyList<DesignCombination> Combinations { get; } = [new("ELU", true)];

        public IReadOnlyList<SectionForces> Stations(int memberId, string combination) =>
            memberId == 3 ? [new(0, n, 0, v, 0, 0, 0), new(3, n, 0, v, 0, 0, 0)] : [new(0, 0, 0, 0, 0, 0, 0), new(2, 0, 0, 0, 0, 0, 0)];
    }

    private static StructuralModel Model(string support, string beam, double slope, bool column, bool reversed = false, int side = 1)
    {
        var (m, steel) = (new StructuralModel(), SteelGrades.MR250.ToCoreMaterial());
        var node = m.AddNode(1, 0, 0, 3);
        var (a, b) = column ? (m.AddNode(2, 0, 0, 0), m.AddNode(3, 0, 0, 6)) : (m.AddNode(2, -2, 0, 3), m.AddNode(3, 2, 0, 3));
        var role = column ? MemberRole.Column : MemberRole.Beam;
        m.AddMember(new Member(1, a, node, S(support), steel) { Design = new MemberDesign { Role = role } });
        m.AddMember(new Member(2, node, b, S(support), steel) { Design = new MemberDesign { Role = role } });
        var far = m.AddNode(4, 0, 3 * side, 3 + 3 * Math.Tan(slope * Math.PI / 180));
        m.AddMember(new Member(3, reversed ? far : node, reversed ? node : far, S(beam), steel)
            { Design = new MemberDesign { Role = MemberRole.Beam }, ConnectionAtStart = EndConnection.Pinned, ConnectionAtEnd = EndConnection.Pinned });
        return m;
    }

    /// <summary>
    /// A borda soldada da chapa fica inteira na face do apoio, a viga para a 10 mm dela em todo o corte, e nenhum furo fica mais perto da
    /// ponta da viga do que a conta usa.
    /// </summary>
    [Theory]
    [InlineData("W 200 x 35,9", "W 310 x 38,7", 10, true)]
    [InlineData("W 200 x 35,9", "W 310 x 38,7", -15, true)]
    [InlineData("W 360 x 44,6", "W 250 x 25,3", 20, false)]
    [InlineData("W 360 x 44,6", "U 203 x 17,1", -35, false)]
    [InlineData("U 254 x 22,8", "U 203 x 17,1", -35, false)]
    public void A_borda_da_chapa_e_a_ponta_da_viga_ficam_no_plano_do_apoio(string support, string beam, double slope, bool column)
    {
        foreach (var (side, reversed) in new[] { (1, false), (-1, false), (1, true), (-1, true) })
        {
            var model = Model(support, beam, slope, column, reversed, side);
            var made = ConnectionGenerator.GeneratePreferred(model, new ConnectionPreference()).Connections;
            // Por dentro do U de apoio, o recorte do banzo a 35° não deixa altura para a chapa.
            if (support[0] == 'U' && WebShape.Of(model.GetMember(1))!.Facing(model, 1, model.GetMember(1), model.GetMember(3)).Open)
            {
                Assert.Empty(made);
                continue;
            }

            var c = Assert.IsType<ShearPlateConnection>(Assert.Single(made));
            var g = ConnectionTemplates.ToGeneric(model, c);
            var plate = ConnectionGeometry.Plates(model, g).Single(p => g.Operations.OfType<PlateOperation>().Any(o => o.Id == p.Part)).Faces.SelectMany(f => f).ToList();
            var web = WebShape.Of(model.GetMember(1))!;
            var face = c.Face switch
            {
                SupportFace.ColumnFlange => web.Depth / 2,
                SupportFace.ColumnWeb => web.Web / 2,
                _ => web.Facing(model, 1, model.GetMember(1), model.GetMember(3)).Face,
            };
            var edge = plate.Where(v => v.Y * side < face + 1e-6).ToList();
            Assert.All(edge, v => Assert.Equal(face, v.Y * side, 1e-9));
            Assert.Equal(c.Plate.Height / Math.Cos(slope * Math.PI / 180), edge.Max(v => v.Z) - edge.Min(v => v.Z), 1e-9);
            Assert.Equal(face + ConnectionTemplates.Gap, ConnectionGeometry.Members(model, g).Single(p => p.Part == -3).Faces.SelectMany(f => f).Min(v => v.Y * side), 1e-9);

            // Distância do furo mais perto à ponta, ao longo da viga, contra a da conta.
            var cos = Math.Cos(slope * Math.PI / 180);
            var group = ConnectionGeometry.Frame(model, 1, g.Operations.OfType<BoltOperation>().Single().At);
            var nearest = new[] { 1, -1 }.Min(row => ((group.Origin + group.V * (row * (c.Bolts.Rows - 1) * c.Bolts.Pitch / 2)).Y * side - face - ConnectionTemplates.Gap) / cos);
            var used = c.Plate.Width - c.Bolts.EndDistance - BeamSlope.Of(model, c)!.Retreat(c.Bolts, ConnectionTemplates.Gap);
            Assert.Equal(nearest, used, 1e-9);
            Assert.True(used >= 0.035 - 1e-9);
        }
    }

    /// <summary>
    /// Banzo a 35° que leva só peso: V = 30·cos 35° = 24,6 kN e N = 30·sen 35° = 17,2 kN dão 30 kN a prumo e nenhuma força na normal da alma.
    /// A alma do apoio confere os 30 kN, e o escoamento dela fora do plano não aparece.
    /// </summary>
    [Fact]
    public void Carga_a_prumo_no_banzo_nao_puxa_a_alma()
    {
        var (sin, cos) = Math.SinCos(35 * Math.PI / 180);
        // Sobe a partir do apoio com a normal positiva (tração) ou negativa: uma das duas anula a parcela horizontal da cortante.
        var pulls = new[] { 1, -1 }.Select(sign =>
        {
            var model = Model("W 360 x 44,6", "U 203 x 17,1", 35, false);
            var c = ConnectionDefaults.ShearPlate(model, 1, 1, 1, 3, SupportFace.GirderWeb);
            return ConnectionChecks.WebPull(model, new Ends(30 * cos, sign * 30 * sin), c, 1)?.Symbols.First(s => s.Name == "N").Value ?? 0;
        }).Order().ToList();
        Assert.Equal(0, pulls[0], 1e-6);
        Assert.Equal(2 * 30 * sin * cos, pulls[1], 1e-6);

        var m = Model("W 360 x 44,6", "U 203 x 17,1", 35, false);
        var plate = ConnectionDefaults.ShearPlate(m, 1, 1, 1, 3, SupportFace.GirderWeb);
        var support = ConnectionChecks.Check(m, plate, 30 * cos, 30 * sin).Trail!.All().Single(s => s.Title == "Cisalhamento local da alma do apoio");
        var level = Model("W 360 x 44,6", "U 203 x 17,1", 0, false);
        var flat = ConnectionChecks.Check(level, ConnectionDefaults.ShearPlate(level, 1, 1, 1, 3, SupportFace.GirderWeb), 30).Trail!.All().Single(s => s.Title == "Cisalhamento local da alma do apoio");
        Assert.Equal(flat.Verdict!.Utilization, support.Verdict!.Utilization, 1e-9);
    }
}
