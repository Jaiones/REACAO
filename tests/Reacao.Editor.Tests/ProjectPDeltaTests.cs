using Reacao.Core.Model;
using Reacao.Editor.Assistant;
using Reacao.Editor.Document;
using Reacao.Editor.Results;
using Xunit;

namespace Reacao.Editor.Tests;

/// <summary>
/// Projeto com P-Delta ligado (<see cref="PDeltaSettings.Enabled"/>): todo cálculo que não diz o contrário segue o projeto. O
/// memorial e as verificações do assistente saíam em 1ª ordem (prédio de Paiva da v1.0, γz 1,104 em vez de 1,119).
/// </summary>
public sealed class ProjectPDeltaTests
{
    /// <summary>Pilar em balanço de 4 m com P = 0,5·P_cr e H no topo: δ = H·(tan kL − kL)/(P·k), k = √(P/EI) (Timoshenko e
    /// Gere, Theory of Elastic Stability, 2ª ed., art. 1.11), contra H·L³/(3·EI) em 1ª ordem.</summary>
    private static (ModelDocument Document, double First, double Second) Cantilever()
    {
        var m = new StructuralModel();
        var bottom = m.AddNode(1, 0, 0, 0);
        var top = m.AddNode(2, 0, 0, 4);
        m.AddMember(new Member(1, bottom, top, new Section("tubo", 1.9e-3, 0.9e-6, 0.9e-6, 1.8e-6), SampleModels.Steel));
        m.AddSupport(Support.Fixed(bottom));
        var ei = 200e6 * 0.9e-6;
        var p = 0.5 * Math.PI * Math.PI * ei / (4 * 16);
        var g = m.AddLoadCase(new LoadCase("G"));
        g.Add(new NodalLoad(top, Fz: -p));
        var h = m.AddLoadCase(new LoadCase("H"));
        h.Add(new NodalLoad(top, Fx: 1));
        m.AddCombination("ELU-N 1", (g, 1.0), (h, 1.0));
        var k = Math.Sqrt(p / ei);
        return (ModelBridge.FromModel(m), 64 / (3 * ei), (Math.Tan(4 * k) - 4 * k) / (p * k));
    }

    private static ModelDocument On(ModelDocument d) =>
        d with { Analysis = d.Analysis with { PDelta = d.Analysis.PDelta with { Enabled = true } } };

    private static double Ux(ResultSet set) => set.States.First(s => s.Kind == ResultKind.Combination).State!.Displacement(2).Ux;

    [Fact]
    public void O_calculo_segue_o_projeto_e_o_pedido_explicito_vence()
    {
        var (d, first, second) = Cantilever();
        var cancel = TestContext.Current.CancellationToken;
        Assert.Equal(first, Ux(AnalysisRunner.Run(d, 0, cancel)), first * 0.01);
        var set = AnalysisRunner.Run(On(d), 0, cancel);
        Assert.True(set.SecondOrder);
        Assert.Equal(second, Ux(set), second * 0.01);
        Assert.Equal(first, Ux(AnalysisRunner.Run(On(d), 0, cancel, secondOrder: false)), first * 0.01);
    }

    [Fact]
    public void O_assistente_le_o_projeto_em_segunda_ordem()
    {
        var (d, _, second) = Cantilever();
        var set = AssistantReports.Analyze(On(d));
        Assert.True(set.SecondOrder);
        Assert.Equal(second, Ux(set), second * 0.01);
    }
}
