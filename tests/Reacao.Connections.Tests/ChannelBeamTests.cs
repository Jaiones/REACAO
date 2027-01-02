using Reacao.Catalogs;
using Reacao.Catalogs.Materials;
using Reacao.Catalogs.Profiles;
using Reacao.Codes.Design;
using Reacao.Connections.Design;
using Reacao.Connections.Model;
using Reacao.Core.Model;
using Xunit;

namespace Reacao.Connections.Tests;

/// <summary>Viga U laminada e U enrijecida formada a frio (mezanino) por chapa de cisalhamento nas costas da alma. Antes ficavam sem ligação.</summary>
public class ChannelBeamTests
{
    private static Section S(string d) => ProfileCatalogs.FindAll(d).First().ToCoreSection();

    private sealed class Shear(double v, double n = 0) : IDesignForces
    {
        public IReadOnlyList<DesignCombination> Combinations { get; } = [new("ELU", true)];

        public IReadOnlyList<SectionForces> Stations(int memberId, string combination) =>
            memberId == 3 ? [new(0, n, 0, v, 0, 0, 0), new(3, n, 0, -v, 0, 0, 0)] : [new(0, 0, 0, 0, 0, 0, 0), new(2, 0, 0, 0, 0, 0, 0)];
    }

    /// <summary>Principal ao longo de x (barras 1 e 2) e secundária 3 para +y ou −y, com o nó no começo ou no fim dela.</summary>
    private static StructuralModel Floor(string girder, string secondary, int side = 1, bool reversed = false)
    {
        var (m, steel) = (new StructuralModel(), SteelGrades.MR250.ToCoreMaterial());
        var node = m.AddNode(1, 0, 0, 3);
        m.AddMember(new Member(1, m.AddNode(2, -2, 0, 3), node, S(girder), steel) { Design = new MemberDesign { Role = MemberRole.Beam } });
        m.AddMember(new Member(2, node, m.AddNode(3, 2, 0, 3), S(girder), steel) { Design = new MemberDesign { Role = MemberRole.Beam } });
        var far = m.AddNode(4, 0, 3 * side, 3);
        m.AddMember(new Member(3, reversed ? far : node, reversed ? node : far, S(secondary), steel)
            { Design = new MemberDesign { Role = MemberRole.Beam }, ConnectionAtStart = EndConnection.Pinned, ConnectionAtEnd = EndConnection.Pinned });
        return m;
    }

    /// <summary>
    /// Em cada sentido da secundária: a chapa encosta na alma da principal (nas costas ou por dentro do U) e nas costas da alma da
    /// secundária, sem entrar nela, e a secundária para a 10 mm da alma.
    /// </summary>
    [Theory]
    [InlineData("U 254 x 22,8", "U 152 x 12,2")]
    [InlineData("Ue 250 x 100 x 25 x 4,75", "Ue 200 x 75 x 25 x 2,65")]
    [InlineData("W 250 x 25,3", "U 152 x 12,2")]
    [InlineData("U 254 x 22,8", "W 150 x 13,0")]
    public void A_chapa_encosta_nas_duas_almas(string girder, string secondary)
    {
        foreach (var (side, reversed) in new[] { (1, false), (-1, false), (1, true), (-1, true) })
        {
            var model = Floor(girder, secondary, side, reversed);
            var c = Assert.IsType<ShearPlateConnection>(Assert.Single(ConnectionGenerator.Generate(model).Connections));
            var g = ConnectionTemplates.ToGeneric(model, c);
            var solids = ConnectionGeometry.Members(model, g).ToDictionary(p => -p.Part, p => p.Faces.SelectMany(f => f).ToList());
            var plate = ConnectionGeometry.Plates(model, g).Single().Faces.SelectMany(f => f).ToList();
            // A alma da principal, à meia altura, do lado da secundária: os dois planos da alma são os que têm vértices em todo o comprimento.
            var web = WebShape.Of(model.GetMember(1))!;
            var toward = solids[1].Select(v => v.Y * side).ToList();
            var (near, far) = (plate.Min(v => v.Y * side), plate.Max(v => v.Y * side));
            Assert.Equal(c.Plate.Width, far - near, 1e-9);
            var centroid = web.Channel ? web.Facing(model, 1, model.GetMember(1), model.GetMember(3)) : (web.Web / 2, true);
            Assert.Equal(centroid.Item1, near, 1e-9);
            // Nas costas do U, a face da alma é a borda do perfil daquele lado; pelo lado aberto, sobra a mesa (menos a alma) além dela.
            Assert.Equal(near + (centroid.Item2 ? web.Channel ? web.Flange - web.Web : (web.Flange - web.Web) / 2 : 0), toward.Max(), 2e-4);
            Assert.Equal(near + ConnectionTemplates.Gap, solids[3].Min(v => v.Y * side), 1e-9);
            // Da chapa às costas da alma da secundária: encosta, sem entrar no perfil.
            var (lo, hi) = (solids[3].Min(v => v.X), solids[3].Max(v => v.X));
            if (WebShape.Of(model.GetMember(3))!.Channel)
            {
                Assert.True(Math.Abs(plate.Max(v => v.X) - lo) < 1e-6 || Math.Abs(plate.Min(v => v.X) - hi) < 1e-6);
            }
        }
    }

    /// <summary>
    /// À mão, Ue 200 × 75 × 25 × 2,65 em MR250 (f_u = 400 MPa), V = 20 kN, 2 φ 16 a 70 mm e excentricidade 55 mm: F = √(10² + (20·55/70)²) =
    /// 18,6 kN. NBR 14762, 10.3.5: (0,183·2,65 + 1,53)·16·2,65·400/1,55 = 22,0 kN; 10.3.4, a 45 mm da ponta: 2,65·45·400/1,45 = 32,9 kN.
    /// A força mínima de metade da resistência axial (10.1-a) não entra: a barra não é tracionada nem comprimida.
    /// </summary>
    [Fact]
    public void Furos_da_alma_formada_a_frio_pela_NBR_14762()
    {
        var model = Floor("W 250 x 25,3", "Ue 200 x 75 x 25 x 2,65");
        model.Connections = [ConnectionDefaults.ShearPlate(model, 1, 1, 1, 3, SupportFace.GirderWeb)];
        var r = ConnectionChecks.Run(model, new Shear(20)).Single();
        var steps = r.Trail!.All().ToList();
        double U(string title) => steps.Single(s => s.Title.StartsWith(title, StringComparison.Ordinal)).Verdict!.Utilization;
        Assert.Equal(18.63 / 22.05, U("Esmagamento da alma da viga"), 2e-3);
        Assert.Equal(18.63 / 32.90, U("Rasgamento da alma até a ponta"), 2e-3);
        Assert.Equal(20, r.Shear, 1e-9);
        Assert.DoesNotContain(steps, s => s.Title.StartsWith("Pressão de contato na alma", StringComparison.Ordinal));
        Assert.False(ConnectionChecks.Run(model, new Shear(26)).Single().Trail!.Verdict!.Ok);
    }

    /// <summary>U laminado com reação baixa: 45 kN (NBR 8800, 6.1.5.2), e a chapa dimensionada atende.</summary>
    [Theory]
    [InlineData("W 250 x 25,3")]
    [InlineData("U 254 x 22,8")]
    public void U_laminado_leva_45_kN_e_atende(string girder)
    {
        var model = Floor(girder, "U 152 x 12,2");
        var forces = new Shear(10);
        var made = ConnectionGenerator.GeneratePreferred(model, new ConnectionPreference(), forces).Connections;
        model.Connections = [.. made];
        var r = ConnectionChecks.Run(model, forces).Single();
        Assert.IsType<ShearPlateConnection>(r.Connection);
        Assert.True(r.Trail!.Verdict!.Ok, string.Join("; ", r.Trail.All().Where(s => s.Verdict is { Ok: false }).Select(s => $"{s.Title} {s.Verdict!.Utilization:0.00}")));
        Assert.Equal(45, r.Trail.All().First(s => s.Title == "Força no parafuso mais solicitado").Symbols.First(s => s.Name == "V").Value, 1e-6);
    }

    /// <summary>Ponta contínua, ou o U sobre a parede curva de um tubo redondo: o motivo sai na lista, em vez de uma ligação que não serve.</summary>
    [Fact]
    public void Sem_modelo_pronto_diz_por_que()
    {
        var steel = SteelGrades.MR250.ToCoreMaterial();
        List<UnresolvedJunction> Skipped(string column, EndConnection end)
        {
            var m = new StructuralModel();
            var top = m.AddNode(2, 0, 0, 3);
            m.AddMember(new Member(1, m.AddNode(1, 0, 0, 0), top, S(column), steel) { Design = new MemberDesign { Role = MemberRole.Column } });
            m.AddMember(new Member(2, top, m.AddNode(3, 3, 0, 3), S("U 152 x 12,2"), steel) { Design = new MemberDesign { Role = MemberRole.Beam }, ConnectionAtStart = end });
            var found = new List<UnresolvedJunction>();
            ConnectionGenerator.Junctions(m, found.Add);
            return found;
        }

        Assert.Contains("ponta contínua", Assert.Single(Skipped("W 200 x 35,9", EndConnection.Rigid)).Reason, StringComparison.Ordinal);
        Assert.Contains("parede curva", Assert.Single(Skipped(ProfileCatalogs.All.SelectMany(c => c.Profiles).First(p => p.Shape == ProfileShape.CircularTube && p.Dimensions["d"] > 110).Designation, EndConnection.Pinned)).Reason, StringComparison.Ordinal);
        Assert.Empty(Skipped("W 200 x 35,9", EndConnection.Pinned));
    }
}
