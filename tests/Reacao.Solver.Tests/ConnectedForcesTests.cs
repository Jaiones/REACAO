using Reacao.Core.Model;
using Xunit;
using static Reacao.Solver.LinearStaticAnalysis;
using static Reacao.Solver.Tests.TestModels;

namespace Reacao.Solver.Tests;

/// <summary>
/// As forças nos nós da barra com ligação, resolvidas para um deslocamento (o que o P-Delta faz a cada passo), são as da
/// condensação estática da rigidez inteira: K_c·d + f_c, e o lado da barra é R·d + r0. Identidade algébrica da condensação
/// (Guyan, "Reduction of stiffness and mass matrices", AIAA J. 3(2), 1965), conferida contra ApplyConnections.
/// </summary>
public class ConnectedForcesTests
{
    public static TheoryData<string> Cases() => new() { "rotula", "semirrigida", "trelica", "torcao", "mista" };

    [Theory]
    [MemberData(nameof(Cases))]
    public void Forcas_e_lado_da_barra_iguais_aos_da_condensacao(string kind)
    {
        var model = new StructuralModel();
        var (a, b) = (model.AddNode(1, 0, 0, 0), model.AddNode(2, 4, 1, 2));
        (EndConnection start, EndConnection end, MemberBehavior behavior) = kind switch
        {
            "rotula" => (EndConnection.Pinned, EndConnection.Rigid, MemberBehavior.Frame),
            "semirrigida" => (new EndConnection(My: 2e3, Mz: 5e2), new EndConnection(My: 8e3), MemberBehavior.Frame),
            "trelica" => (EndConnection.Rigid, EndConnection.Rigid, MemberBehavior.Truss),
            "torcao" => (new EndConnection(Mx: 0), EndConnection.Pinned, MemberBehavior.Frame),
            _ => (new EndConnection(Fy: 1e4, My: 0), new EndConnection(Mz: 3e3, Fz: 0), MemberBehavior.Frame),
        };
        var member = model.AddMember(new Member(1, a, b, SpaceSection, Steel3D, behavior) { ConnectionAtStart = start, ConnectionAtEnd = end });
        var cache = MemberCache.Of(member);
        var random = new Random(7);
        var d = Enumerable.Range(0, 12).Select(_ => random.NextDouble() - 0.5).ToArray();
        var f = Enumerable.Range(0, 12).Select(_ => 10 * (random.NextDouble() - 0.5)).ToArray();
        foreach (var n in new[] { 0.0, -150.0, 80.0 })
        {
            var k = (double[,])cache.Local.Clone();
            for (var i = 0; i < 12; i++)
            {
                for (var j = 0; j < 12; j++)
                {
                    k[i, j] += n * cache.GeometricLocal[i, j];
                }
            }

            var (kc, fc, recover, recover0) = MemberMatrices.ApplyConnections(member, cache.Stiffness.GJ, k, f);
            var (forces, side) = MemberMatrices.ConnectedForces(member, cache.Stiffness.GJ, cache.Local, cache.GeometricLocal, n, f, d);
            var expected = MemberMatrices.Multiply(kc, d);
            var bar = recover is null ? d : MemberMatrices.Multiply(recover, d);
            var scale = expected.Max(Math.Abs) + fc.Max(Math.Abs);
            for (var i = 0; i < 12; i++)
            {
                Assert.Equal(expected[i] + fc[i], forces[i], 1e-9 * scale);
                Assert.Equal(bar[i] + (recover0?[i] ?? 0), side[i], 1e-9);
            }
        }
    }
}
