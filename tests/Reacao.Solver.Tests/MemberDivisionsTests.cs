using Reacao.Core.Model;
using Reacao.Core.Preprocessing;
using Xunit;
using static Reacao.Solver.Tests.TestModels;

namespace Reacao.Solver.Tests;

/// <summary>
/// Divisões por barra do formato 13 (<c>analysis.memberDivisions</c>) ligadas no modelo de análise (roteiro v0.4,
/// item 4.3c; ADR 0057).
/// </summary>
public class MemberDivisionsTests
{
    private static (StructuralModel Model, Member Member) Column(int divisions)
    {
        var model = StructuralModel.Plane();
        var a = model.AddPlaneNode(1, 0, 0);
        var b = model.AddPlaneNode(2, 0, 5);
        var m = model.AddMember(Frame(1, a, b));
        model.AddSupport(Support.Pinned(a));
        model.AddSupport(new Support(b, new[] { true, false, false, false, false, false }));
        model.AddLoadCase(new LoadCase("P").Add(new NodalLoad(b, Fz: -1)));
        model.Analysis = model.Analysis with { MemberDivisions = divisions };
        return (model, m);
    }

    /// <summary>
    /// Pilar biapoiado numa barra só: com uma barra a flambagem dá 12·EI/L² (22% acima de Euler); com 8 divisões fica
    /// em π²EI/L² (Timoshenko e Gere, Theory of Elastic Stability, 2ª ed., seção 2.1) dentro de 0,01%. Os trechos
    /// cobrem a barra do usuário em frações iguais, e o primeiro mantém o número dela.
    /// </summary>
    [Fact]
    public void Divisoes_levam_a_flambagem_a_carga_de_Euler()
    {
        var (model, _) = Column(8);
        Assert.True(AnalysisModel.IsNeeded(model));
        var analysis = AnalysisModel.Build(model);

        var pieces = analysis.MemberPieces[1];
        Assert.Equal(8, pieces.Count);
        Assert.Equal(1, pieces[0].MemberId);
        for (var i = 0; i < 8; i++)
        {
            Near(i / 8.0, pieces[i].Start, absolute: 1e-12);
            Near((i + 1) / 8.0, pieces[i].End, absolute: 1e-12);
        }

        var euler = Math.PI * Math.PI * EI / 25;
        var (whole, _) = Column(1);
        var single = BucklingAnalysis.Run(whole, whole.LoadCases[0]).Modes[0].Factor;
        Near(12 * EI / 25, single, relative: 1e-6);
        var divided = BucklingAnalysis.Run(analysis.Model, analysis.Model.LoadCases[0]).Modes[0].Factor;
        Near(euler, divided, relative: 1e-4);
        Assert.Equal(1, model.Members.Count);
    }

    /// <summary>
    /// Viga biapoiada com carga uniforme em 4 divisões: as cargas vão para os trechos e o momento no fim do 2º trecho
    /// (meio do vão) é qL²/8 (Gere e Goodno, Mecânica dos Materiais, 7ª ed., seção 4.3).
    /// </summary>
    [Fact]
    public void Cargas_da_barra_vao_para_os_trechos()
    {
        const double l = 6, q = 10;
        var model = StructuralModel.Plane();
        var a = model.AddPlaneNode(1, 0, 0);
        var b = model.AddPlaneNode(2, l, 0);
        var m = model.AddMember(Frame(1, a, b));
        model.AddSupport(Support.Pinned(a));
        model.AddSupport(Support.RollerZ(b));
        model.AddLoadCase(new LoadCase("q").Add(new MemberUniformLoad(m, LoadDirection.GlobalZ, -q)));
        model.Analysis = model.Analysis with { MemberDivisions = 4 };

        var analysis = AnalysisModel.Build(model);
        var r = LinearStaticAnalysis.Run(analysis.Model, analysis.Model.LoadCases[0]);

        var second = analysis.MemberPieces[1][1].MemberId;
        Near(q * l * l / 8, Math.Abs(r.InternalForcesAt(second, l / 4).My), relative: 1e-9);
        Near(q * l / 2, r.Reaction(1).Fz, relative: 1e-9);
    }

    /// <summary>Sem divisões (1), nada muda: o modelo de análise não é preciso por causa delas.</summary>
    [Fact]
    public void Uma_divisao_nao_pede_modelo_de_analise()
    {
        Assert.False(AnalysisModel.IsNeeded(Column(1).Model));
        Assert.Empty(AnalysisModel.Build(Column(1).Model).MemberPieces);
    }
}
