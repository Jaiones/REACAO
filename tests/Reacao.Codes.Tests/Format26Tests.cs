using System.Text.Json.Nodes;
using Reacao.Core.IO;
using Reacao.Core.Model;

namespace Reacao.Codes.Tests;

/// <summary>Formato 26 (ADR 0250): armaduras editadas das barras de concreto. Ida e volta, arquivo do 25 e recusas.</summary>
public class Format26Tests
{
    private static StructuralModel Model()
    {
        var m = new StructuralModel();
        m.AddNode(1, 0, 0, 0);
        m.AddNode(2, 0, 0, 3);
        m.AddNode(3, 5, 0, 3);
        var section = new Section("20x50", 0.1, 2e-3, 3e-4, 1e-3);
        var concrete = new Material("C30", 30e6, 0.2, 25);
        m.AddMember(new Member(1, m.GetNode(1), m.GetNode(2), section, concrete));
        m.AddMember(new Member(2, m.GetNode(2), m.GetNode(3), section, concrete));
        m.Reinforcements =
        [
            new MemberReinforcement(1) { Longitudinal = new BarSet(8, 0.016), Stirrups = new StirrupSet(0.005, 0.19) },
            new MemberReinforcement(2) { Bottom = new BarSet(3, 0.0125), Top = new BarSet(2, 0.01), Stirrups = new StirrupSet(0.0063, 0.15, 4) },
        ];
        return m;
    }

    [Fact]
    public void RoundTripKeepsEditedBars()
    {
        var json = ModelFile.ToJson(Model());
        Assert.Contains("\"reinforcements\"", json);
        Assert.DoesNotContain("\"top\": null", json);

        var copy = ModelFile.FromJson(json, out var migration);
        Assert.Null(migration);
        Assert.Equal(json, ModelFile.ToJson(copy));
        Assert.Equal(Model().Reinforcements, copy.Reinforcements);
    }

    [Fact]
    public void Format25OpensAndBadValuesAreRefused()
    {
        var root = JsonNode.Parse(ModelFile.ToJson(new StructuralModel()))!.AsObject();
        Assert.DoesNotContain("reinforcements", root.ToJsonString());
        root["format"] = 25;
        Assert.Empty(ModelFile.FromJson(root.ToJsonString()).Reinforcements);

        var json = ModelFile.ToJson(Model());
        string Refused(string from, string to)
        {
            var bad = json.Replace(from, to);
            Assert.NotEqual(json, bad);
            return Assert.Throws<InvalidDataException>(() => ModelFile.FromJson(bad)).Message;
        }

        Assert.Contains("barra 9 não existe", Refused("\"member\": 2,", "\"member\": 9,"));
        Assert.Contains("repetida", Refused("\"member\": 2,", "\"member\": 1,"));
        Assert.Contains("estribo", Refused("\"legs\": 4", "\"legs\": 1"));
        Assert.Contains("superior", Refused("\"count\": 2,", "\"count\": 0,"));
    }

    [Fact]
    public void BarsOfARemovedMemberAreNotWritten()
    {
        var m = Model();
        m.Reinforcements = [.. m.Reinforcements, new MemberReinforcement(99) { Bottom = new BarSet(2, 0.01) }];
        Assert.Equal(2, ModelFile.FromJson(ModelFile.ToJson(m)).Reinforcements.Count);
    }
}
