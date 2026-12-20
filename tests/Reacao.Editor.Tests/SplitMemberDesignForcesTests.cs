using Reacao.Core.Model;
using Reacao.Editor.Document;
using Reacao.Editor.Results;
using Xunit;

namespace Reacao.Editor.Tests;

/// <summary>
/// Esforços para o dimensionamento e para as ligações (<see cref="ResultDesignForces"/>) numa barra que o cálculo
/// dividiu (divisões por barra, malha da laje, nó sobre o eixo): as seções precisam cobrir a barra inteira do
/// documento, e a última é a ponta no nó final, não a divisa do primeiro trecho.
/// </summary>
public class SplitMemberDesignForcesTests
{
    /// <summary>
    /// Viga biapoiada de 6 m, 10 kN/m, ELU 1,4·q, 4 divisões: M = p·x·(L − x)/2 e V = p·(L/2 − x)
    /// (Gere e Goodno, Mecânica dos Materiais, 7ª ed., seção 4.3).
    /// </summary>
    [Fact]
    public void Stations_cover_the_whole_document_member()
    {
        const double l = 6, q = 10, p = 1.4 * q;
        var m = StructuralModel.Plane();
        var a = m.AddPlaneNode(1, 0, 0);
        var b = m.AddPlaneNode(2, l, 0);
        var beam = m.AddMember(new Member(1, a, b, SampleModels.W, SampleModels.Steel));
        m.AddSupport(Support.Pinned(a));
        m.AddSupport(Support.RollerZ(b));
        var load = new LoadCase("q").Add(new MemberUniformLoad(beam, LoadDirection.GlobalZ, -q));
        m.AddLoadCase(load);
        m.AddCombination(new LoadCombination("ELU", [(load, 1.4)]));
        m.Analysis = m.Analysis with { MemberDivisions = 4 };

        var forces = new ResultDesignForces(AnalysisRunner.Run(ModelBridge.FromModel(m), 1, TestContext.Current.CancellationToken));
        var st = forces.Stations(1, "ELU");

        Assert.Equal(0, st[0].X, 9);
        Assert.Equal(l, st[^1].X, 6);
        Assert.Equal(p * l * l / 8, st.Max(s => Math.Abs(s.My)), 6);
        Assert.Equal(p * l / 2, Math.Abs(st[0].Vz), 6);
        Assert.Equal(p * l / 2, Math.Abs(st[^1].Vz), 6);
        Assert.All(st, s => Assert.Equal(p * s.X * (l - s.X) / 2, Math.Abs(s.My), 6));
        Assert.Equal(p * 4.4 * (l - 4.4) / 2, Math.Abs(forces.ForcesAt(1, "ELU", 4.4)!.My), 6);
    }
}
