using Reacao.Core.Model;
using Reacao.Editor.Document;
using Xunit;

namespace Reacao.Editor.Tests;

/// <summary>
/// Divisões por barra (formato 13, roteiro v0.4, item 4.3c): o cálculo divide a barra e a tela lê a barra inteira do
/// documento pelos trechos, como na divisão pela malha da laje.
/// </summary>
public class MemberDivisionsResultsTests
{
    /// <summary>
    /// Viga biapoiada de 6 m com 10 kN/m em 4 divisões: o momento lido na barra do documento confere com
    /// q·x·(L − x)/2 em qualquer ponto (Gere e Goodno, Mecânica dos Materiais, 7ª ed., seção 4.3).
    /// </summary>
    [Fact]
    public void Barra_dividida_no_calculo_mostra_os_resultados_inteiros()
    {
        const double l = 6, q = 10;
        var m = StructuralModel.Plane();
        var a = m.AddPlaneNode(1, 0, 0);
        var b = m.AddPlaneNode(2, l, 0);
        var beam = m.AddMember(new Member(1, a, b, SampleModels.W, SampleModels.Steel));
        m.AddSupport(Support.Pinned(a));
        m.AddSupport(Support.RollerZ(b));
        m.AddLoadCase(new LoadCase("q").Add(new MemberUniformLoad(beam, LoadDirection.GlobalZ, -q)));
        m.Analysis = m.Analysis with { MemberDivisions = 4 };
        var doc = ModelBridge.FromModel(m);

        var set = Reacao.Editor.Results.AnalysisRunner.Run(doc, 1, TestContext.Current.CancellationToken);
        var state = set.States.First(s => s.Kind == Reacao.Editor.Results.ResultKind.Case);

        Assert.Equal(4, state.Pieces[1].Count);
        foreach (var x in new[] { 0.5, 1.5, 3.0, 4.4, 5.9 })
        {
            var f = Reacao.Editor.Results.ResultSampler.ForcesAt(state, 1, x)!.Value.Max;
            Assert.Equal(q * x * (l - x) / 2, Math.Abs(f.My), 1e-6);
        }
    }
}
