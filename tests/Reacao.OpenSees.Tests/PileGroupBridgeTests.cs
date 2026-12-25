using Reacao.Core.IO;
using Reacao.Core.Model;
using Reacao.OpenSees;
using Xunit;

namespace Reacao.OpenSees.Tests;

/// <summary>
/// Estacas em grupo (ADR 0268): a rigidez cheia do grupo vira molas entre nós e terrenos no OpenSees. Deslocamentos,
/// reação de cada estaca e esforços. Outro modelo: REACAO_OPENSEES_RADIER com o caminho de um .reacao.
/// </summary>
[Trait("Category", OpenSeesAvailability.Category)]
public class PileGroupBridgeTests(ITestOutputHelper output) : BridgeTestBase(output)
{
    /// <summary>Radier de 6 x 4 m e 0,6 m de espessura (cascas de 1 m) sobre 6 estacas, com pilar excêntrico e recalque numa estaca.</summary>
    private static (StructuralModel Model, LoadCase[] Cases) Raft()
    {
        var m = new StructuralModel();
        var concrete = new Material("C30", 26.8e6, 25, 11.2e6);
        for (var j = 0; j <= 4; j++)
            for (var i = 0; i <= 6; i++) m.AddNode(1 + i + 7 * j, i, j, 0);
        for (var j = 0; j < 4; j++)
            for (var i = 0; i < 6; i++)
            {
                var a = 1 + i + 7 * j;
                m.AddShell(new ShellElement(1 + i + 6 * j, m.GetNode(a), m.GetNode(a + 1), m.GetNode(a + 8), m.GetNode(a + 7), 0.6, concrete));
            }

        int[] piles = [9, 11, 13, 23, 25, 27];
        foreach (var id in piles) m.AddSupport(new Support(m.GetNode(id), [false, false, false, false, false, false], [2e4, 2e4, 2e5, 0, 0, 0]));
        m.PileGroups = [new PileGroup(1, piles, 0.4, 17.5, 0.78)];
        var column = m.AddNode(100, 2, 2, 5);
        m.AddMember(new Member(1, m.GetNode(17), column, new Section("pilar", 0.16, 2.1e-3, 2.1e-3, 3.6e-3), concrete));
        var load = m.AddLoadCase(new LoadCase("pilar"));
        load.Add(new NodalLoad(column, 40, 15, -1500));
        var settlement = m.AddLoadCase(new LoadCase("recalque"));
        settlement.Add(new NodalLoad(column, 1, 1, -10));
        settlement.Add(new SupportDisplacement(m.GetNode(9), Uz: -0.01));
        settlement.Add(new SupportDisplacement(m.GetNode(27), Uz: -0.004));
        return (m, [load, settlement]);
    }

    [Fact]
    public async Task Radier_sobre_estacas_em_grupo()
    {
        var path = Environment.GetEnvironmentVariable("REACAO_OPENSEES_RADIER");
        var (model, cases) = path is null ? Raft() : (ModelFile.FromJson(File.ReadAllText(path)), []);
        if (path is not null) cases = model.Combinations.Take(4).Select(LoadCase.FromCombination).ToArray();
        // 5e-5 por causa da rotação em torno da normal da casca, que cada programa estabiliza a seu modo; o resto fica em 1e-7.
        var report = await AssertAgreesAsync(model, cases.Select(c => (EngineAnalysis)new StaticAnalysis(c)).ToArray(), 5e-5);
        Assert.All(report.Summaries.Where(s => s.Quantity is ComparedQuantity.Translation or ComparedQuantity.ReactionForce), s => Assert.InRange(s.MaxRelativeDifference, 0, 1e-7));
    }
}
