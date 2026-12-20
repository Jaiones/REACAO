using Reacao.Catalogs;
using Reacao.Catalogs.Materials;
using Reacao.Catalogs.Profiles;
using Reacao.Connections.Design;
using Reacao.Connections.Model;
using Reacao.Core.Model;
using Xunit;

namespace Reacao.Connections.Tests;

/// <summary>Elementos finitos de casca da ligação (8.6a, ADR 0162): equilíbrio e flexão do trecho da viga em forma fechada.</summary>
public class ConnectionFemTests
{
    // Pilar CS 300 × 62 do nó 3 (z = 0) ao nó 1 (z = 3); viga VS 450 × 51 do nó 1 ao nó 2, ao longo de +X.
    private static StructuralModel Model()
    {
        var model = new StructuralModel();
        var steel = SteelGrades.MR250.ToCoreMaterial();
        Section Profile(string designation) =>
            new(designation, 0.006, 1e-4, 1e-5, 1e-7) { Profile = new CatalogReference(ProfileCatalogs.Nbr5884.Name, designation) };
        var n1 = model.AddNode(1, 0, 0, 3);
        model.AddMember(new Member(1, model.AddNode(3, 0, 0, 0), n1, Profile("CS 300 x 62"), steel));
        model.AddMember(new Member(2, n1, model.AddNode(2, 6, 0, 3), Profile("VS 450 x 51"), steel));
        return model;
    }

    [Fact]
    public void Reacoes_equilibram_a_cortante_da_viga()
    {
        var model = Model();
        var g = ConnectionTemplates.ToGeneric(model, ConnectionDefaults.ShearPlate(model, 1, 1, 1, 2));
        var r = ConnectionFem.Analyze(model, g, new[] { new MemberLoad(2, new Vector3(0, 0, -100), Vector3.Zero) }, meshSize: 0.025);
        Assert.Equal(100, r.Result.Reactions.Sum(x => x.Fz), 1e-6);
        Assert.Equal(0, r.Result.Reactions.Sum(x => x.Fx), 1e-6);

        // Chapa, viga e pilar com tensão (no regime linear os picos junto aos furos passam de f_y: a 8.6b limita pela
        // deformação plástica).
        Assert.Equal(new[] { -2, -1, 2 }, r.Parts.Select(p => p.Part).Order());
        Assert.All(r.Parts, p => Assert.True(p.MaxVonMises > 0 && p.Fy == 250e3));
    }

    [Fact]
    public void Mesa_da_viga_longe_da_ligacao_segue_Navier()
    {
        // VS 450 × 51: d 450, b_f 200, t_f 9,5, t_w 6,3 mm; casca pela superfície média, h_m = (d − t_f)/2.
        const double m = 50, bf = 0.2, tf = 0.0095, tw = 0.0063, hm = (0.45 - 0.0095) / 2;
        const double inertia = tw * 8 * hm * hm * hm / 12 + 2 * bf * tf * hm * hm;
        var model = Model();
        var g = ConnectionTemplates.ToGeneric(model, ConnectionDefaults.EndPlate(model, 1, 1, 1, 2));
        // Trecho de 4·d (de 0,16 a 1,96 m), para a meia-distância ficar longe das pontas (Saint-Venant).
        var r = ConnectionFem.Analyze(model, g, new[] { new MemberLoad(2, Vector3.Zero, new Vector3(0, m, 0)) }, meshSize: 0.025, depths: 4);

        // Mesa de cima, a meio do trecho: σ = M·h_m/I, só membrana.
        var flange = r.ShellPart.Where(p => p.Value == -2).Select(p => r.Mesh.GetShell(p.Key))
            .Where(s => s.LocalAxes().Center is var c && c.Z > 3 + hm - 1e-6 && c.X > 0.9 && c.X < 1.1).ToList();
        Assert.NotEmpty(flange);
        var sigma = flange.Average(s => r.Result.ShellStress(s.Id).Middle.VonMises);
        Assert.Equal(m * hm / inertia, sigma, m * hm / inertia * 0.03);
    }

    [Fact]
    public void Base_leva_a_carga_do_pilar_aos_chumbadores()
    {
        // Pilar comprimido de 300 kN sobre a base (sem contato com o concreto na 8.6a: os chumbadores levam tudo).
        var model = Model();
        var g = ConnectionTemplates.ToGeneric(model, ConnectionDefaults.ColumnBase(model, 1, 3, 1));
        var r = ConnectionFem.Analyze(model, g, new[] { new MemberLoad(1, new Vector3(0, 0, -300), Vector3.Zero) }, meshSize: 0.03);
        Assert.Equal(300, r.Result.Reactions.Sum(x => x.Fz), 1e-6);
        Assert.Equal(new[] { -1, 1 }, r.Parts.Select(p => p.Part).Order());
    }
}
