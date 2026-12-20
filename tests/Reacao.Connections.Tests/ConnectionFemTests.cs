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
    // Pilar CS 300 × 62 do nó 3 (z = 0) ao nó 1 (z = 3), contínuo até o nó 4 (z = 6); viga VS 450 × 51 do nó 1 ao nó 2, ao longo de +X.
    private static StructuralModel Model()
    {
        var model = new StructuralModel();
        var steel = SteelGrades.MR250.ToCoreMaterial();
        Section Profile(string designation) =>
            new(designation, 0.006, 1e-4, 1e-5, 1e-7) { Profile = new CatalogReference(ProfileCatalogs.Nbr5884.Name, designation) };
        var n1 = model.AddNode(1, 0, 0, 3);
        model.AddMember(new Member(1, model.AddNode(3, 0, 0, 0), n1, Profile("CS 300 x 62"), steel));
        model.AddMember(new Member(2, n1, model.AddNode(2, 6, 0, 3), Profile("VS 450 x 51"), steel));
        model.AddMember(new Member(4, n1, model.AddNode(4, 0, 0, 6), Profile("CS 300 x 62"), steel));
        return model;
    }

    [Fact]
    public void Reacoes_equilibram_a_cortante_da_viga()
    {
        var model = Model();
        var g = ConnectionTemplates.ToGeneric(model, ConnectionDefaults.ShearPlate(model, 1, 1, 1, 2));
        var r = ConnectionFem.Analyze(model, g, new[] { new MemberLoad(2, new Vector3(0, 0, -100), Vector3.Zero) }, meshSize: 0.04);
        Assert.Equal(100, r.Result.Reactions.Sum(x => x.Fz), 1e-6);
        Assert.Equal(0, r.Result.Reactions.Sum(x => x.Fx), 1e-6);

        // Chapa, viga e pilar com tensão (no regime linear os picos junto aos furos passam de f_y: a 8.6b limita pela
        // deformação plástica).
        Assert.Equal(new[] { -4, -2, -1, 2 }, r.Parts.Select(p => p.Part).Order());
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
        var r = ConnectionFem.Analyze(model, g, new[] { new MemberLoad(2, Vector3.Zero, new Vector3(0, m, 0)) }, meshSize: 0.04, depths: 4);

        // Mesa de cima, a meio do trecho: σ = M·h_m/I, só membrana.
        var flange = r.ShellPart.Where(p => p.Value == -2).Select(p => r.Mesh.GetShell(p.Key))
            .Where(s => s.LocalAxes().Center is var c && c.Z > 3 + hm - 1e-6 && c.X > 0.9 && c.X < 1.1).ToList();
        Assert.NotEmpty(flange);
        var sigma = flange.Average(s => r.Result.ShellStress(s.Id).Middle.VonMises);
        Assert.Equal(m * hm / inertia, sigma, m * hm / inertia * 0.03);
    }

    // Base padrão do pilar 1 no nó 3 (z = 0): placa de 25 mm de z = −0,025 a 0; o concreto fica preso a 50 mm abaixo da
    // placa (z = −0,075) e as pontas dos 4 chumbadores de 19 mm a 8·d = 0,152 m abaixo do plano deles.
    private static (double Concrete, double Anchors, ConnectionFemResult Fem) Base(MemberLoad load)
    {
        var model = Model();
        var g = ConnectionTemplates.ToGeneric(model, ConnectionDefaults.ColumnBase(model, 1, 3, 1));
        var r = ConnectionFem.Analyze(model, g, new[] { load }, meshSize: 0.04);
        var concrete = r.Result.Reactions.Where(x => r.Mesh.GetNode(x.NodeId).Z > -0.1).Sum(x => x.Fz);
        var anchors = r.Result.Reactions.Where(x => r.Mesh.GetNode(x.NodeId).Z <= -0.1).Sum(x => x.Fz);
        return (concrete, anchors, r);
    }

    [Fact]
    public void Base_comprimida_apoia_no_concreto_e_tracionada_so_nos_chumbadores()
    {
        // Placa rígida: o concreto (E_c·√A/1,275, EN 1993-1-8, tabela 6.11, componente 13; A = 0,46 × 0,35 m) e os
        // chumbadores (4 × E·A_s/8d, componente 16) em paralelo: 7,55 × 10⁶ e 1,49 × 10⁶ kN/m, 83% no concreto.
        var (concrete, anchors, fem) = Base(new MemberLoad(1, new Vector3(0, 0, -300), Vector3.Zero));
        Assert.Equal(300, concrete + anchors, 1e-6);
        Assert.InRange(concrete / 300, 0.75, 0.9);
        Assert.Equal(new[] { -1, 1 }, fem.Parts.Select(p => p.Part).Order());

        // Arrancamento: o concreto não puxa; só a alavanca nas bordas da placa (fora dos chumbadores) encosta nele.
        (concrete, anchors, fem) = Base(new MemberLoad(1, new Vector3(0, 0, 100), Vector3.Zero));
        Assert.All(fem.Result.Reactions.Where(x => fem.Mesh.GetNode(x.NodeId).Z > -0.1), x => Assert.True(x.Fz > -1e-9));
        Assert.InRange(concrete, 0, 5);
        Assert.Equal(-100, concrete + anchors, 1e-6);
    }

    [Fact]
    public void Base_com_momento_comprime_o_concreto_so_de_um_lado()
    {
        // Momento de 40 kN·m em torno de y com 100 kN de compressão: e = 0,4 m passa do núcleo, a placa levanta de um lado.
        var (concrete, anchors, fem) = Base(new MemberLoad(1, new Vector3(0, 0, -100), new Vector3(0, 40, 0)));
        Assert.Equal(100, concrete + anchors, 1e-6);
        var pressed = fem.Result.Reactions.Where(x => fem.Mesh.GetNode(x.NodeId).Z > -0.1 && x.Fz > 1e-9).Select(x => fem.Mesh.GetNode(x.NodeId).X).ToList();
        Assert.NotEmpty(pressed);
        Assert.True(pressed.Count < fem.Result.Reactions.Count(x => fem.Mesh.GetNode(x.NodeId).Z > -0.1));
        Assert.All(pressed, x => Assert.True(x > 0));
    }

    [Fact]
    public void Rigidez_da_chapa_de_extremidade_na_ordem_do_metodo_dos_componentes()
    {
        // Referência: S_j,ini pelo método dos componentes da EN 1993-1-8, 6.3 (ConnectionStiffness). Os dois modelos
        // diferem (casca contínua × molas), então só se exige a mesma ordem de grandeza.
        var model = Model();
        var end = ConnectionDefaults.EndPlate(model, 1, 1, 1, 2);
        var components = ConnectionStiffness.Initial(model, end).Initial!.Value;
        var fem = ConnectionFem.RotationalStiffness(model, ConnectionTemplates.ToGeneric(model, end), meshSize: 0.04);
        Assert.InRange(fem.Initial / components, 0.5, 2.0);

        // A chapa de cisalhamento gira bem mais que a de extremidade.
        var shear = ConnectionFem.RotationalStiffness(model, ConnectionTemplates.ToGeneric(model, ConnectionDefaults.ShearPlate(model, 2, 1, 1, 2)), meshSize: 0.04);
        Assert.True(shear.Initial < fem.Initial / 3);
    }

    [Fact]
    public void Plastica_com_carga_baixa_fica_elastica_e_acima_do_momento_plastico_da_viga_nao_atende()
    {
        var model = Model();
        var g = ConnectionTemplates.ToGeneric(model, ConnectionDefaults.EndPlate(model, 1, 1, 1, 2));

        // 10 kN·m: nada plastifica e, na mesa de cima a meio do trecho da viga (flexão pura), o von Mises é o da análise linear.
        var low = new[] { new MemberLoad(2, Vector3.Zero, new Vector3(0, 10, 0)) };
        var plastic = ConnectionFem.Plastic(model, g, low, meshSize: 0.04, steps: 2);
        Assert.True(plastic.Ok);
        Assert.All(plastic.Parts, p => Assert.Equal(0, p.PlasticStrain));
        var flange = plastic.Linear.ShellPart.Where(p => p.Value == -2).Select(p => plastic.Linear.Mesh.GetShell(p.Key))
            .Where(s => s.LocalAxes().Center is var c && c.Z > 3.2 && c.X > 0.55 && c.X < 0.7).ToList();
        Assert.NotEmpty(flange);
        var linear = flange.Average(s => plastic.Linear.Result.ShellStress(s.Id).Middle.VonMises);
        Assert.Equal(linear, flange.Average(s => plastic.Step!.VonMises[s.Id]), linear * 0.03);

        // Duas vezes o momento plástico da viga pela superfície média (Z = b_f·t_f·2h_m + t_w·(2h_m)²/4, f_y = 250 MPa):
        // nenhuma ligação passa disso; a análise não chega à carga.
        const double bf = 0.2, tf = 0.0095, tw = 0.0063, hm = (0.45 - 0.0095) / 2;
        const double mpl = 250e3 * (bf * tf * 2 * hm + tw * 4 * hm * hm / 4);
        var high = ConnectionFem.Plastic(model, g, new[] { new MemberLoad(2, Vector3.Zero, new Vector3(0, 2 * mpl, 0)) }, meshSize: 0.04, steps: 4);
        Assert.False(high.Ok);
    }
}
