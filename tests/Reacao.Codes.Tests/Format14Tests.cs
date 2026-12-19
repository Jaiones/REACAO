using System.Text.Json.Nodes;
using Reacao.Core.IO;
using Reacao.Core.Model;

namespace Reacao.Codes.Tests;

/// <summary>
/// Formato 14 (ADR 0058): critérios de projeto por material e tipo de barra e, na barra, o critério com os campos
/// próprios. Ida e volta, herança, migração do 13 (o projeto de cada barra não muda) e recusa de arquivos inconsistentes.
/// </summary>
public class Format14Tests
{
    private static readonly Material Steel = new("aço", 200e6, 0.3, 77) { Kind = MaterialKind.Steel };
    private static readonly Material Concrete = new("C30", 26e6, 0.2, 25) { Kind = MaterialKind.CastInPlaceConcrete };
    private static readonly Section S = new("P", 0.01, 1e-5, 1e-5, 2e-5);

    private static readonly MemberDesign BeamCriterion = new()
    {
        Role = MemberRole.Beam,
        Deflection = new DeflectionLimits { Total = new DeflectionLimit(250) },
        LateralBuckling = new LateralBuckling { Cb = 1.0 },
    };

    /// <summary>Duas vigas de aço, uma coluna de aço sem critério e uma viga de concreto.</summary>
    private static StructuralModel Model(int format)
    {
        var m = new StructuralModel();
        for (var i = 1; i <= 5; i++)
            m.AddNode(i, 6 * (i - 1), 0, 3);
        m.AddMember(new Member(1, m.GetNode(1), m.GetNode(2), S, Steel) { Design = new MemberDesign { Role = MemberRole.Beam, CheckOnly = true } });
        m.AddMember(new Member(2, m.GetNode(2), m.GetNode(3), S, Steel)
        {
            Design = new MemberDesign { Role = MemberRole.Column, BucklingY = BucklingAxis.WithFactor(2) },
        });
        m.AddMember(new Member(3, m.GetNode(3), m.GetNode(4), S, Steel));
        m.AddMember(new Member(4, m.GetNode(4), m.GetNode(5), S, Concrete) { Design = new MemberDesign { Role = MemberRole.Beam } });
        if (format >= 14)
        {
            m.SetDesignCriterion(new DesignCriterion("Viga de cobertura", MaterialKind.Steel, BeamCriterion)
            {
                Options = new Dictionary<string, string> { ["flechaAtiva"] = "350" },
            });
        }

        return m;
    }

    [Fact]
    public void RoundTripAndInheritance()
    {
        var model = Model(14);
        var link = new CriterionLink("viga de cobertura") { Own = ["deflection.total.ratio"], Options = new Dictionary<string, string> { ["flechaAtiva"] = "500" } };
        var beam = model.GetMember(1);
        model.RemoveMember(1);
        model.AddMember(new Member(1, beam.Start, beam.End, S, Steel)
        {
            Design = new MemberDesign { Role = MemberRole.Beam, Deflection = new DeflectionLimits { Total = new DeflectionLimit(400) } },
            Criterion = link,
        });

        var json = ModelFile.ToJson(model);
        Assert.Contains($"\"format\": {ModelFile.FormatVersion}", json);
        Assert.Contains("\"designCriteria\"", json);
        Assert.Contains("\"name\": \"Viga de cobertura\"", json); // o nome do critério, como foi criado

        var copy = ModelFile.FromJson(json, out var migration);
        Assert.Null(migration);
        Assert.Equal(json, ModelFile.ToJson(copy));
        var effective = copy.EffectiveDesign(copy.GetMember(1));
        Assert.Equal(400, effective.Deflection!.Total!.Ratio); // ajuste da barra
        Assert.Equal(1.0, effective.LateralBuckling!.Cb); // herdado do critério
        Assert.Equal("500", copy.EffectiveDesignOptions(copy.GetMember(1))["flechaAtiva"]);
        Assert.Equal(MemberDesign.Default, copy.EffectiveDesign(copy.GetMember(3))); // sem critério, sem projeto

        Assert.Throws<InvalidOperationException>(() => copy.RemoveDesignCriterion("Viga de cobertura"));
    }

    [Fact]
    public void Format13MembersBecomeOwnAdjustmentsWithoutChangingTheirDesign()
    {
        var model = Model(13);
        var before = model.Members.ToDictionary(m => m.Id, m => m.Design ?? MemberDesign.Default);
        var root = JsonNode.Parse(ModelFile.ToJson(model))!.AsObject();
        root["format"] = 13;
        foreach (var m in root["members"]!.AsArray())
            m!.AsObject().Remove("criterion");
        root.Remove("designCriteria");

        var migrated = ModelFile.FromJson(root.ToJsonString(), out var migration);
        Assert.Equal((13, ModelFile.FormatVersion), (migration!.FromVersion, migration.ToVersion));
        Assert.Contains(migration.Notes, n => n.Contains("3 barra(s) de aço"));
        Assert.Equal(new[] { "Aço, viga", "Aço, pilar", "Aço, genérica" }, migrated.DesignCriteria.Select(c => c.Name));
        foreach (var m in migrated.Members)
            Assert.Equal(before[m.Id], migrated.EffectiveDesign(m));

        Assert.Equal(new[] { "checkOnly" }, migrated.GetMember(1).Criterion!.Own);
        Assert.Equal(new[] { "buckling.y.factor" }, migrated.GetMember(2).Criterion!.Own);
        Assert.Null(migrated.GetMember(3).Criterion!.Own);
        Assert.Null(migrated.GetMember(4).Criterion); // concreto: espera os critérios da NBR 6118

        var again = ModelFile.FromJson(ModelFile.ToJson(migrated), out var second);
        Assert.Null(second);
        Assert.Equal(ModelFile.ToJson(migrated), ModelFile.ToJson(again));
    }

    [Fact]
    public void InconsistentFilesAreRefused()
    {
        var model = Model(14);
        var json = ModelFile.ToJson(model);
        JsonObject Root() => JsonNode.Parse(json)!.AsObject();

        var missing = Root();
        missing["members"]![0]!["criterion"] = new JsonObject { ["name"] = "Não existe" };
        Assert.Contains("não existe", Assert.Throws<InvalidDataException>(() => ModelFile.FromJson(missing.ToJsonString())).Message);

        var badField = Root();
        badField["members"]![0]!["criterion"] = new JsonObject { ["name"] = "Viga de cobertura", ["own"] = new JsonArray("Cor") };
        Assert.Contains("\"Cor\"", Assert.Throws<InvalidDataException>(() => ModelFile.FromJson(badField.ToJsonString())).Message);

        var repeated = Root();
        var list = repeated["designCriteria"]!.AsArray();
        list.Add(list[0]!.DeepClone());
        Assert.Contains("repetido", Assert.Throws<InvalidDataException>(() => ModelFile.FromJson(repeated.ToJsonString())).Message);

        Assert.Throws<ArgumentException>(() => model.SetDesignCriterion(new DesignCriterion("Terça", MaterialKind.Steel, new MemberDesign
        {
            LateralBuckling = new LateralBuckling { Top = new FlangeBracing { BracePositions = [1.5] } },
        })));
    }

    [Fact]
    public void CriteriaKeysOfTheCodesAreFieldsOfTheFile()
    {
        // Contrato 4.2b (Normas): toda chave de campo de critério precisa poder ser ajuste próprio da barra.
        var keys = typeof(Reacao.Codes.Design.CriteriaKeys).GetFields().Select(f => (string)f.GetRawConstantValue()!).ToList();
        Assert.NotEmpty(keys);
        Assert.All(keys, k => Assert.Contains(k, MemberDesign.Fields));
    }
}
