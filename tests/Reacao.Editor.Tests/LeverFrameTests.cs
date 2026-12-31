using Reacao.Codes.Concrete.Foundations;
using Reacao.Core.Model;
using Reacao.Editor.Document;
using Reacao.Editor.Results;
using Xunit;

namespace Reacao.Editor.Tests;

public sealed class LeverFrameTests
{
    [Fact]
    public void Hand_frame_of_the_lever_beam_matches_the_analysis()
    {
        // Viga alavanca 25 × 40 apoiada no centro da sapata (x = 0) e no pilar interno (x = 6), balanço de 0,30 m até o eixo do pilar de
        // divisa 20 × 20 de 3 m, engastado nela e, no topo, livre só para descer; N = 300 kN no topo.
        var m = new StructuralModel();
        var c30 = new Material("C30", 27e6, 0, 27e6 / 2.4);
        var (tip, center, inner, top) = (m.AddNode(1, -0.30, 0, 0), m.AddNode(2, 0, 0, 0), m.AddNode(3, 6, 0, 0), m.AddNode(4, -0.30, 0, 3));
        m.AddSupport(new Support(tip, [true, true, false, true, false, true]));
        m.AddSupport(new Support(center, [false, true, true, true, false, true]));
        m.AddSupport(new Support(inner, [false, true, true, true, false, true]));
        m.AddSupport(new Support(top, [true, true, false, true, true, true]));
        var (lever, column) = (Rectangle(0.25, 0.40), Rectangle(0.20, 0.20));
        m.AddMember(new Member(1, tip, center, lever, c30));
        m.AddMember(new Member(2, center, inner, lever, c30));
        m.AddMember(new Member(3, tip, top, column, c30));
        var g = new LoadCase("G");
        g.Add(new NodalLoad(top, Fz: -300));
        m.AddLoadCase(g);
        m.AddCombination(new LoadCombination("ELU", [(g, 1.0)]) { Kind = CombinationKind.UltimateNormal });
        var forces = new ResultDesignForces(AnalysisRunner.Run(ModelBridge.FromModel(m), 1, TestContext.Current.CancellationToken));
        var foot = forces.ForcesAt(3, "ELU", 0)!;

        var e = c30.ElasticModulus;
        var (moment, thrust) = AssociatedFootings.LeverFrame(300, 0.30, 6.30, e * 0.25 * Math.Pow(0.40, 3) / 12, e * Math.Pow(0.20, 4) / 12, 3);
        Assert.Equal(1, Math.Max(Math.Abs(foot.My), Math.Abs(foot.Mz)) / moment, 0.02);
        Assert.Equal(1, Math.Max(Math.Abs(foot.Vy), Math.Abs(foot.Vz)) / thrust, 0.02);
    }

    private static Section Rectangle(double b, double h) => new($"{b}x{h}", b * h, b * h * h * h / 12, h * b * b * b / 12, 0.2 * b * b * b * h);
}
