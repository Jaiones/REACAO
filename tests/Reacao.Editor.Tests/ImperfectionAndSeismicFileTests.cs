using Reacao.Core.IO;
using Reacao.Core.Model;
using Reacao.Editor.Document;
using Reacao.Editor.Editing;
using Xunit;

namespace Reacao.Editor.Tests;

/// <summary>Formato 16 (ADR 0240) no editor: imperfeição com desfazer e casos sísmicos pelo documento.</summary>
public sealed class ImperfectionAndSeismicFileTests
{
    [Fact]
    public void Imperfection_is_an_undoable_edit_and_seismic_cases_cross_the_document()
    {
        var m = new StructuralModel
        {
            SeismicCases = [new SeismicCase("Sismo", new TabulatedSpectrum([0, 1], [2, 1]))],
        };
        var h = new DocumentHistory(ModelBridge.FromModel(m));
        Assert.True(h.Execute(CriteriaEdits.SetImperfection(new SwayImperfection(0, 1))));
        Assert.Equal(new SwayImperfection(0, 1), h.Current.Analysis.Imperfection);
        Assert.Throws<ArgumentException>(() => CriteriaEdits.SetImperfection(new SwayImperfection(0, 0)).Apply(h.Current));

        var back = ModelBridge.ToModel(h.Current);
        Assert.Single(back.SeismicCases);
        Assert.Equal(ModelFile.ToJson(back), ModelFile.ToJson(ModelFile.FromJson(ModelFile.ToJson(back))));
        h.Undo();
        Assert.Null(h.Current.Analysis.Imperfection);
    }
}
