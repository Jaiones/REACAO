using Reacao.Codes.Nbr;
using Reacao.Codes.Wind;
using Reacao.Core.Model;
using Reacao.Editor.Document;
using Reacao.Editor.Results;
using Reacao.Solver;
using Xunit;

namespace Reacao.Editor.Tests;

// 2º modo do vento dinâmico pela tela (NBR 6123:2023, 9.4, ξ2 = ξ2*·C2): na torre de 10 pavimentos de DynamicWindRunTests, com 30 t
// por pavimento para o 2º modo cair nas curvas da norma, o
// 2º modo de flexão em x é o seguinte com massa em x; a tela dá o mesmo caso que a chamada direta com mode: 2.
public class DynamicWindSecondModeTests
{
    [Fact]
    public void Second_bending_mode_gives_the_same_case_as_the_direct_call()
    {
        const double g = 9.80665;
        var m = new StructuralModel();
        var steel = new Material("aço", 2.0e8, 78.5, 7.7e7, 1.2e-5, 7.85);
        var section = new Section("pilar", 0.1, 8e-3, 8e-3, 1.6e-2);
        var nodes = Enumerable.Range(0, 11).Select(k => m.AddNode(k + 1, 0, 0, 3.0 * k)).ToList();
        for (var k = 0; k < 10; k++)
            m.AddMember(new Member(k + 1, nodes[k], nodes[k + 1], section, steel));
        m.AddSupport(Support.Fixed(nodes[0]));
        var dead = new LoadCase("G") { Nature = LoadNature.Permanent };
        foreach (var n in nodes.Skip(1))
            dead.Add(new NodalLoad(n, Fz: -30 * g));
        m.AddLoadCase(dead);

        var run = DynamicWindRun.Run(ModelBridge.FromModel(m), 0, 40, 1, 1, TerrainCategory.III, 0.01, 1.2, width: 10,
            cancellationToken: TestContext.Current.CancellationToken);

        var masses = nodes.Skip(1).Select(n => new NodalMass(n, 30)).ToList();
        var inX = ModalAnalysis.Run(m, 12, new ModalOptions { MaterialMass = false, NodalMasses = masses }).Modes
            .Where(md => md.MassRatio[0] >= 0.01).OrderBy(md => md.Frequency).ToList();
        var second = inX[1];
        var direct = new DynamicWind(Nbr6123.Edition2023).AlongWindCase(m, 0, masses.ToDictionary(x => x.Node.Id, x => x.Mass),
            second.Shape.ToDictionary(kv => kv.Key, kv => kv.Value.Ux), second.Frequency, 40, 1, 1, TerrainCategory.III, 0.01, 1.2, width: 10, mode: 2);

        var s = Assert.IsType<DynamicWindRunResult>(run.Second);
        Assert.Equal(second.Frequency, s.Frequency, 6);
        Assert.True(s.Frequency > 5 * run.Frequency); // balanço: f2/f1 ≈ 6,3
        Assert.Equal(direct.Xi, s.Wind.Xi, 6);
        Assert.Equal(direct.Case.NodalLoads.Sum(l => l.Fx), s.Wind.Case.NodalLoads.Sum(l => l.Fx), 4);
        Assert.Contains("2º modo", s.Wind.Case.Name, StringComparison.Ordinal);
        Assert.Null(s.Second);
    }
}
