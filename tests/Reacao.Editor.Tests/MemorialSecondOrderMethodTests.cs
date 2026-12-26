using Reacao.Core.Model;
using Reacao.Editor.Document;
using Reacao.Editor.Reports;
using Reacao.Editor.Results;
using Xunit;

namespace Reacao.Editor.Tests;

// O memorial diz o método de 2ª ordem do cálculo, com as mensagens do P-Delta de rigidez geométrica única (Motor, #1312).
public sealed class MemorialSecondOrderMethodTests
{
    private static ResultSet Set(bool? secondOrder, params ResultMessage[] messages) => new(1, null, [], messages) { SecondOrder = secondOrder };

    private static ResultMessage M(string code, string text) => new(MessageSeverity.Note, code, text, []);

    [Fact]
    public void Method_and_single_stiffness_warning_are_stated()
    {
        Assert.StartsWith("Análise de 1ª ordem", Assert.Single(ProjectMemorial.SecondOrderMethod(Set(false))), StringComparison.Ordinal);
        Assert.Equal("Análise de 2ª ordem por P-Delta, iterado em cada combinação.", Assert.Single(ProjectMemorial.SecondOrderMethod(Set(true))));
        Assert.EndsWith("Aviso do teste: ignorada.", Assert.Single(ProjectMemorial.SecondOrderMethod(Set(true, M("PDELTA_RIGIDEZ_UNICA_IGNORADA", "Aviso do teste: ignorada.")))), StringComparison.Ordinal);

        var single = ProjectMemorial.SecondOrderMethod(Set(true, M("PDELTA_RIGIDEZ_UNICA", "P-Delta com uma rigidez geométrica só, a da combinação \"ELU-N 3\" (maior carga vertical)."),
            M("PDELTA_RIGIDEZ_UNICA_COMPRESSAO", "Na combinação \"ELU-N 16\", a barra 3194 fica 12,8% mais comprimida que na de referência.")));
        Assert.Equal(2, single.Count);
        Assert.Equal("Análise de 2ª ordem: P-Delta com uma rigidez geométrica só, a da combinação \"ELU-N 3\" (maior carga vertical). Cada caso é resolvido com essa rigidez e cada combinação é a soma dos casos.", single[0]);
        Assert.Equal("Atenção: Na combinação \"ELU-N 16\", a barra 3194 fica 12,8% mais comprimida que na de referência.", single[1]);
        Assert.Contains("não é informada", Assert.Single(ProjectMemorial.SecondOrderMethod(Set(null))), StringComparison.Ordinal);
    
    }

    [Fact]
    public void Real_run_with_single_stiffness_reaches_the_memorial()
    {
        // Pórtico do SingleGeometricStiffnessTests: o vento comprime o pilar de sotavento mais que a gravidade.
        var m = new StructuralModel();
        var a = m.AddNode(1, 0, 0, 0);
        var b = m.AddNode(2, 4, 0, 0);
        var c = m.AddNode(3, 0, 0, 4);
        var e = m.AddNode(4, 4, 0, 4);
        var tube = new Section("tubo", 4e-3, 1.3e-5, 1.3e-5, 2.6e-5);
        m.AddMember(new Member(1, a, c, tube, SampleModels.Steel));
        m.AddMember(new Member(2, b, e, tube, SampleModels.Steel));
        m.AddMember(new Member(3, c, e, tube, SampleModels.Steel));
        m.AddSupport(Support.Fixed(a));
        m.AddSupport(Support.Fixed(b));
        var g = m.AddLoadCase(new LoadCase("G"));
        g.Add(new NodalLoad(c, Fz: -100));
        g.Add(new NodalLoad(e, Fz: -100));
        var w = m.AddLoadCase(new LoadCase("V"));
        w.Add(new NodalLoad(c, Fx: 100));
        m.AddCombination("G", (g, 1.4));
        m.AddCombination("GV", (g, 1.0), (w, 1.4));
        var d = ModelBridge.FromModel(m);
        d = d with { Analysis = d.Analysis with { PDelta = d.Analysis.PDelta with { SingleGeometricStiffness = true } } };

        var text = ProjectMemorial.SecondOrderMethod(AnalysisRunner.Run(d, 1, TestContext.Current.CancellationToken, secondOrder: true));

        Assert.Equal(2, text.Count);
        Assert.Contains("combinação \"G\"", text[0], StringComparison.Ordinal);
        Assert.StartsWith("Atenção: Na combinação \"GV\", a barra", text[1], StringComparison.Ordinal);
        Assert.Contains("% mais comprimida", text[1], StringComparison.Ordinal);
    }
}
