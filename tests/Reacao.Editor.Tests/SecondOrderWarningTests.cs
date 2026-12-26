using System.Globalization;
using Reacao.Core.Model;
using Reacao.Editor.Document;
using Reacao.Editor.Results;
using Xunit;

namespace Reacao.Editor.Tests;

// Aço calculado só em 1ª ordem com deslocabilidade média ou grande (NBR 8800:2024, 4.10.4) avisa, em vez de seguir calado.
// Pórtico de um andar com pilares engastados (h = 4 m, vão 6 m), P em cada topo e H = 10 kN no topo esquerdo. Sem laje,
// vale o maior deslocamento entre os topos dos pilares, e o andar é pórtico (R_s = 1 − 0,15 = 0,85, C.2.3):
// B2 = 1 / (1 − u/h · 2P / (H · R_s)), a estimativa de u₂/u₁ que a P-Delta confirma.
public sealed class SecondOrderWarningTests
{
    private static ModelDocument Portal(double p)
    {
        var m = new StructuralModel();
        var steel = new Material("aço", 200e6, 0, 77e6) { Kind = MaterialKind.Steel };
        var section = new Section("pilar", 0.01, 2e-5, 2e-5, 1e-6);
        m.AddNode(1, 0, 0, 0);
        m.AddNode(2, 6, 0, 0);
        m.AddNode(3, 0, 0, 4);
        m.AddNode(4, 6, 0, 4);
        var id = 1;
        foreach (var (a, b) in new[] { (1, 3), (2, 4), (3, 4) })
            m.AddMember(new Member(id++, m.GetNode(a), m.GetNode(b), section, steel));
        m.AddSupport(new Support(m.GetNode(1), [true, true, true, true, true, true]));
        m.AddSupport(new Support(m.GetNode(2), [true, true, true, true, true, true]));
        var lc = new LoadCase("F");
        lc.Add(new NodalLoad(m.GetNode(3), Fz: -p));
        lc.Add(new NodalLoad(m.GetNode(4), Fz: -p));
        lc.Add(new NodalLoad(m.GetNode(3), Fx: 10));
        m.AddLoadCase(lc);
        m.AddCombination("ELU", (lc, 1.0));
        return ModelBridge.FromModel(m);
    }

    [Fact]
    public void Linear_steel_frame_with_medium_sway_warns_with_the_hand_B2()
    {
        var set = AnalysisRunner.Run(Portal(300), 1, TestContext.Current.CancellationToken);
        var warning = Assert.Single(set.Messages, m => m.Code == "SEGUNDA_ORDEM_NECESSARIA");
        Assert.Equal(MessageSeverity.Warning, warning.Severity);

        // u₂/u₁ medido pela P-Delta no topo que mais anda; o B2 à mão (C.2.3) é a estimativa dele.
        var second = AnalysisRunner.Run(Portal(300), 1, TestContext.Current.CancellationToken, secondOrder: true);
        double Ux(ResultSet r) => r.States.Single(s => s.Name == "ELU").State!.Displacement(3).Ux;
        var ratio = Ux(second) / Ux(set);
        var u = Math.Max(set.States.Single(s => s.Name == "ELU").State!.Displacement(3).Ux, set.States.Single(s => s.Name == "ELU").State!.Displacement(4).Ux);
        var b2 = 1 / (1 - u / 4 * 600 / (10 * 0.85));
        Assert.InRange(ratio, 1.10, 1.40); // média deslocabilidade
        Assert.Equal(b2, ratio, 0.05 * b2);
        Assert.Contains("média", warning.Text);
        Assert.Contains("u₂/u₁ chega a " + ratio.ToString("0.00", CultureInfo.GetCultureInfo("pt-BR")), warning.Text);
        Assert.Contains("\"ELU\"", warning.Text);
    }

    [Fact]
    public void Small_sway_or_second_order_runs_stay_quiet()
    {
        Assert.DoesNotContain(AnalysisRunner.Run(Portal(20), 1, TestContext.Current.CancellationToken).Messages, m => m.Code == "SEGUNDA_ORDEM_NECESSARIA");
        Assert.DoesNotContain(AnalysisRunner.Run(Portal(300), 1, TestContext.Current.CancellationToken, secondOrder: true).Messages, m => m.Code == "SEGUNDA_ORDEM_NECESSARIA");
    }
}
