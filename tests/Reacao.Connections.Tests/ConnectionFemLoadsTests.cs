using Reacao.Codes.Design;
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

    private static void Near(Vector3 expected, Vector3 actual)
    {
        Assert.Equal(expected.X, actual.X, 1e-6);
        Assert.Equal(expected.Y, actual.Y, 1e-6);
        Assert.Equal(expected.Z, actual.Z, 1e-6);
    }
}
