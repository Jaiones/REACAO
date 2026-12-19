using System.Text.Json.Nodes;
using Reacao.Core.IO;
using Reacao.Core.Model;

namespace Reacao.Codes.Tests;

/// <summary>
/// Formato 16 (ADR 0240): imperfeição geométrica por desaprumo e casos sísmicos por espectro. Ida e volta, espectro
/// por fórmula gravado por pontos, arquivo do 15 e recusas. A interpolação confere com a do <c>ResponseSpectrum</c>.
/// </summary>
public class Format16Tests
{
    /// <summary>Espectro por fórmula, como o da norma: 2,5·ag até 0,5 s e 1,25·ag/T depois.</summary>
    private sealed class Formula : IDesignSpectrum, ISpectrumParameters
    {
        public double Acceleration(double period) => period <= 0.5 ? 2.5 : 1.25 / period;
        public IReadOnlyDictionary<string, string>? Parameters => new Dictionary<string, string> { ["norma"] = "teste", ["ag"] = "1" };
    }

    private static StructuralModel Model()
    {
        var m = new StructuralModel();
        m.Analysis = new AnalysisSettings { Imperfection = new SwayImperfection(-1, 0) };
        m.SeismicCases =
        [
            new SeismicCase("Sismo X", new TabulatedSpectrum([0, 0.5, 2], [2.5, 2.5, 0.625], 9.81)) { FactorY = 0.3 },
            new SeismicCase("Sismo norma", new Formula()) { Directions = DirectionCombination.Percent30, Damping = 0.02 },
        ];
        return m;
    }

    [Fact]
    public void RoundTripAndFormulaSpectrumBecomesPoints()
    {
        var json = ModelFile.ToJson(Model());
        Assert.Contains($"\"format\": {ModelFile.FormatVersion}", json);
        Assert.Contains("\"imperfection\"", json);
        Assert.Contains("\"directions\": \"percent30\"", json);
        Assert.DoesNotContain("factorZ", json); // padrão 0 omitido

        var copy = ModelFile.FromJson(json, out var migration);
        Assert.Null(migration);
        Assert.Equal(new SwayImperfection(-1, 0, 333), copy.Analysis.Imperfection);
        Assert.Equal(json, ModelFile.ToJson(copy));

        var x = copy.SeismicCases[0];
        Assert.Equal((1.0, 0.3, 0.0, 0.05), (x.FactorX, x.FactorY, x.FactorZ, x.Damping));
        Assert.Equal(9.81 * (2.5 + 0.5 * (0.625 - 2.5)), x.Spectrum.Acceleration(1.25), 12); // meio do trecho 0,5–2 s
        Assert.Equal(9.81 * 0.625, x.Spectrum.Acceleration(5), 12); // constante fora da faixa

        var formula = (TabulatedSpectrum)copy.SeismicCases[1].Spectrum;
        Assert.Equal(201, formula.Periods.Count);
        Assert.Equal(1.25 / 2, formula.Acceleration(2), 12); // ponto da amostra
        Assert.Equal("teste", formula.Source!["norma"]);
        Assert.Equal((DirectionCombination.Percent30, 0.02), (copy.SeismicCases[1].Directions, copy.SeismicCases[1].Damping));
    }

    [Fact]
    public void Format15FileAndBadValues()
    {
        var root = JsonNode.Parse(ModelFile.ToJson(new StructuralModel()))!.AsObject();
        root["format"] = 15;
        var old = ModelFile.FromJson(root.ToJsonString(), out var fromV15);
        Assert.Equal((15, ModelFile.FormatVersion), (fromV15!.FromVersion, fromV15.ToVersion));
        Assert.Null(old.Analysis.Imperfection);
        Assert.Empty(old.SeismicCases);

        var json = ModelFile.ToJson(Model());
        Assert.Contains("crescentes", Assert.Throws<InvalidDataException>(() => ModelFile.FromJson(json.Replace("0.5,", "2.5,"))).Message);
        Assert.Contains("srss ou percent30",
            Assert.Throws<InvalidDataException>(() => ModelFile.FromJson(json.Replace("\"percent30\"", "\"cqc\""))).Message);
        Assert.Contains("repetido", Assert.Throws<InvalidDataException>(() => ModelFile.FromJson(json.Replace("Sismo norma", "Sismo X"))).Message);
        Assert.Contains("razão", Assert.Throws<InvalidDataException>(() => ModelFile.FromJson(json.Replace("\"ratio\": 333", "\"ratio\": 0"))).Message);
    }
}
