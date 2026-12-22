using Reacao.Core.Model;
using Reacao.Editor.Document;
using Reacao.Editor.Results;
using Xunit;

namespace Reacao.Editor.Tests;

// Resumo do cálculo para a comparação com o anterior: balanço de 4 m com P = 10 kN na ponta, δ = PL³/(3EI)
// (Hibbeler, Resistência dos Materiais, 7. ed., 2010, tabela do Apêndice C); massa = γ·A·L/g.
public class RunSummaryTests
{
    [Fact]
    public void Largest_displacement_is_the_cantilever_tip_and_mass_is_gamma_A_L_over_g()
    {
        const double l = 4, p = 10, e = 2e8, i = 1e-4, a = 0.006, gamma = 77;
        var model = new StructuralModel();
        var fixedEnd = model.AddNode(1, 0, 0, 0);
        var tip = model.AddNode(2, l, 0, 0);
        model.AddMember(new Member(1, fixedEnd, tip, new Section("s", a, i, i, 2 * i), new Material("aço", e, gamma, 7.7e7)));
        model.AddSupport(Support.Fixed(fixedEnd));
        var load = new LoadCase("P").Add(new NodalLoad(tip, 0, 0, -p, 0, 0, 0));
        model.AddLoadCase(load);
        model.AddCombination(new LoadCombination("ELU", [(load, 1.0)]));
        var document = ModelBridge.FromModel(model);

        var run = RunSummary.Of(AnalysisRunner.Run(document, 1, TestContext.Current.CancellationToken), document, cancellationToken: TestContext.Current.CancellationToken)!;

        Assert.Equal(p * l * l * l / (3 * e * i), run.MaxDisplacement, 6);
        Assert.Equal((0, 2), (run.Member, run.Node)); // ponta do balanço: o nó 2
        Assert.Equal("P", run.State); // caso e combinação iguais: vale o primeiro
        Assert.Equal(gamma * a * l / 9.80665 * 1000, run.Mass, 6);
        Assert.Null(run.MaxUtilization);

        // Biapoiada com carga distribuída: os nós não se movem; o máximo é no meio do vão, 5qL⁴/(384EI) (mesma fonte).
        var beam = new StructuralModel();
        var s1 = beam.AddNode(1, 0, 0, 0);
        var s2 = beam.AddNode(2, l, 0, 0);
        var span = beam.AddMember(new Member(1, s1, s2, new Section("s", a, i, i, 2 * i), new Material("aço", e, gamma, 7.7e7)));
        beam.AddSupport(Support.Pinned(s1));
        beam.AddSupport(new Support(s2, [false, true, true, true, false, false]));
        var q = new LoadCase("q").Add(new MemberUniformLoad(span, LoadDirection.GlobalZ, -p));
        beam.AddLoadCase(q);
        var doc = ModelBridge.FromModel(beam);
        var mid = RunSummary.Of(AnalysisRunner.Run(doc, 1, TestContext.Current.CancellationToken), doc, cancellationToken: TestContext.Current.CancellationToken)!;
        Assert.Equal(5 * p * l * l * l * l / (384 * e * i), mid.MaxDisplacement, 6);
        Assert.Equal(1, mid.Member);
    }
}
