using System.Text.Json.Nodes;
using Reacao.Core.IO;
using Reacao.Core.Model;

namespace Reacao.Codes.Tests;

/// <summary>Formato 37 (ADR 0261): perfis do usuário levados no arquivo.</summary>
public class Format37Tests
{
    private static readonly ProfileDefinition Steel = new("VS 300x30 usuário", "i-soldado",
        new Dictionary<string, double> { ["d"] = 300, ["bf"] = 150, ["tw"] = 6.3, ["tf"] = 8 });

    private static readonly ProfileDefinition Timber = new("Viga 6x16", "retangular",
        new Dictionary<string, double> { ["b"] = 60, ["h"] = 160 }, "madeira", "D40");

    private static StructuralModel Model(params ProfileDefinition[] profiles) => new() { ProfileDefinitions = profiles };

    [Fact]
    public void ProfilesRoundTrip()
    {
        var json = ModelFile.ToJson(Model(Steel, Timber));
        var copy = ModelFile.FromJson(json, out var migration);
        Assert.Null(migration);
        Assert.Equal([Steel, Timber], copy.ProfileDefinitions);
        Assert.Equal(json, ModelFile.ToJson(copy));

        // Sem perfis, a lista não vai para o arquivo, e o formato 36 abre sem ela.
        var none = ModelFile.ToJson(Model());
        Assert.DoesNotContain("\"profiles\"", none);
        var old = JsonNode.Parse(none)!.AsObject();
        old["format"] = 36;
        Assert.Empty(ModelFile.FromJson(old.ToJsonString()).ProfileDefinitions);
    }

    [Theory]
    [InlineData("designation", "\" \"", "sem designação")]
    [InlineData("shape", "\"\"", "falta o formato")]
    [InlineData("material", "\"ouro\"", "desconhecido")]
    [InlineData("timberClass", "\"D40\"", "só vale para perfil de madeira")]
    [InlineData("dimensions", "{\"d\": 0}", "cota d")]
    [InlineData("dimensions", "{}", "faltam as cotas")]
    public void BadValuesAreRefused(string field, string value, string message)
    {
        var root = JsonNode.Parse(ModelFile.ToJson(Model(Steel)))!.AsObject();
        root["profiles"]![0]![field] = JsonNode.Parse(value);
        var e = Assert.Throws<InvalidDataException>(() => ModelFile.FromJson(root.ToJsonString()));
        Assert.Contains(message, e.Message);
    }

    [Fact]
    public void RepeatedDesignationIsRefused()
    {
        var e = Assert.Throws<InvalidDataException>(() => ModelFile.FromJson(ModelFile.ToJson(Model(Steel, Steel with { Shape = "u" }))));
        Assert.Contains("repetido", e.Message);
    }

    [Fact]
    public void MaterialStrengthRoundTripAndChecks()
    {
        var m = new StructuralModel();
        var a = m.AddNode(1, 0, 0, 0);
        var b = m.AddNode(2, 4, 0, 0);
        var steel = new Material("Aço da obra", 200e6, 77) { Fy = 300e3, Fu = 420e3 };
        m.AddMember(new Member(1, a, b, new Section("Barra", 1e-3, 1e-6, 1e-6, 1e-6), steel));
        var json = ModelFile.ToJson(m);
        Assert.Equal(steel, ModelFile.FromJson(json).Members.Single().Material);

        // Sem resistência, os campos nem vão para o arquivo (vale o nome do catálogo).
        Assert.DoesNotContain("\"fy\"", ModelFile.ToJson(new StructuralModel()));

        foreach (var (fy, fu, message) in new[] { (0.0, 420e3, "maiores que zero"), (300e3, 250e3, "menor que f_y") })
        {
            var root = JsonNode.Parse(json)!.AsObject();
            root["materials"]![0]!["fy"] = fy;
            root["materials"]![0]!["fu"] = fu;
            Assert.Contains(message, Assert.Throws<InvalidDataException>(() => ModelFile.FromJson(root.ToJsonString())).Message);
        }
    }
}
