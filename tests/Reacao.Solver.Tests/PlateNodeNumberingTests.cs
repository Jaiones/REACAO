using Reacao.Core.Model;
using Reacao.Core.Preprocessing;
using Xunit;
using static Reacao.Solver.Tests.TestModels;

namespace Reacao.Solver.Tests;

/// <summary>
/// Numeração estável dos nós da malha das placas (pedido do consolidador): a placa n fica com os nós
/// n·100 000 + 1 em diante, como os elementos, e mudar a malha de uma placa não renumera os nós das outras.
/// </summary>
public class PlateNodeNumberingTests
{
    private static StructuralModel TwoPlates(double meshOfFirst)
    {
        var model = new StructuralModel();
        model.AddNode(1, 0, 0, 0);
        Vector3[] Square(double x0) => [new(x0, 0, 0), new(x0 + 2, 0, 0), new(x0 + 2, 2, 0), new(x0, 2, 0)];
        model.SetPlate(new Plate(1, Square(0), 0.1, Steel3D, meshOfFirst));
        model.SetPlate(new Plate(2, Square(5), 0.1, Steel3D, 0.5));
        return model;
    }

    private static Dictionary<int, (double, double, double)> NodesOf(StructuralModel analysis, int plate) => analysis.Nodes
        .Where(n => n.Id / AnalysisModel.PlateShellBlock == plate).ToDictionary(n => n.Id, n => (n.X, n.Y, n.Z));

    [Fact]
    public void Nos_da_malha_ficam_na_faixa_da_placa_e_nao_mudam_com_a_malha_da_outra()
    {
        var coarse = AnalysisModel.Build(TwoPlates(1.0)).Model;
        var fine = AnalysisModel.Build(TwoPlates(0.25)).Model;

        // O nó do usuário (canto da placa 1) é reaproveitado e fica com o número dele.
        Assert.Contains(coarse.Nodes, n => n.Id == 1);
        Assert.All(coarse.Nodes.Where(n => n.Id != 1), n => Assert.InRange(n.Id / AnalysisModel.PlateShellBlock, 1, 2));
        Assert.Equal(25, NodesOf(coarse, 2).Count);
        Assert.Equal(NodesOf(coarse, 2), NodesOf(fine, 2));
        Assert.NotEqual(NodesOf(coarse, 1).Count, NodesOf(fine, 1).Count);
        Assert.All(coarse.Shells, s => Assert.All(s.Nodes, n => Assert.Same(n, coarse.GetNode(n.Id))));
    }
}
