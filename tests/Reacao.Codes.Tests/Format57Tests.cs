using System.Text.Json.Nodes;
using Reacao.Core.IO;
using Reacao.Core.Model;

namespace Reacao.Codes.Tests;

/// <summary>Formato 57 (ADR 0121): força de arrasto global do vento (NBR 6123:2023, 6.1.2).</summary>
public class Format57Tests
{
    private static StructuralModel Model(WindGlobalDrag? drag)
    {
        var m = new StructuralModel();
        var a = m.AddNode(1, 0, 0, 0);
        var b = m.AddNode(2, 0, 0, 6);
        m.AddMember(new Member(1, a, b, new Section("T", 1e-3, 1e-6, 1e-6, 1e-6), new Material("A", 200e6, 77, 77e6)));
        m.Wind = new WindSettings { V0 = 30, GlobalDrag = drag };
        return m;
    }

    [Fact]
    public void GlobalDragRoundTrip()
    {
        var json = ModelFile.ToJson(Model(new WindGlobalDrag(1.33, null, true)));
        Assert.Contains("\"globalDrag\"", json);
        Assert.DoesNotContain("alongY", json);
        Assert.Equal(new WindGlobalDrag(1.33, null, true), ModelFile.FromJson(json, out var migration).Wind!.GlobalDrag);
        Assert.Null(migration);

        // Ca pela Figura 4 nas duas direções, baixa turbulência: só o objeto vazio.
        Assert.Equal(new WindGlobalDrag(), ModelFile.FromJson(ModelFile.ToJson(Model(new WindGlobalDrag()))).Wind!.GlobalDrag);
        Assert.DoesNotContain("highTurbulence", ModelFile.ToJson(Model(new WindGlobalDrag())));

        // Pelas faces (padrão) não vai para o arquivo, e o formato 56 abre pelas faces.
        var none = ModelFile.ToJson(Model(null));
        Assert.DoesNotContain("globalDrag", none);
        var old = JsonNode.Parse(none)!.AsObject();
        old["format"] = 56;
        Assert.Null(ModelFile.FromJson(old.ToJsonString()).Wind!.GlobalDrag);
    }

    [Theory]
    [InlineData(0.0)]
    [InlineData(-1.0)]
    [InlineData(6.0)]
    public void CaOutOfRangeIsRefused(double value)
    {
        var file = JsonNode.Parse(ModelFile.ToJson(Model(new WindGlobalDrag(1.2, 1.1))))!.AsObject();
        file["wind"]!["globalDrag"]!["alongY"] = value;
        var e = Assert.Throws<InvalidDataException>(() => ModelFile.FromJson(file.ToJsonString()));
        Assert.Contains("Ca", e.Message);
    }
}
