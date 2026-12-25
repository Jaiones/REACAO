using System.Text.Json.Nodes;
using Reacao.Core.IO;
using Reacao.Core.Model;

namespace Reacao.Codes.Tests;

/// <summary>Formato 38 (ADR 0262): aterro sobre a fundação.</summary>
public class Format38Tests
{
    private static StructuralModel Model(double? height, double? weight)
    {
        var m = new StructuralModel();
        m.AddNode(1, 0, 0, 0);
        m.Foundations =
        [
            new Foundation(1, FoundationKind.Footing, [new FoundationColumn(1, 0.2, 0.4)], 1.6, 1.8, 0.5, 0.05, 25e3)
            {
                SoilPressure = 200, FillHeight = height, FillUnitWeight = weight,
            },
        ];
        return m;
    }

    [Fact]
    public void FillRoundTrip()
    {
        var json = ModelFile.ToJson(Model(1.2, 17));
        var f = ModelFile.FromJson(json, out var migration).Foundations.Single();
        Assert.Null(migration);
        Assert.Equal((1.2, 17.0), (f.FillHeight, f.FillUnitWeight));

        // Altura sem peso específico é gravada como veio (o padrão de 18 kN/m³ é de quem calcula).
        Assert.Null(ModelFile.FromJson(ModelFile.ToJson(Model(1.2, null))).Foundations.Single().FillUnitWeight);

        // Sem aterro, nada vai para o arquivo, e o formato 37 abre sem aterro.
        var none = ModelFile.ToJson(Model(null, null));
        Assert.DoesNotContain("fill", none);
        var old = JsonNode.Parse(none)!.AsObject();
        old["format"] = 37;
        Assert.Null(ModelFile.FromJson(old.ToJsonString()).Foundations.Single().FillHeight);
    }

    [Theory]
    [InlineData(-0.5, 18.0)]
    [InlineData(1.0, 0.0)]
    public void BadFillIsRefused(double height, double weight)
    {
        var e = Assert.Throws<InvalidDataException>(() => ModelFile.FromJson(ModelFile.ToJson(Model(height, weight))));
        Assert.Contains("aterro", e.Message);
    }
}
