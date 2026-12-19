using Reacao.Core.Model;
using Reacao.Editor.Results;
using Reacao.Solver;
using Xunit;

namespace Reacao.Editor.Tests;

// 7.1c: mapa de cores das cascas. Faixa em balanço de 4 m × 1 m em quatro cascas, engastada em x = 0, com 10 kN para
// baixo na ponta: pela estática, o momento por metro no centro de cada casca é M = P·(L − x)/b (Beer et al., Mecânica dos
// Materiais, 7. ed., 2015, cap. 5, viga em balanço); a placa não restringe o giro lateral, então vale a viga.
public sealed class ShellMapsTests
{
    private static (StructuralModel Model, ResultState State) Strip()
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
        return (m, new ResultState("P", ResultKind.Case, LinearStaticAnalysis.Run(m, lc)));
    }

    [Fact]
    public void Moment_map_follows_statics_and_scale_spans_the_values()
    {
        var (model, state) = Strip();
        var map = ShellMaps.Build(model, state, ShellMapQuantity.Mx)!;
        Assert.Equal(4, map.Faces.Count);
        foreach (var f in map.Faces)
        {
            var xc = f.Corners.Average(c => c.X);
            Assert.Equal(10 * (4 - xc), Math.Abs(f.Value), 0.03 * 10 * (4 - xc));
        }

        Assert.Equal(map.Faces.Min(f => f.Value), map.Min);
        Assert.Equal(map.Faces.Max(f => f.Value), map.Max);
        Assert.Equal(0, map.Fraction(map.Min));
        Assert.Equal(1, map.Fraction(map.Max));
    }

    [Fact]
    public void Displacement_map_averages_the_nodes_and_grows_to_the_tip()
    {
        var (model, state) = Strip();
        var map = ShellMaps.Build(model, state, ShellMapQuantity.Displacement)!;
        var tip = map.Faces.Single(f => f.ShellId == 4);
        var expected = new[] { 7, 8, 9, 10 }.Average(n => Math.Abs(state.State!.Displacement(n).Uz));
        Assert.Equal(expected, tip.Value, 9);
        Assert.Equal(tip.Value, map.Max);
        Assert.Null(ShellMaps.Build(model, state, ShellMapQuantity.None));
    }
}
