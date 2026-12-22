using Reacao.Codes.Nbr;
using Reacao.Codes.Wind;
using Reacao.Core.Model;
using Reacao.Editor.Document;
using Reacao.Editor.Results;
using Reacao.Solver;
using Xunit;

namespace Reacao.Editor.Tests;

// Conforto humano pela tela do vento dinâmico (NBR 6123:2023, 9.6): na torre de DynamicWindRunTests (f1 ≈ 0,3 Hz), u é o
// deslocamento do topo só com a parcela flutuante do vento de 1 ano (S3 = 0,54), a = 4π²·f²·u e os limites da Figura 26
// (DynamicWind.ComfortLimit, conferido em WindComfortTests). A parcela flutuante com S3 = 0,54 desloca menos que o caso
// inteiro (média + flutuante) com S3 = 1.
public class DynamicWindComfortTests
{
    [Fact]
    public void Comfort_uses_the_fluctuating_top_displacement_of_the_one_year_wind()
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

        var comfort = Assert.IsType<WindComfort>(run.Comfort);
        Assert.InRange(run.Frequency, 0.06, 1.0);
        Assert.Equal(DynamicWind.ComfortAcceleration(run.Frequency, comfort.Displacement), comfort.Acceleration, 12);
        Assert.Equal(DynamicWind.ComfortLimit(run.Frequency, residential: false), comfort.OfficeLimit, 12);
        Assert.Equal(DynamicWind.ComfortLimit(run.Frequency, residential: true), comfort.ResidentialLimit, 12);
        var whole = new LoadCase("inteiro");
        foreach (var l in run.Wind.Case.NodalLoads)
            whole.Add(new NodalLoad(m.GetNode(l.Node.Id), Fx: l.Fx, Fy: l.Fy));
        var full = LinearStaticAnalysis.Run(m, whole).Displacement(11).Ux;
        Assert.InRange(comfort.Displacement, 1e-9, Math.Abs(full));
    }
}
