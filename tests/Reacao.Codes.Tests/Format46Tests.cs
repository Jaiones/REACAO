using System.Text.Json.Nodes;
using Reacao.Core.IO;
using Reacao.Core.Model;

namespace Reacao.Codes.Tests;

/// <summary>Formato 46 (ADR 0270): atrito das coberturas isoladas.</summary>
public class Format46Tests
{
    private static StructuralModel Model(double? friction)
    {
        var m = new StructuralModel();
        var a = m.AddNode(1, 0, 0, 0);
        var b = m.AddNode(2, 0, 0, 6);
        m.AddMember(new Member(1, a, b, new Section("T", 1e-3, 1e-6, 1e-6, 1e-6), new Material("A", 200e6, 77, 77e6)));
        m.Wind = new WindSettings { V0 = 30, IsolatedFriction = friction };
        return m;
    }

    [Fact]
    public void IsolatedFrictionRoundTrip()
    {
        var json = ModelFile.ToJson(Model(0.05));
        Assert.Contains("\"isolatedFriction\"", json);
        Assert.Equal(0.05, ModelFile.FromJson(json, out var migration).Wind!.IsolatedFriction);
        Assert.Null(migration);

        // Nulo não vai para o arquivo, e o formato 45 abre com o valor da edição.
        var none = ModelFile.ToJson(Model(null));
        Assert.DoesNotContain("isolatedFriction", none);
        var old = JsonNode.Parse(none)!.AsObject();
        old["format"] = 45;
        Assert.Null(ModelFile.FromJson(old.ToJsonString()).Wind!.IsolatedFriction);
    }

    [Theory]
    [InlineData(-0.1)]
    [InlineData(1.0)]
    public void IsolatedFrictionOutOfRangeIsRefused(double value)
    {
        var file = JsonNode.Parse(ModelFile.ToJson(Model(0.5)))!.AsObject();
        file["wind"]!["isolatedFriction"] = value;
        var e = Assert.Throws<InvalidDataException>(() => ModelFile.FromJson(file.ToJsonString()));
        Assert.Contains("cobertura isolada", e.Message);
    }
}
