using System.Collections.Immutable;
using System.Globalization;
using Reacao.Codes.Stability;
using Reacao.Core.Model;
using Reacao.Editor.Document;
using Reacao.Editor.Results;
using Reacao.Solver;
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
        var second = PDeltaAnalysis.Run(set.Model!, LoadCase.FromCombination(set.Model!.Combinations[0]), TestContext.Current.CancellationToken);
        var ratio = second.Displacement(3).Ux / set.States.Single(s => s.Name == "ELU").State!.Displacement(3).Ux;
        var u = Math.Max(set.States.Single(s => s.Name == "ELU").State!.Displacement(3).Ux, set.States.Single(s => s.Name == "ELU").State!.Displacement(4).Ux);
        var b2 = 1 / (1 - u / 4 * 600 / (10 * 0.85));
        Assert.InRange(ratio, 1.10, 1.40); // média deslocabilidade
        Assert.Equal(b2, ratio, 0.05 * b2);
        Assert.Contains("média", warning.Text);
        Assert.Contains("u₂/u₁ chega a " + ratio.ToString("0.00", CultureInfo.GetCultureInfo("pt-BR")), warning.Text);
        Assert.Contains("\"ELU\"", warning.Text);
    }

    /// <summary>
    /// Média deslocabilidade: as últimas saem com EI e EA a 80 % (NBR 8800:2024, 4.10.7.1.2). Com t = 1 − u₁/u₂ da rigidez
    /// integral, o deslocamento passa a (u₁/0,8)/(1 − t/0,8), e u₂/u₁ do modelo reduzido, a 1/(1 − t/0,8), contra 1,13 e 1,55.
    /// A combinação de serviço fica com a rigidez integral.
    /// </summary>
    [Fact]
    public void Medium_sway_second_order_reduces_the_steel_stiffness_to_80_percent()
    {
        var doc = Portal(300);
        var service = doc.Combinations[0] with { Name = "ELS", Kind = CombinationKind.ServiceRare };
        doc = doc with { Combinations = doc.Combinations.Add(service) };
        var first = AnalysisRunner.Run(doc, 1, TestContext.Current.CancellationToken, secondOrder: false);
        var set = AnalysisRunner.Run(doc, 1, TestContext.Current.CancellationToken, secondOrder: true);
        Assert.NotNull(set.Reduced);
        Assert.Contains("média", Assert.Single(set.Messages, m => m.Code == "RIGIDEZ_REDUZIDA_80").Text);
        double Ux(ResultSet r, string name) => r.States.Single(s => s.Name == name).State!.Displacement(3).Ux;
        var (u1, whole, soft) = (Ux(first, "ELU"), Ux(set, "ELS"), Ux(set, "ELU"));
        var t = 1 - u1 / whole;
        Assert.Equal(u1 / 0.8 / (1 - t / 0.8), soft, 0.01 * soft);

        var sway = GlobalStability.Sway(StoreyBuilder.For(set, 0)("ELU", set.States.Single(s => s.Name == "ELU").State!)!.Drifts, withReducedStiffness: true);
        Assert.Equal(1 / (1 - t / 0.8), sway.Ratio, 0.01 * sway.Ratio);
        Assert.Equal(SwayClass.Medium, sway.Class);

        // Equilíbrio na posição deslocada: Σ dos momentos da base e do topo = H·h + 2P·u₂, maior que o da rigidez integral.
        double Base(string name) => new[] { 1, 2 }.Sum(n => Math.Abs(set.States.Single(s => s.Name == name).State!.Reaction(n).My));
        Assert.True(Base("ELU") > 1.02 * Base("ELS"));

        // Já reduzida à mão: nada a fazer, e sem reduzir duas vezes.
        var byHand = doc with { Members = doc.Members.ToImmutableSortedDictionary(m => m.Key, m => m.Value.WithModifiers(new(Axial: 0.8, BendingY: 0.8, BendingZ: 0.8))) };
        var manual = AnalysisRunner.Run(byHand, 1, TestContext.Current.CancellationToken, secondOrder: true);
        Assert.Null(manual.Reduced);
        Assert.Equal(soft, Ux(manual, "ELU"), 1e-6 * Math.Abs(soft));
    }

    /// <summary>
    /// Pórtico rotulado preso só por um X de tirantes: a carga vertical sozinha é mecanismo, e o u₁ vem da combinação inteira
    /// como caso único. Sem isso o B2 saía do deslocamento de 2ª ordem.
    /// </summary>
    [Fact]
    public void Tie_rods_measure_the_sway_against_the_whole_first_order_combination()
    {
        var m = ModelBridge.ToModel(Portal(300));
        for (var i = 1; i <= 2; i++)
            m.ReplaceMember(m.GetMember(i).WithConnections(EndConnection.Pinned, EndConnection.Pinned));
        var rod = new Section("tirante", 3e-4, 1e-8, 1e-8, 1e-8);
        m.AddMember(new Member(4, m.GetNode(1), m.GetNode(4), rod, m.GetMember(1).Material, MemberBehavior.Truss) { AxialLimit = AxialLimit.TensionOnly });
        m.AddMember(new Member(5, m.GetNode(2), m.GetNode(3), rod, m.GetMember(1).Material, MemberBehavior.Truss) { AxialLimit = AxialLimit.TensionOnly });
        foreach (var n in new[] { 3, 4 })
            m.AddSupport(new Support(m.GetNode(n), [false, true, false, true, false, true]));
        var set = AnalysisRunner.Run(ModelBridge.FromModel(m), 1, TestContext.Current.CancellationToken, secondOrder: true);
        var state = set.States.Single(s => s.Name == "ELU").State!;
        var first = CombinationAnalysis.RunAsSingleCase(set.Model!, set.Model!.Combinations[0]);
        // O andar anda com a viga, que encurta 0,7 % do deslocamento entre os dois topos.
        var drift = Assert.Single(StoreyBuilder.For(set, 0)("ELU", state)!.Drifts);
        Assert.Equal(first.Displacement(3).Ux, drift.Drift, 0.01 * first.Displacement(3).Ux);
        Assert.Equal(state.Displacement(3).Ux, drift.SecondOrderDrift!.Value, 0.01 * state.Displacement(3).Ux);
        Assert.Null(set.Reduced);
    }

    [Fact]
    public void Small_sway_or_second_order_runs_stay_quiet()
    {
        var small = AnalysisRunner.Run(Portal(20), 1, TestContext.Current.CancellationToken, secondOrder: true);
        Assert.Null(small.Reduced);
        Assert.DoesNotContain(small.Messages, m => m.Code == "RIGIDEZ_REDUZIDA_80");
        Assert.DoesNotContain(AnalysisRunner.Run(Portal(20), 1, TestContext.Current.CancellationToken).Messages, m => m.Code == "SEGUNDA_ORDEM_NECESSARIA");
        Assert.DoesNotContain(AnalysisRunner.Run(Portal(300), 1, TestContext.Current.CancellationToken, secondOrder: true).Messages, m => m.Code == "SEGUNDA_ORDEM_NECESSARIA");
    }
}
