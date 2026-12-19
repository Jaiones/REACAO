using System.Text.Json.Nodes;
using Reacao.Core.IO;
using Reacao.Core.Model;

namespace Reacao.Codes.Tests;

/// <summary>
/// Formato 13 (ADR 0057): máximo de iterações do P-Delta e divisões por barra nas configurações de análise. Ida e
/// volta, chaves omitidas no padrão, leitura de arquivo anterior e recusa de valores inválidos. O segundo perfil da
/// seção composta é conferido em <c>CompositeSectionFileTests</c> (precisa do catálogo).
/// </summary>
public class Format13Tests
{
    private static StructuralModel Model(AnalysisSettings analysis)
    {
        var m = new StructuralModel();
        m.AddNode(1, 0, 0, 0);
        m.AddNode(2, 0, 0, 3);
        m.AddMember(new Member(1, m.GetNode(1), m.GetNode(2), new Section("P", 0.01, 1e-5, 1e-5, 2e-5), new Material("aço", 200e6, 0.3, 77)));
        m.Analysis = analysis;
        return m;
    }

    [Fact]
    public void RoundTripAndDefaultsOmitted()
    {
        var settings = new AnalysisSettings { PDelta = new PDeltaSettings { Enabled = true, MaxIterations = 120 }, MemberDivisions = 4 };
        var json = ModelFile.ToJson(Model(settings));
        Assert.Contains($"\"format\": {ModelFile.FormatVersion}", json);
        Assert.Contains("\"maxIterations\": 120", json);
        Assert.Contains("\"memberDivisions\": 4", json);

        var copy = ModelFile.FromJson(json, out var migration);
        Assert.Null(migration);
        Assert.Equal(settings, copy.Analysis);
        Assert.Equal(json, ModelFile.ToJson(copy));

        var plain = ModelFile.ToJson(Model(AnalysisSettings.Default));
        Assert.DoesNotContain("memberDivisions", plain);
        Assert.DoesNotContain("\"analysis\"", plain);
    }

    [Fact]
    public void Format12FileGetsEngineDefaultsAndBadValuesAreRefused()
    {
        // Arquivo do formato 12 com P-Delta ligado: sem as chaves novas, fica com 50 iterações e a barra inteira.
        var root = JsonNode.Parse(ModelFile.ToJson(Model(new AnalysisSettings { PDelta = new PDeltaSettings { Enabled = true } })))!.AsObject();
        root["format"] = 12;
        root["analysis"]!["pDelta"]!.AsObject().Remove("maxIterations");
        var old = ModelFile.FromJson(root.ToJsonString(), out var fromV12);
        Assert.Equal((12, ModelFile.FormatVersion), (fromV12!.FromVersion, fromV12.ToVersion));
        Assert.Equal(50, old.Analysis.PDelta.MaxIterations);
        Assert.Equal(Reacao.Solver.PDeltaAnalysis.DefaultMaxIterations, old.Analysis.PDelta.MaxIterations);
        Assert.Equal(1, old.Analysis.MemberDivisions);

        var json = ModelFile.ToJson(Model(new AnalysisSettings { PDelta = new PDeltaSettings { MaxIterations = 10 }, MemberDivisions = 2 }));
        Assert.Contains("máximo de iterações",
            Assert.Throws<InvalidDataException>(() => ModelFile.FromJson(json.Replace("\"maxIterations\": 10", "\"maxIterations\": 0"))).Message);
        Assert.Contains("divisões por barra",
            Assert.Throws<InvalidDataException>(() => ModelFile.FromJson(json.Replace("\"memberDivisions\": 2", "\"memberDivisions\": 0"))).Message);
    }
}
