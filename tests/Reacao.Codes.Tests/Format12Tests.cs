using System.Text.Json.Nodes;
using Reacao.Core.IO;
using Reacao.Core.Model;
using Reacao.Core.Preprocessing;

namespace Reacao.Codes.Tests;

/// <summary>
/// Formato 12 (ADR 0056): pares de contraventamento e seções intermediárias da barra (mísulas). Ida e volta, leitura
/// de arquivo anterior, recusa de pares inválidos e passagem pelo modelo de análise.
/// </summary>
public class Format12Tests
{
    private static readonly Material Steel = new("aço", 200e6, 0.0, 77e6) { Kind = MaterialKind.Steel };
    private static readonly Section Rod = new("Ø16", 2e-4, 1e-9, 1e-9, 2e-9);
    private static readonly Section Beam = new("V 20x60", 0.12, 3.6e-3, 4e-4, 1e-3);
    private static readonly Section Haunch = new("V 20x90", 0.18, 1.2e-2, 6e-4, 2e-3);

    /// <summary>Quadro 6 × 4 m com o X de tirantes (barras 3 e 4) e a viga com mísulas de 1 m nas duas pontas.</summary>
    private static StructuralModel Frame()
    {
        var m = new StructuralModel();
        m.AddNode(1, 0, 0, 0);
        m.AddNode(2, 6, 0, 0);
        m.AddNode(3, 0, 0, 4);
        m.AddNode(4, 6, 0, 4);
        m.AddMember(new Member(1, m.GetNode(1), m.GetNode(3), Beam, Steel));
        m.AddMember(new Member(2, m.GetNode(2), m.GetNode(4), Beam, Steel));
        m.AddMember(new Member(3, m.GetNode(1), m.GetNode(4), Rod, Steel, MemberBehavior.Truss) { AxialLimit = AxialLimit.TensionOnly });
        m.AddMember(new Member(4, m.GetNode(2), m.GetNode(3), Rod, Steel, MemberBehavior.Truss) { AxialLimit = AxialLimit.TensionOnly });
        m.AddMember(new Member(5, m.GetNode(3), m.GetNode(4), Haunch, Steel)
        {
            SectionStations = new[] { new SectionStation(1.0, Beam), new SectionStation(5.0, Beam) },
        });
        m.AddBracingPair(4, 3);
        return m;
    }

    [Fact]
    public void RoundTripAndAnalysisModel()
    {
        var model = Frame();
        var json = ModelFile.ToJson(model);
        Assert.Contains($"\"format\": {ModelFile.FormatVersion}", json);
        Assert.Contains("\"bracingPairs\"", json);
        Assert.Contains("\"stations\"", json);

        var copy = ModelFile.FromJson(json, out var migration);
        Assert.Null(migration);
        Assert.Equal(new BracingPair(3, 4), copy.BracingPairs.Single());
        var st = copy.GetMember(5).SectionStations!;
        Assert.Equal(new[] { 1.0, 5.0 }, st.Select(x => x.Position));
        Assert.All(st, x => Assert.Equal(Beam, x.Section));
        Assert.Equal(Haunch, copy.GetMember(5).Section);
        Assert.Equal(json, ModelFile.ToJson(copy));

        // O modelo de análise é montado pelo arquivo: o par e as mísulas precisam chegar ao motor.
        var analysis = AnalysisModel.Build(model);
        Assert.Single(analysis.Model.BracingPairs);
        Assert.Equal(2, analysis.Model.GetMember(5).SectionStations!.Count);
    }

    [Fact]
    public void OlderFileAndInvalidPairs()
    {
        var model = Frame();
        model.RemoveBracingPair(3);
        var plain = ModelFile.ToJson(new StructuralModel());
        var root = JsonNode.Parse(plain)!.AsObject();
        root["format"] = 11;
        var old = ModelFile.FromJson(root.ToJsonString(), out var fromV11);
        Assert.Equal((11, ModelFile.FormatVersion), (fromV11!.FromVersion, fromV11.ToVersion));
        Assert.Empty(old.BracingPairs);

        var json = ModelFile.ToJson(model);
        Assert.DoesNotContain("bracingPairs", json);
        string With(params int[][] pairs)
        {
            var r = JsonNode.Parse(json)!.AsObject();
            r["bracingPairs"] = new JsonArray(pairs.Select(p => (JsonNode)new JsonArray(p.Select(i => (JsonNode)i).ToArray())).ToArray());
            return r.ToJsonString();
        }

        Assert.Single(ModelFile.FromJson(With(new[] { 3, 4 })).BracingPairs);
        Assert.Throws<InvalidDataException>(() => ModelFile.FromJson(With(new[] { 3, 9 })));      // barra não existe
        Assert.Throws<InvalidDataException>(() => ModelFile.FromJson(With(new[] { 3, 3 })));      // a mesma barra
        Assert.Throws<InvalidDataException>(() => ModelFile.FromJson(With(new[] { 1, 2 })));      // não são de um só sentido
        Assert.Throws<InvalidDataException>(() => ModelFile.FromJson(With(new[] { 3, 4 }, new[] { 4, 3 }))); // repetido
        Assert.Throws<InvalidDataException>(() => ModelFile.FromJson(With(new[] { 3 })));         // incompleto
    }
}
