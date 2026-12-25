using System.Text.Json.Nodes;
using Reacao.Core.IO;
using Reacao.Core.Model;

namespace Reacao.Codes.Tests;

/// <summary>Formato 42 (ADR 0266): coeficiente de atrito base–solo da fundação.</summary>
public class Format42Tests
{
    private static StructuralModel Model(double? mu)
    {
        var m = new StructuralModel();
        m.AddNode(1, 0, 0, 0);
        m.Foundations = [new Foundation(1, FoundationKind.Footing, [new FoundationColumn(1, 0.2, 0.4)], 1.6, 1.8, 0.5, 0.05, 25e3) { SoilPressure = 200, SoilFriction = mu }];
        return m;
    }

    [Fact]
    public void SoilFrictionRoundTrip()
    {
        var back = ModelFile.FromJson(ModelFile.ToJson(Model(0.45)), out var migration).Foundations.Single();
        Assert.Null(migration);
        Assert.Equal(0.45, back.SoilFriction);

        // Não informado não vai para o arquivo, e o formato 41 abre sem atrito.
        var none = ModelFile.ToJson(Model(null));
        Assert.DoesNotContain("soilFriction", none);
        var old = JsonNode.Parse(none)!.AsObject();
        old["format"] = 41;
        Assert.Null(ModelFile.FromJson(old.ToJsonString()).Foundations.Single().SoilFriction);
    }

    [Theory]
    [InlineData(0.0)]
    [InlineData(1.2)]
    [InlineData(-0.3)]
    public void BadSoilFrictionIsRefused(double mu)
    {
        var e = Assert.Throws<InvalidDataException>(() => ModelFile.FromJson(ModelFile.ToJson(Model(mu))));
        Assert.Contains("atrito base–solo", e.Message);
    }
}
