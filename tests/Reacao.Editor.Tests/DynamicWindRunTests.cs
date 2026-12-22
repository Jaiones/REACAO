using Reacao.Codes.Nbr;
using Reacao.Codes.Wind;
using Reacao.Core.Model;
using Reacao.Editor.Document;
using Reacao.Editor.Results;
using Reacao.Solver;
using Xunit;

namespace Reacao.Editor.Tests;

// Vento dinâmico pela tela (NBR 6123:2023, 9.4, método discreto do DynamicWind do #808): a torre de 10 pavimentos do teste
// Caso_dinamico_com_os_modos_do_motor, com as massas de 20 t vindas de um caso permanente (P = 20·g por nó), dá o mesmo
// caso que a chamada direta com as massas e o modo da modal.
public class DynamicWindRunTests
{
    [Fact]
    public void Masses_from_the_permanent_case_give_the_same_case_as_the_direct_call()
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
            dead.Add(new NodalLoad(n, Fz: -20 * g));
        m.AddLoadCase(dead);

        var run = DynamicWindRun.Run(ModelBridge.FromModel(m), 0, 40, 1, 1, TerrainCategory.III, 0.01, 1.2, width: 10,
            cancellationToken: TestContext.Current.CancellationToken);

        var masses = nodes.Skip(1).Select(n => new NodalMass(n, 20)).ToList();
        var mode = ModalAnalysis.Run(m, 2, new ModalOptions { MaterialMass = false, NodalMasses = masses }).Modes.First(md => md.MassRatio[0] > 0.5);
        var direct = new DynamicWind(Nbr6123.Edition2023).AlongWindCase(m, 0, masses.ToDictionary(x => x.Node.Id, x => x.Mass),
            mode.Shape.ToDictionary(kv => kv.Key, kv => kv.Value.Ux), mode.Frequency, 40, 1, 1, TerrainCategory.III, 0.01, 1.2, width: 10);

        Assert.Equal(mode.Frequency, run.Frequency, 6);
        Assert.Equal(direct.Xi, run.Wind.Xi, 6);
        Assert.Equal(direct.Case.NodalLoads.Sum(l => l.Fx), run.Wind.Case.NodalLoads.Sum(l => l.Fx), 4);
        Assert.Equal(10, run.Wind.Levels.Count);
        Assert.Equal(LoadNature.Wind, run.Wind.Case.Nature);
    }
}
