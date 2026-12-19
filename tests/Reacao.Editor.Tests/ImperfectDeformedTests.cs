using Reacao.Core.Model;
using Reacao.Editor.Document;
using Reacao.Editor.Results;
using Reacao.Editor.Scene;
using Xunit;

namespace Reacao.Editor.Tests;

/// <summary>
/// Pórtico de duas águas com imperfeição por desaprumo (h/333): os nós deslocados deixam cada caibro um pouco mais
/// curto ou mais longo no cálculo que no documento. A deformada e os diagramas precisam chegar à ponta de todas as
/// barras (no exemplo completo, metade da cobertura sumia da deformada).
/// </summary>
public class ImperfectDeformedTests
{
    [Fact]
    public void Deformed_shape_reaches_the_end_of_every_member_with_imperfection()
    {
        var steel = new Material("aço", 200e6, 78.5, 77e6);
        var section = new Section("W", 0.005, 1e-4, 1e-5, 1e-7);
        var model = new StructuralModel();
        var n = new[] { model.AddNode(1, 0, 0, 0), model.AddNode(2, 0, 0, 6), model.AddNode(3, 10, 0, 7.8), model.AddNode(4, 20, 0, 6), model.AddNode(5, 20, 0, 0) };
        for (var i = 0; i < 4; i++)
            model.AddMember(new Member(i + 1, n[i], n[i + 1], section, steel));
        model.AddSupport(Support.Fixed(n[0]));
        model.AddSupport(Support.Fixed(n[4]));
        model.AddLoadCase(new LoadCase("G", includeSelfWeight: true));
        model.Analysis = model.Analysis with { Imperfection = new SwayImperfection(1, 0) };

        var doc = ModelBridge.FromModel(model);
        var state = AnalysisRunner.Run(doc, 1, TestContext.Current.CancellationToken).States[0];
        var scene = SceneModel.Build(doc);
        var overlay = ResultSampler.Build(scene, state, 1, DiagramQuantity.My, false);

        Assert.Equal(4, overlay.Deformed.Count);
        Assert.Equal(4, overlay.Diagrams.Select(d => d.MemberId).Distinct().Count());
        foreach (var m in scene.Members)
            Assert.NotNull(ResultSampler.DisplacementAt(state, m.Id, (m.End - m.Start).Length));
    }
}
