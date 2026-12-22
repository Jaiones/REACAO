using System.Text.Json.Nodes;
using Reacao.Core.IO;
using Reacao.Core.Model;

namespace Reacao.Codes.Tests;

/// <summary>Formato 43 (ADR 0267): sapata piramidal, com altura na borda e folga do topo em volta do pilar.</summary>
public class Format43Tests
{
    private static StructuralModel Model(Func<Foundation, Foundation> edit)
    {
        var m = new StructuralModel();
        m.AddNode(1, 0, 0, 0);
        m.Foundations = [edit(new Foundation(1, FoundationKind.Footing, [new FoundationColumn(1, 0.2, 0.4)], 1.6, 1.8, 0.6, 0.05, 25e3) { SoilPressure = 200 })];
        return m;
    }

    [Fact]
    public void SlopedFootingRoundTrip()
    {
        var back = ModelFile.FromJson(ModelFile.ToJson(Model(f => f with { EdgeHeight = 0.25, TopMargin = 0.025 })), out var migration).Foundations.Single();
        Assert.Null(migration);
        Assert.Equal(0.25, back.EdgeHeight);
        Assert.Equal(0.025, back.TopMargin);
        Assert.True(back.IsSloped);

        // Sem os campos, altura constante; o formato 42 abre igual.
        var flat = ModelFile.ToJson(Model(f => f));
        Assert.DoesNotContain("edgeHeight", flat);
        Assert.DoesNotContain("topMargin", flat);
        var old = JsonNode.Parse(flat)!.AsObject();
        old["format"] = 42;
        var f42 = ModelFile.FromJson(old.ToJsonString()).Foundations.Single();
        Assert.Null(f42.EdgeHeight);
        Assert.False(f42.IsSloped);
    }

    public static TheoryData<string> Bad => new() { "borda acima", "borda no cobrimento", "folga sem borda", "folga negativa", "topo fora", "bloco" };

    [Theory]
    [MemberData(nameof(Bad))]
    public void BadSlopedFootingIsRefused(string which)
    {
        Func<Foundation, Foundation> edit = which switch
        {
            "borda acima" => f => f with { EdgeHeight = 0.7 },
            "borda no cobrimento" => f => f with { EdgeHeight = 0.05 },
            "folga sem borda" => f => f with { TopMargin = 0.025 },
            "folga negativa" => f => f with { EdgeHeight = 0.25, TopMargin = -0.01 },
            "topo fora" => f => f with { EdgeHeight = 0.25, TopMargin = 0.05, OffsetX = 0.7 }, // 0,7 + 0,1 + 0,05 > 0,8
            _ => f => f with { Kind = FoundationKind.PileCap, SoilPressure = null, Piles = [new(0, 0)], PileDiameter = 0.3, PileCapacity = 300, EdgeHeight = 0.25 },
        };
        Assert.Throws<InvalidDataException>(() => ModelFile.FromJson(ModelFile.ToJson(Model(edit))));
    }

    [Fact]
    public void RotatedFootingChecksTheTopAlongItsOwnAxes()
    {
        // Girada 90°: o deslocamento em Y cai no eixo a (A/2 = 0,8 ≥ 0,65 + 0,1 + 0,05).
        var ok = Model(f => f with { EdgeHeight = 0.25, TopMargin = 0.05, Rotation = Math.PI / 2, OffsetY = 0.65 }).Foundations.Single();
        Assert.Empty(ok.Validate());
        Assert.NotEmpty((ok with { OffsetY = 0.7 }).Validate());
    }
}
