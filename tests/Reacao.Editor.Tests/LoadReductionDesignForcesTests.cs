using Reacao.Core.Model;
using Reacao.Editor.Document;
using Reacao.Editor.Results;
using Xunit;

namespace Reacao.Editor.Tests;

/// <summary>
/// Redução das cargas variáveis de uso nos pilares levada ao dimensionamento (NBR 6120:2019, 6.12 e Tabela 19). Pilar
/// de 6 pisos de 3 m, cobertura não redutível no topo e cinco pisos residenciais; cada piso leva 50 kN permanentes e
/// 100 kN de uso ao pilar. Pela Tabela 19, de cima para baixo: 1,0; 1,0; 1,0; 1,0; 0,8; 0,6, e o uso na fundação vale
/// 540 kN em vez de 600 (mesmos números do Nbr6120ReductionTests). ELU 1,4·G + 1,4·Q + 1,4·V, com V vento, que não reduz.
/// </summary>
public class LoadReductionDesignForcesTests
{
    [Theory]
    [InlineData(false, 1)]
    [InlineData(true, 1)]
    [InlineData(true, 2)] // trechos divididos no cálculo: os nós do meio não são pisos
    public void Column_axial_uses_the_reduced_live_load(bool enabled, int divisions)
    {
        var m = new StructuralModel();
        for (var k = 0; k <= 6; k++)
            m.AddNode(k + 1, 0, 0, 3 * k);
        for (var k = 0; k < 6; k++)
            m.AddMember(new Member(k + 1, m.GetNode(k + 1), m.GetNode(k + 2), SampleModels.W, SampleModels.Steel));
        m.AddSupport(Support.Fixed(m.GetNode(1)));
        var g = new LoadCase("G") { Nature = LoadNature.Permanent };
        var q = new LoadCase("Q") { Nature = LoadNature.Variable };
        var w = new LoadCase("V") { Nature = LoadNature.Wind };
        for (var k = 2; k <= 7; k++)
        {
            g.Add(new NodalLoad(m.GetNode(k), Fz: -50));
            q.Add(new NodalLoad(m.GetNode(k), Fz: -100));
            w.Add(new NodalLoad(m.GetNode(k), Fz: -10));
        }

        m.AddLoadCase(g);
        m.AddLoadCase(q);
        m.AddLoadCase(w);
        m.AddCombination(new LoadCombination("ELU", [(g, 1.4), (q, 1.4), (w, 1.4)]));
        m.LoadReductionFloors = [new LoadReductionFloor(18, "cobertura", false), .. Enumerable.Range(1, 5).Select(k => new LoadReductionFloor(3 * k, "residencial", true))];
        m.Analysis = m.Analysis with { LoadReduction = enabled, MemberDivisions = divisions };

        var set = AnalysisRunner.Run(ModelBridge.FromModel(m), 1, TestContext.Current.CancellationToken);
        var forces = new ResultDesignForces(set);

        // Uso acumulado do topo para baixo: 100, 200, 300, 400, 480, 540 (sem redução: 100 a 600).
        double[] live = enabled ? [100, 200, 300, 400, 480, 540] : [100, 200, 300, 400, 500, 600];
        for (var k = 0; k < 6; k++)
        {
            var member = 6 - k;
            var expected = -1.4 * (50 * (k + 1) + live[k] + 10 * (k + 1));
            Assert.All(forces.Stations(member, "ELU"), s => Assert.Equal(expected, s.N, 6));
            Assert.Equal(expected, forces.ForcesAt(member, "ELU", 1.0)!.N, 6);
        }
    }
}
