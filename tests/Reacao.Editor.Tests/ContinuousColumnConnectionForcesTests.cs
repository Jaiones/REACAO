using Reacao.Connections.Design;
using Reacao.Core.Model;
using Reacao.Editor.Document;
using Reacao.Editor.Results;
using Reacao.Solver;
using Xunit;

namespace Reacao.Editor.Tests;

/// <summary>
/// Esforços automáticos da ligação com o pilar contínuo pelo nó. O pilar de 6 m passa pelo nó a 3 m, onde chega uma
/// viga rotulada com carga; a laje na cota do nó faz o cálculo dividir o pilar ali (sem laje o pilar inteiro não se
/// liga ao nó). Acima do nó o pilar é um balanço sem carga: os esforços logo depois do nó são nulos. Abaixo, sem carga
/// no trecho, o equilíbrio do pé dá N = −R_z da base (Hibbeler, Análise das Estruturas, 8ª ed., cap. 4, esforços pelo
/// método das seções).
/// </summary>
public class ContinuousColumnConnectionForcesTests
{
    [Fact]
    public void Continuous_column_gives_the_sections_before_and_after_the_node()
    {
        const double q = 10, l = 5;
        var steel = new Material("aço", 2e8, 0, 77e6);
        var section = new Section("s", 0.006, 1e-4, 1e-5, 1e-7);
        var model = new StructuralModel();
        var bottom = model.AddNode(1, 0, 0, 0);
        var top = model.AddNode(2, 0, 0, 6);
        var node = model.AddNode(3, 0, 0, 3);
        var far = model.AddNode(4, l, 0, 3);
        model.AddMember(new Member(1, bottom, top, section, steel));
        var beam = model.AddMember(new Member(2, node, far, section, steel) { ConnectionAtStart = EndConnection.Pinned });
        model.AddSupport(Support.Fixed(bottom));
        model.AddSupport(Support.Pinned(far));
        model.AddSupport(Support.Pinned(model.AddNode(5, l, 1, 3)));
        model.AddSupport(Support.Pinned(model.AddNode(6, 0, 1, 3)));
        var thin = new Material("fina", 2e2, 0, 77);
        model.SetPlate(new Plate(1, [new Vector3(0, 0, 3), new Vector3(l, 0, 3), new Vector3(l, 1, 3), new Vector3(0, 1, 3)], 0.01, thin, 0.5));
        var load = new LoadCase("q").Add(new MemberUniformLoad(beam, LoadDirection.GlobalZ, -q));
        model.AddLoadCase(load);
        model.AddCombination(new LoadCombination("ELU", [(load, 1.0)]));
        var bolts = new BoltGroup(0.016, "ASTM F3125 A325", 3, 1, 0.07, 0, 0.035, 0.035);
        var c = new ShearPlateConnection(1, 3, 1, 2, SupportFace.ColumnFlange, new ConnectionPlate(0.0095, 0.09, 0.21, "ASTM A36"), bolts, new FilletWeld(0.006, 0.21, 485e3));
        model.Connections = [c];

        var set = AnalysisRunner.Run(ModelBridge.FromModel(model), 1, TestContext.Current.CancellationToken);
        Assert.False(set.HasErrors);
        var all = ConnectionForces.At(model, new ResultDesignForces(set), c, ForceFilter.All);

        var column = Assert.Single(all, e => e.Member == 1);
        var after = Assert.IsType<Reacao.Codes.Design.SectionForces>(column.After);
        var baseReaction = ((CombinedResult)set.States.First(s => s.Name == "ELU").State!).Reaction(1);
        Assert.True(baseReaction.Fz > 1); // a viga desce carga pelo pilar
        Assert.Equal(-baseReaction.Fz, column.Forces.N, 6);
        foreach (var v in new[] { after.N, after.Vy, after.Vz, after.T, after.My, after.Mz })
            Assert.Equal(0, v, 6);
        Assert.Null(Assert.Single(all, e => e.Member == 2).After);
    }
}
