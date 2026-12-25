using System.Text.Json.Nodes;
using Reacao.Core.IO;
using Reacao.Core.Meshing;
using Reacao.Core.Model;

namespace Reacao.Codes.Tests;

/// <summary>Formato 47 (ADR 0271): furos na alma da barra.</summary>
public class Format47Tests
{
    private static readonly MemberWebOpening Round = new(1.5, 0, 0.1, 0.1, WebOpeningShape.Circle);
    private static readonly MemberWebOpening Reinforced = new(4.5, 0.02, 0.3, 0.15, WebOpeningShape.Rectangle, 0.016,
        new WebOpeningReinforcement(0.05, 0.008, 0.075, true));

    private static StructuralModel Model(params MemberWebOpening[] openings)
    {
        var m = new StructuralModel();
        var a = m.AddNode(1, 0, 0, 3);
        var b = m.AddNode(2, 6, 0, 3);
        var section = new Section("V", 6e-3, 1e-4, 1e-5, 1e-7) { Bounds = new SectionBounds(-0.1, 0.1, -0.2, 0.2) };
        m.AddMember(new Member(1, a, b, section, new Material("A", 200e6, 77, 77e6)) { WebOpenings = openings });
        return m;
    }

    [Fact]
    public void WebOpeningsRoundTrip()
    {
        var json = ModelFile.ToJson(Model(Round, Reinforced));
        var back = ModelFile.FromJson(json, out var migration).Members.Single();
        Assert.Null(migration);
        Assert.Equal([Round, Reinforced], back.WebOpenings);
        Assert.Single(json.Split("cornerRadius").Skip(1)); // canto vivo (0) não vai para o arquivo

        // Sem furos, nada vai para o arquivo, e o formato 46 abre sem furos.
        var none = ModelFile.ToJson(Model());
        Assert.DoesNotContain("webOpenings", none);
        var old = JsonNode.Parse(none)!.AsObject();
        old["format"] = 46;
        Assert.Empty(ModelFile.FromJson(old.ToJsonString()).Members.Single().WebOpenings);
    }

    [Theory]
    [InlineData("width", -0.1, "maiores que zero")]
    [InlineData("position", 5.98, "sai da barra")]
    [InlineData("height", 0.45, "mais alto que a seção")]
    [InlineData("cornerRadius", 0.2, "raio do canto")]
    public void BadWebOpeningIsRefused(string field, double value, string message)
    {
        var file = JsonNode.Parse(ModelFile.ToJson(Model(Reinforced)))!.AsObject();
        file["members"]![0]!["webOpenings"]![0]![field] = value;
        var e = Assert.Throws<InvalidDataException>(() => ModelFile.FromJson(file.ToJsonString()));
        Assert.Contains(message, e.Message);
    }

    [Fact]
    public void SplittingTheMemberKeepsEachOpeningOnItsPiece()
    {
        // Nó no meio (x = 3 m): o furo de 1,5 m fica no 1º trecho e o de 4,5 m passa ao 2º, a 1,5 m do início dele.
        var m = Model(Round, Reinforced);
        m.AddNode(3, 3, 0, 3);
        var pieces = PanelMesher.SplitMembersAtNodes(m)[1];
        Assert.Equal([Round], pieces[0].WebOpenings);
        Assert.Equal([Reinforced with { Position = 1.5 }], pieces[1].WebOpenings);
    }
}
