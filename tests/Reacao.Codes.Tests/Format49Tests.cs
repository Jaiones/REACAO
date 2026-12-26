using System.Text.Json.Nodes;
using Reacao.Core.IO;
using Reacao.Core.Model;

namespace Reacao.Codes.Tests;

/// <summary>Formato 49 (ADR 0273): redução das cargas de uso nos pilares (NBR 6120:2019, 6.12).</summary>
public class Format49Tests
{
    private static StructuralModel Model(bool sequence)
    {
        var m = new StructuralModel();
        m.AddNode(1, 0, 0, 0);
        m.Analysis = m.Analysis with { LoadReduction = sequence };
        return m;
    }

    [Fact]
    public void LoadReductionRoundTrip()
    {
        var json = ModelFile.ToJson(Model(true));
        Assert.Contains("\"loadReduction\": true", json);
        Assert.True(ModelFile.FromJson(json, out var migration).Analysis.LoadReduction);
        Assert.Null(migration);

        // Falso (o padrão) não vai para o arquivo, e o formato 48 abre sem redução.
        var off = ModelFile.ToJson(Model(false));
        Assert.DoesNotContain("loadReduction", off);
        var old = JsonNode.Parse(off)!.AsObject();
        old["format"] = 38;
        Assert.False(ModelFile.FromJson(old.ToJsonString()).Analysis.LoadReduction);
    }

    [Fact]
    public void LoadReductionKeepsTheOtherSettings()
    {
        var m = Model(true);
        m.Analysis = m.Analysis with { Engine = AnalysisEngine.OpenSees, MemberDivisions = 4 };
        var back = ModelFile.FromJson(ModelFile.ToJson(m)).Analysis;
        Assert.Equal(m.Analysis, back);
    }
}
