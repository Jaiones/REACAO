using System.Text.Json.Nodes;
using Reacao.Core.IO;
using Reacao.Core.Model;

namespace Reacao.Codes.Tests;

/// <summary>Formato 39 (ADR 0263): efeito construtivo na análise.</summary>
public class Format39Tests
{
    private static StructuralModel Model(bool sequence)
    {
        var m = new StructuralModel();
        m.AddNode(1, 0, 0, 0);
        m.Analysis = m.Analysis with { ConstructionSequence = sequence };
        return m;
    }

    [Fact]
    public void ConstructionSequenceRoundTrip()
    {
        var json = ModelFile.ToJson(Model(true));
        Assert.Contains("\"constructionSequence\": true", json);
        Assert.True(ModelFile.FromJson(json, out var migration).Analysis.ConstructionSequence);
        Assert.Null(migration);

        // Falso (o padrão) não vai para o arquivo, e o formato 38 abre com a carga de uma vez.
        var off = ModelFile.ToJson(Model(false));
        Assert.DoesNotContain("constructionSequence", off);
        var old = JsonNode.Parse(off)!.AsObject();
        old["format"] = 38;
        Assert.False(ModelFile.FromJson(old.ToJsonString()).Analysis.ConstructionSequence);
    }

    [Fact]
    public void ConstructionSequenceKeepsTheOtherSettings()
    {
        var m = Model(true);
        m.Analysis = m.Analysis with { Engine = AnalysisEngine.OpenSees, MemberDivisions = 4 };
        var back = ModelFile.FromJson(ModelFile.ToJson(m)).Analysis;
        Assert.Equal(m.Analysis, back);
    }
}
