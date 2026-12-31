using Reacao.Codes.Concrete;
using Reacao.Codes.Design;
using Reacao.Core.Model;
using Reacao.Editor.Document;
using Reacao.Editor.Results;
using Xunit;

namespace Reacao.Editor.Tests;

public sealed class ConcreteWindDriftTests
{
    [Theory]
    [InlineData(true)]
    [InlineData(false)]
    public void Only_the_wind_part_counts_against_table_13_3(bool frequent)
    {
        // Pilar 30 × 30 engastado na base, livre no topo a 6 m, com um pavimento a 3 m, vento F = 4 kN e uma força permanente no topo.
        // Balanço com carga na ponta (Gere e Goodno, Mecânica dos Materiais, 7. ed., 2010, tabela G-1): v = F·x²·(3L − x)/(6EI).
        // Limites da NBR 6118:2023, Tabela 13.3: H/1700 no total e Hi/850 entre pavimentos, com ψ1 = 0,30.
        var m = new StructuralModel();
        var c30 = new Material("C30", 27e6, 0.2, 27e6 / 2.4) { Kind = MaterialKind.CastInPlaceConcrete, Fck = 30_000 };
        var section = new Section("30x30", 0.09, Math.Pow(0.3, 4) / 12, Math.Pow(0.3, 4) / 12, 1.14e-3) { Bounds = new(-0.15, 0.15, -0.15, 0.15) };
        var le = new BucklingAxis { Length = 6 }; // com 2ℓ, λ > 90 e a verificação pediria a combinação quase permanente
        var (foot, floor, top) = (m.AddNode(1, 0, 0, 0), m.AddNode(2, 0, 0, 3), m.AddNode(3, 0, 0, 6));
        m.AddSupport(new Support(foot, [true, true, true, true, true, true]));
        m.AddMember(new Member(1, foot, floor, section, c30) { Design = new MemberDesign { Role = MemberRole.Column, BucklingY = le, BucklingZ = le } });
        m.AddMember(new Member(2, floor, top, section, c30) { Design = new MemberDesign { Role = MemberRole.Column, BucklingY = le, BucklingZ = le } });
        m.SetLoadPanel(new LoadPanel(1, [new(10, 0, 6), new(11, 0, 6), new(11, 1, 6)]));
        var (g, w) = (new LoadCase("G") { Nature = LoadNature.Permanent }, new LoadCase("V") { Nature = LoadNature.Wind });
        g.Add(new NodalLoad(top, Fx: 5, Fz: -200));
        w.Add(new NodalLoad(top, Fx: 4));
        m.AddLoadCase(g);
        m.AddLoadCase(w);
        m.AddCombination(new LoadCombination("ELU", [(g, 1.4), (w, 1.4)]) { Kind = CombinationKind.UltimateNormal });
        if (frequent)
            m.AddCombination(new LoadCombination("ELS-F", [(g, 1.0), (w, 0.3)]) { Kind = CombinationKind.ServiceFrequent });

        var set = AnalysisRunner.Run(ModelBridge.FromModel(m), 1, TestContext.Current.CancellationToken, secondOrder: false);
        // A laje, solta do pilar, só marca o pavimento: entra depois do cálculo.
        m.SetPlate(new Plate(1, [new(10, 0, 3), new(11, 0, 3), new(11, 1, 3)], 0.10, c30, 0.5));
        var checks = new ConcreteMemberDesigner().Check(ModelBridge.ToModel(ModelBridge.FromModel(m)), new ResultDesignForces(set), cancellationToken: TestContext.Current.CancellationToken).ToDictionary(r => r.MemberId, r => r.Checks);
        double V(double x) => 0.3 * 4 * x * x * (18 - x) / (6 * 27e6 * Math.Pow(0.3, 4) / 12);
        double U(int member, string id) => checks[member].Single(c => c.Id == id).Utilization;
        // O modelo pode somar a deformação por cortante, menos de 1 % aqui.
        Assert.Equal(1, U(1, "DESLOCAMENTO_TOPO") / (V(6) * 1700 / 6), 0.01);
        Assert.Equal(1, U(2, "DESLOCAMENTO_PAVIMENTO") / ((V(6) - V(3)) * 850 / 3), 0.01);
    }
}
