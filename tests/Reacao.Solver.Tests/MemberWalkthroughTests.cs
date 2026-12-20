using Reacao.Core.Model;

namespace Reacao.Solver.Tests;

/// <summary>
/// Barra de exemplo da apostila (ADR 0019, item 4.3): os números saem do resultado do motor e fecham
/// f = k_c·u + f_0. Balanço de 2 m com força P na ponta: flecha P·L³/(3EI), cortante P e momento P·L no engaste
/// (Gere e Goodno, Mecânica dos Materiais, 7ª ed., Tabela G-1, caso 4).
/// </summary>
public class MemberWalkthroughTests
{
    [Fact]
    public void Cantilever_walkthrough_closes_on_the_engine_numbers()
    {
        const double l = 2, p = 10, e = 200e6, i = 1e-5;
        var model = StructuralModel.Plane();
        var a = model.AddPlaneNode(1, 0, 0);
        var b = model.AddPlaneNode(2, l, 0);
        model.AddMember(new Member(1, a, b, Section.Plane("ret", 1e-3, i), new Material("aço", e)));
        model.AddSupport(Support.Fixed(a));
        var load = model.AddLoadCase(new LoadCase("P").Add(new NodalLoad(b, Fz: -p)));
        var result = LinearStaticAnalysis.Run(model, load);

        var w = MemberWalkthroughBuilder.Explain(model, result, 1);

        Assert.Equal(l, w.Length, 12);
        Assert.Equal(p * l * l * l / (3 * e * i), Math.Abs(w.LocalDisplacements[8]), 9);
        Assert.Equal(p, Math.Abs(w.EndForces[2]), 6);
        Assert.Equal(p * l, Math.Abs(w.EndForces[4]), 6);
        Assert.All(w.FixedEndForces, f => Assert.Equal(0, f, 6));
        Assert.False(w.HasReleases);
        Assert.All(w.AppliedLoads.Select((x, k) => x + w.Reactions[k]), r => Assert.Equal(0, r, 6));
        for (var k = 0; k < 12; k++)
        {
            Assert.Equal(w.EndForces[k], w.ElasticForces[k] + w.FixedEndForces[k], 9);
        }
    }
}
