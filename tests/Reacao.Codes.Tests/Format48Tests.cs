using System.Text.Json.Nodes;
using Reacao.Core.IO;
using Reacao.Core.Model;

namespace Reacao.Codes.Tests;

/// <summary>Formato 48 (ADR 0272): f_ck e classe do material.</summary>
public class Format48Tests
{
    private static StructuralModel Model(Material material)
    {
        var m = new StructuralModel();
        var a = m.AddNode(1, 0, 0, 0);
        var b = m.AddNode(2, 0, 0, 3);
        m.AddMember(new Member(1, a, b, new Section("R", 0.06, 4.5e-4, 2e-4, 5e-4), material));
        return m;
    }

    private static readonly Material Concrete = new("Concreto", 26.8e6, 25, 11.2e6) { Kind = MaterialKind.CastInPlaceConcrete, Fck = 35e3, Grade = "C35" };

    [Fact]
    public void FckAndGradeRoundTrip()
    {
        var json = ModelFile.ToJson(Model(Concrete));
        Assert.Contains("\"fck\"", json);
        Assert.Contains("\"grade\": \"C35\"", json);
        var back = ModelFile.FromJson(json, out var migration).FindMember(1)!.Material;
        Assert.Null(migration);
        Assert.Equal(35e3, back.Fck);
        Assert.Equal("C35", back.Grade);

        // Sem os campos nada vai para o arquivo, e o formato 47 abre com eles nulos (a norma segue pelo nome).
        var none = ModelFile.ToJson(Model(new Material("C30", 27e6, 25)));
        Assert.DoesNotContain("fck", none);
        Assert.DoesNotContain("grade", none);
        var old = JsonNode.Parse(none)!.AsObject();
        old["format"] = 47;
        var material = ModelFile.FromJson(old.ToJsonString()).FindMember(1)!.Material;
        Assert.Null(material.Fck);
        Assert.Null(material.Grade);
    }

    [Theory]
    [InlineData("fck", 0.0, "f_ck")]
    [InlineData("fck", -20e3, "f_ck")]
    [InlineData("grade", " ", "classe")]
    public void InvalidValuesAreRefused(string field, object value, string message)
    {
        var file = JsonNode.Parse(ModelFile.ToJson(Model(Concrete)))!.AsObject();
        file["materials"]![0]![field] = value is string s ? JsonValue.Create(s) : JsonValue.Create((double)value);
        var e = Assert.Throws<InvalidDataException>(() => ModelFile.FromJson(file.ToJsonString()));
        Assert.Contains(message, e.Message);
    }

    [Fact]
    public void CsvCarriesFckAndGrade()
    {
        var csv = ModelCsv.Write(Model(Concrete));
        var back = ModelCsv.Read(csv).Model!.FindMember(1)!.Material;
        Assert.Equal(35e3, back.Fck);
        Assert.Equal("C35", back.Grade);
    }
}
