using Reacao.Catalogs;
using Reacao.Catalogs.Materials;
using Reacao.Catalogs.Profiles;
using Reacao.Connections.Design;
using Reacao.Connections.Model;
using Reacao.Core.Model;
using Xunit;

namespace Reacao.Connections.Tests;

/// <summary>Elementos finitos com chapa recortada, furo e recorte da viga: malha de triângulos e mesas recortadas.</summary>
public class ConnectionFemShapesTests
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

    private static GenericConnection With(GenericConnection g, Func<ConnectionOperation, ConnectionOperation> change, params ConnectionOperation[] more) =>
        new(g.Id, g.Node, g.SupportingMember, g.SupportedMember, g.Face, g.Operations.Select(change).Concat(more).ToList());

    [Fact]
    public void Chapa_de_extremidade_poligonal_segue_Navier_na_mesa_da_viga()
    {
        // A mesma chapa de extremidade com um vértice a mais no meio de um lado: vai para a malha de triângulos, e a mesa
        // da viga longe da ligação segue σ = M·h_m/I (VS 450 × 51 pela superfície média, como em ConnectionFemTests).
        const double m = 50, bf = 0.2, tf = 0.0095, tw = 0.0063, hm = (0.45 - 0.0095) / 2;
        const double inertia = tw * 8 * hm * hm * hm / 12 + 2 * bf * tf * hm * hm;
        var model = Model();
        var g = ConnectionTemplates.ToGeneric(model, ConnectionDefaults.EndPlate(model, 1, 1, 1, 2));
        var plate = g.Operations.OfType<PlateOperation>().First();
        var o = plate.Outline;
        var five = new List<(double U, double V)> { o[0], ((o[0].U + o[1].U) / 2, (o[0].V + o[1].V) / 2), o[1], o[2], o[3] };
        var polygon = With(g, x => x == plate ? plate with { Outline = five, Shape = PlateShape.Polygon } : x);
        var r = ConnectionFem.Analyze(model, polygon, new[] { new MemberLoad(2, Vector3.Zero, new Vector3(0, m, 0)) }, meshSize: 0.04, depths: 4);

        Assert.Contains(r.ShellPart, p => p.Value == plate.Id && r.Mesh.GetShell(p.Key).IsTriangle);
        var flange = r.ShellPart.Where(p => p.Value == -2).Select(p => r.Mesh.GetShell(p.Key))
            .Where(s => s.LocalAxes().Center is var c && c.Z > 3 + hm - 1e-6 && c.X > 0.9 && c.X < 1.1).ToList();
        var sigma = flange.Average(s => r.Result.ShellStress(s.Id).Middle.VonMises);
        Assert.Equal(m * hm / inertia, sigma, m * hm / inertia * 0.03);
    }

    [Fact]
    public void Furo_na_chapa_fica_sem_elementos_e_as_reacoes_equilibram()
    {
        var model = Model();
        var g = ConnectionTemplates.ToGeneric(model, ConnectionDefaults.ShearPlate(model, 1, 1, 1, 2));
        var plate = g.Operations.OfType<PlateOperation>().First();
        var (u, v) = (plate.Outline.Average(q => q.U), plate.Outline.Max(q => q.V) - 0.02);
        var holed = With(g, x => x, new HoleOperation(99, plate.Id, u, v, 0.016));
        var r = ConnectionFem.Analyze(model, holed, new[] { new MemberLoad(2, new Vector3(0, 0, -100), Vector3.Zero) }, meshSize: 0.04);

        Assert.Equal(100, r.Result.Reactions.Sum(x => x.Fz), 1e-6);
        var f = ConnectionGeometry.Frame(model, 1, plate.At);
        var center = f.Origin + f.U * u + f.V * v + f.N * (plate.Thickness / 2);
        Assert.DoesNotContain(r.ShellPart.Where(p => p.Value == plate.Id), p => (r.Mesh.GetShell(p.Key).LocalAxes().Center - center).Length < 0.008 * 0.9);
    }

    [Fact]
    public void Recorte_tira_a_mesa_e_a_alma_junto_ao_no()
    {
        // Recorte de 0,1 m × 0,05 m na mesa de cima da viga, medido da ponta dela: até 0,1 m da ponta não sobra casca
        // acima de z = 3 + 0,225 − 0,05; a mesa de baixo segue inteira.
        var model = Model();
        var g = ConnectionTemplates.ToGeneric(model, ConnectionDefaults.ShearPlate(model, 1, 1, 1, 2));
        var coped = With(g, x => x, new CopeOperation(99, 2, 0.1, 0.05, Top: true));
        var r = ConnectionFem.Analyze(model, coped, new[] { new MemberLoad(2, new Vector3(0, 0, -100), Vector3.Zero) }, meshSize: 0.04);

        Assert.Equal(100, r.Result.Reactions.Sum(x => x.Fz), 1e-6);
        var beam = r.ShellPart.Where(p => p.Value == -2).Select(p => r.Mesh.GetShell(p.Key)).ToList();
        var tip = beam.SelectMany(s => s.Nodes).Min(n => n.X);
        var centers = beam.Select(s => s.LocalAxes().Center).ToList();
        Assert.DoesNotContain(centers, c => c.X < tip + 0.1 - 1e-6 && c.Z > 3 + 0.225 - 0.05);
        Assert.Contains(centers, c => c.X > tip + 0.1 && c.Z > 3 + 0.2);
        Assert.Contains(centers, c => c.X < tip + 0.1 && c.Z < 3 - 0.2);
    }
}
