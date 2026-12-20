using Reacao.Catalogs;
using Reacao.Catalogs.Materials;
using Reacao.Catalogs.Profiles;
using Reacao.Codes.Design;
using Reacao.Connections.Design;
using Reacao.Connections.Model;
using Reacao.Core.Model;
using Reacao.Solver;
using Xunit;
using EndForces = Reacao.Connections.Design.MemberEndForces;

namespace Reacao.Connections.Tests;

/// <summary>
/// A carga que a barra aplica no nó sai dos esforços internos com o sinal certo: conferida pelo equilíbrio dos nós de
/// um balanço resolvido pelo solver (no apoio, o oposto da reação; na ponta livre, o oposto da carga aplicada).
/// </summary>
public class ConnectionFemLoadsTests
{
    [Theory]
    [InlineData(0, 0, 3, false)]
    [InlineData(4, 0, 3, true)]
    [InlineData(2, 3, 1, false)]
    public void Carga_no_no_pelo_equilibrio(double x, double y, double z, bool reversed)
    {
        // Balanço do nó 1 (preso, na origem) ao nó 2 em (x, y, z); reversed troca o sentido da barra.
        var model = new StructuralModel();
        var a = model.AddNode(1, 0, 0, 0);
        var b = model.AddNode(2, x, y, z);
        var steel = new Material("aço", 200e6, ShearModulus: 77e6);
        var section = new Section("s", 0.01, 2e-4, 1e-4, 5e-5);
        var member = model.AddMember(reversed ? new Member(1, b, a, section, steel) : new Member(1, a, b, section, steel));
        model.AddSupport(new Support(a, new[] { true, true, true, true, true, true }));
        var load = new LoadCase("P");
        load.Add(new NodalLoad(b, 3, -5, -10, 1, 2, -4));
        model.AddLoadCase(load);
        var result = LinearStaticAnalysis.Run(model, load);
        var length = Math.Sqrt(x * x + y * y + z * z);

        EndForces End(Node n)
        {
            var at = n.Id == member.Start.Id ? 0 : length;
            var f = result.InternalForcesAt(1, at);
            return new EndForces(1, "P", new SectionForces(at, f.N, f.Vy, f.Vz, f.T, f.My, f.Mz));
        }

        var onSupport = ConnectionFem.At(model, 1, End(a));
        var reaction = result.Reactions.Single();
        Near(new Vector3(-reaction.Fx, -reaction.Fy, -reaction.Fz), onSupport.Force);
        Near(new Vector3(-reaction.Mx, -reaction.My, -reaction.Mz), onSupport.Moment);

        var onTip = ConnectionFem.At(model, 2, End(b));
        Near(new Vector3(-3, 5, 10), onTip.Force);
        Near(new Vector3(-1, -2, 4), onTip.Moment);
    }

    // Pilar CS 300 × 62 de z = 0 a 3, contínuo até 6; viga VS 450 × 51 do nó 1 ao nó 2, ao longo de +X; chapa de extremidade.
    private static (StructuralModel Model, GenericConnection Connection) EndPlate(ConnectionMemberModel? beam)
    {
        var model = new StructuralModel();
        var steel = SteelGrades.MR250.ToCoreMaterial();
        Section Profile(string designation) =>
            new(designation, 0.006, 1e-4, 1e-5, 1e-7) { Profile = new CatalogReference(ProfileCatalogs.Nbr5884.Name, designation) };
        var n1 = model.AddNode(1, 0, 0, 3);
        model.AddMember(new Member(1, model.AddNode(3, 0, 0, 0), n1, Profile("CS 300 x 62"), steel));
        model.AddMember(new Member(2, n1, model.AddNode(2, 6, 0, 3), Profile("VS 450 x 51"), steel));
        model.AddMember(new Member(4, n1, model.AddNode(4, 0, 0, 6), Profile("CS 300 x 62"), steel));
        var g = ConnectionTemplates.ToGeneric(model, ConnectionDefaults.EndPlate(model, 1, 1, 1, 2));
        return (model, beam is null ? g : g with { MemberModels = new[] { beam } });
    }

    [Fact]
    public void Modelo_de_calculo_da_barra_so_leva_os_esforcos_escolhidos()
    {
        // Esforços na ponta inicial da viga (nó 1): só N e V_z entram; o momento e o resto zeram.
        var forces = new[] { new EndForces(2, "c", new SectionForces(0, 10, 3, -40, 2, 60, 5)) };
        var (model, all) = EndPlate(null);
        var full = ConnectionFem.LoadsFrom(model, all, forces).Single();
        var (_, some) = EndPlate(new ConnectionMemberModel(2, ForceComponents.N | ForceComponents.Vz));
        var kept = ConnectionFem.LoadsFrom(model, some, forces).Single();
        Near(Vector3.Zero, kept.Moment);
        var only = ConnectionFem.LoadsFrom(model, all, new[] { new EndForces(2, "c", new SectionForces(0, 10, 0, -40, 0, 0, 0)) }).Single();
        Near(only.Force, kept.Force);
        Assert.NotEqual(0, full.Moment.Length, 6);
    }

    [Fact]
    public void Ponto_de_aplicacao_alonga_o_trecho_da_barra()
    {
        // Carga a 1,5 m do nó: o corpo rígido da ponta da viga vai para x = 1,5 m (o padrão seria 2·d = 0,9 m).
        var (model, g) = EndPlate(new ConnectionMemberModel(2, ForceComponents.All, 1.5));
        var r = ConnectionFem.Analyze(model, g, new[] { new MemberLoad(2, new Vector3(0, 0, -50), Vector3.Zero) }, meshSize: 0.06);
        Assert.Equal(1.5, r.Mesh.GetNode(r.EndNodes[2]).X, 1e-9);
        Assert.Equal(50, r.Result.Reactions.Sum(x => x.Fz), 1e-6);
    }

    [Fact]
    public void Carga_pela_resistencia_da_barra()
    {
        // VS 450 × 51 (d 450, b_f 200, t_w 6,3, t_f 9,5 mm), MR250: A = 2·0,2·0,0095 + 0,431·0,0063 = 6,515e-3 m²
        // (A·7850 kg/m³ = 51,1 kg/m, a massa da designação); Z_x = 0,2·0,0095·0,4405 + 0,0063·0,431²/4 = 1,1295e-3 m³.
        // Com 1,1·1,25: N = A·f_y·1,375; M_y = Z_x·f_y sem sobrerresistência, em torno do y local (Y global na viga ao longo de X).
        var (model, g) = EndPlate(null);
        var n = ConnectionFem.CapacityLoad(model, g, 2, ForceComponents.N);
        Assert.Equal((2 * 0.2 * 0.0095 + 0.431 * 0.0063) * 250e3 * 1.375, n.Force.Length, 1e-6);
        Near(Vector3.Zero, n.Moment);
        var m = ConnectionFem.CapacityLoad(model, g, 2, ForceComponents.My, 1);
        Assert.Equal(1.1295e-3 * 250e3, m.Moment.Length, 0.5);
        Near(Vector3.Zero, m.Force);
        Assert.Equal(m.Moment.Length, Math.Abs(m.Moment.Y), 1e-9);
        Assert.Throws<ArgumentOutOfRangeException>(() => ConnectionFem.CapacityLoad(model, g, 2, ForceComponents.N, 0));
    }

    private static void Near(Vector3 expected, Vector3 actual)
    {
        Assert.Equal(expected.X, actual.X, 1e-6);
        Assert.Equal(expected.Y, actual.Y, 1e-6);
        Assert.Equal(expected.Z, actual.Z, 1e-6);
    }
}
