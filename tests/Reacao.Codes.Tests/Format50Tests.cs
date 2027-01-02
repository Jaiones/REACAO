using System.Text.Json.Nodes;
using Reacao.Core.IO;
using Reacao.Core.Model;

namespace Reacao.Codes.Tests;

/// <summary>Formato 50 (ADR 0274): nível das correções contra a segurança com que o projeto foi conferido.</summary>
public class Format50Tests
{
    private static StructuralModel Model(int? level)
    {
        var m = new StructuralModel();
        m.AddNode(1, 0, 0, 0);
        m.SavedFixLevel = level is { } n ? new(n) : null;
        return m;
    }

    [Fact]
    public void FixLevelRoundTrip()
    {
        Assert.Equal(SafetyFixLevel.Current, new StructuralModel().SavedFixLevel);
        var json = ModelFile.ToJson(Model(SafetyFixLevel.Numbered));
        Assert.Contains($"\"fixLevel\": {SafetyFixLevel.Numbered}", json);
        Assert.Equal(new SafetyFixLevel(SafetyFixLevel.Numbered), ModelFile.FromJson(json, out var migration).SavedFixLevel);
        Assert.Null(migration);
    }

    [Fact]
    public void OldFileStaysWithoutLevelAfterSaving()
    {
        // arquivo do formato 49 (sem o campo) abre sem nível, e gravar de novo não o inventa: o aviso continua
        var old = JsonNode.Parse(ModelFile.ToJson(Model(null)))!.AsObject();
        Assert.False(old.ContainsKey("fixLevel"));
        old["format"] = 49;
        var opened = ModelFile.FromJson(old.ToJsonString());
        Assert.Null(opened.SavedFixLevel);
        Assert.DoesNotContain("fixLevel", ModelFile.ToJson(opened));
    }

    [Fact]
    public void NegativeLevelIsRefused()
    {
        var bad = JsonNode.Parse(ModelFile.ToJson(Model(SafetyFixLevel.Numbered)))!.AsObject();
        bad["fixLevel"] = -1;
        Assert.Throws<InvalidDataException>(() => ModelFile.FromJson(bad.ToJsonString()));
    }
}
