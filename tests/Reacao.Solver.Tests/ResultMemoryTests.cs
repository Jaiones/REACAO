using System.Reflection;
using Reacao.Core.Model;
using Xunit;

namespace Reacao.Solver.Tests;

/// <summary>
/// O resultado não pode segurar as variáveis do cálculo: com as 112 combinações de um prédio na memória, a função da força
/// nodal dos sólidos guardava matrizes e rigidezes (110 MB por combinação) e o P-Delta ficava sem memória.
/// </summary>
public sealed class ResultMemoryTests
{
    [Fact]
    public void Result_without_solids_keeps_no_function()
    {
        var model = new StructuralModel();
        var (a, b) = (model.AddNode(1, 0, 0, 0), model.AddNode(2, 0, 0, 3));
        model.AddMember(new Member(1, a, b, new Section("s", 1e-2, 1e-4, 1e-4, 1e-5), new Material("m", 2e8, 77, 7.7e7)));
        model.AddSupport(new Support(a, [true, true, true, true, true, true]));
        var load = new LoadCase("q");
        load.Add(new NodalLoad(b, Fx: 1, Fz: -10));

        Assert.Null(PDeltaAnalysis.Run(model, load).SolidNodeForce);
    }

    [Fact]
    public void Function_of_the_solids_captures_only_the_solids()
    {
        var model = new StructuralModel();
        var n = new[] { (0, 0, 0), (1, 0, 0), (1, 1, 0), (0, 1, 0), (0, 0, 1), (1, 0, 1), (1, 1, 1), (0, 1, 1) }
            .Select((p, i) => model.AddNode(i + 1, p.Item1, p.Item2, p.Item3)).ToArray();
        model.AddSolid(new SolidElement(1, n, new Material("m", 2e7, 25, 8e6)));
        foreach (var node in n.Take(4))
            model.AddSupport(new Support(node, [true, true, true, false, false, false]));
        var load = new LoadCase("q");
        load.Add(new NodalLoad(n[4], Fz: -10));

        var force = LinearStaticAnalysis.Run(model, load).SolidNodeForce!;
        Assert.Equal(24, force(1).Length);
        Assert.InRange(force.Target!.GetType().GetFields(BindingFlags.Instance | BindingFlags.Public | BindingFlags.NonPublic).Length, 1, 4);
    }
}
