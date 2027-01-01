using Reacao.Core.Model;
using Reacao.Editor.Document;
using Reacao.Editor.Results;
using Xunit;

namespace Reacao.Editor.Tests;

/// <summary>A conta da laje é guardada por cálculo e documento, e documento mudado no lugar não lê a conta velha.</summary>
public sealed class SlabChecksKeptTests
{
    [Fact]
    public void Flexure_is_kept_until_the_document_changes_in_place()
    {
        var c30 = new Material("C30", 26_838_405, 25, 26_838_405 / 2.4) { Kind = MaterialKind.CastInPlaceConcrete };
        var m = new StructuralModel();
        m.SetPlate(new Plate(1, [new(0, 0, 0), new(4, 0, 0), new(4, 4, 0), new(0, 4, 0)], 0.15, c30, 1));
        var q = new LoadCase("Q");
        q.Add(new PlatePressure(1, -10));
        foreach (var (id, x, y) in new[] { (1, 0, 0), (2, 4, 0), (3, 4, 4), (4, 0, 4) })
            m.AddSupport(Support.Fixed(m.AddNode(id, x, y, 0)));
        m.AddLoadCase(q);
        m.AddCombination("ELU", (q, 1.0));
        m = ModelBridge.ToModel(ModelBridge.FromModel(m));
        var set = AnalysisRunner.Run(ModelBridge.FromModel(m), 1, TestContext.Current.CancellationToken);

        SlabFlexureRow Row() => SlabChecks.FlexureOf(m, set, m.Plates.Single(), out _);
        var first = Row();
        Assert.Null(first.Error);
        Assert.Same(first, Row());

        m.SetPlate(m.Plates.Single() with { Thickness = 0.20 });
        Assert.Equal(0.20, Row().Thickness);
    }
}
