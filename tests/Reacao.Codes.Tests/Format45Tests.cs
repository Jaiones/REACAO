using System.Text.Json.Nodes;
using Reacao.Core.IO;
using Reacao.Core.Model;

namespace Reacao.Codes.Tests;

/// <summary>Formato 45 (ADR 0269): largura extra da barra só ao vento.</summary>
public class Format45Tests
{
    private static StructuralModel Model(double extra)
    {
        var m = new StructuralModel();
        var a = m.AddNode(1, 0, 0, 0);
        var b = m.AddNode(2, 0, 0, 6);
        m.AddMember(new Member(1, a, b, new Section("T", 1e-3, 1e-6, 1e-6, 1e-6), new Material("A", 200e6, 77, 77e6)) { WindExtraWidth = extra });
        return m;
    }

    [Fact]
    public void WindExtraWidthRoundTrip()
    {
        var back = ModelFile.FromJson(ModelFile.ToJson(Model(0.15)), out var migration).Members.Single();
        Assert.Null(migration);
        Assert.Equal(0.15, back.WindExtraWidth);

        // Zero não vai para o arquivo, e o formato 44 abre sem largura extra.
        var none = ModelFile.ToJson(Model(0));
        Assert.DoesNotContain("windExtraWidth", none);
        var old = JsonNode.Parse(none)!.AsObject();
        old["format"] = 44;
        Assert.Equal(0, ModelFile.FromJson(old.ToJsonString()).Members.Single().WindExtraWidth);
    }

    [Fact]
    public void NegativeWindExtraWidthIsRefused()
    {
        var file = JsonNode.Parse(ModelFile.ToJson(Model(0.1)))!.AsObject();
        file["members"]![0]!["windExtraWidth"] = -0.1;
        var e = Assert.Throws<InvalidDataException>(() => ModelFile.FromJson(file.ToJsonString()));
        Assert.Contains("largura extra ao vento", e.Message);
    }
}
