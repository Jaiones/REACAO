using Reacao.Core.Model;
using Reacao.Editor.Results;
using Reacao.Solver;
using Xunit;

namespace Reacao.Editor.Tests;

// Tensão normal nas faces das cascas: a faixa em balanço de ShellMapsTests (4 m × 1 m, t = 0,2 m, 10 kN para baixo na
// ponta) tem M = P·(L − x)/b e σ = ±6·M/t² (Beer et al., Mecânica dos Materiais, 7. ed., 2015, cap. 4); no balanço a
// face de cima (+z) é tracionada. A escala é simétrica em torno de zero.
public sealed class ShellStressMapsTests
{
    [Fact]
    public void Face_stresses_follow_the_cantilever_and_the_scale_is_symmetric()
    {
        var m = new StructuralModel();
        var concrete = new Material("C30", 27e6, 0, 11.25e6);
        for (var i = 0; i <= 4; i++)
        {
            m.AddNode(2 * i + 1, i, 0, 0);
            m.AddNode(2 * i + 2, i, 1, 0);
        }

        for (var i = 0; i < 4; i++)
            m.AddShell(new ShellElement(i + 1, m.GetNode(2 * i + 1), m.GetNode(2 * i + 3), m.GetNode(2 * i + 4), m.GetNode(2 * i + 2), 0.2, concrete));
        foreach (var id in new[] { 1, 2 })
            m.AddSupport(new Support(m.GetNode(id), [true, true, true, true, true, true]));
        var lc = new LoadCase("P");
        lc.Add(new NodalLoad(m.GetNode(9), Fz: -5));
        lc.Add(new NodalLoad(m.GetNode(10), Fz: -5));
        m.AddLoadCase(lc);
        var state = new ResultState("P", ResultKind.Case, LinearStaticAnalysis.Run(m, lc));

        var top = ShellMaps.Build(m, state, ShellMapQuantity.SxTop)!;
        var bottom = ShellMaps.Build(m, state, ShellMapQuantity.SxBottom)!;
        foreach (var f in top.Faces)
        {
            var expected = 6 * 10 * (4 - f.Corners.Average(c => c.X)) / 0.04;
            Assert.Equal(expected, f.Value, 0.03 * expected);
            Assert.Equal(-f.Value, bottom.Faces.Single(b => b.ShellId == f.ShellId).Value, 1e-6 * expected);
        }

        Assert.Equal(-top.Max, top.Min);
        Assert.Equal(top.Faces.Max(f => f.Value), top.Max);
        Assert.Equal(Scene.ColorScale.Diverging(1), top.Color(top.Max));
        Assert.Equal(Scene.ColorScale.Diverging(0), top.Color(0));
        Assert.Equal("kPa", ShellMaps.Unit(ShellMapQuantity.SyBottom));
    }
}
