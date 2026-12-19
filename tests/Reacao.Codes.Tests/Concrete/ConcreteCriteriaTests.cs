using Reacao.Codes.Concrete;

namespace Reacao.Codes.Tests.Concrete;

/// <summary>
/// Leitura das opções <c>concrete.*</c> do critério (formato 14). Os cobrimentos esperados são linhas da Tabela 7.2 da
/// ABNT NBR 6118:2023 (concreto armado).
/// </summary>
public class ConcreteCriteriaTests
{
    [Fact]
    public void MissingKeysUseDefaults()
    {
        var c = ConcreteCriteria.FromOptions(new Dictionary<string, string> { ["outra.chave"] = "x" });
        Assert.Equal(ConcreteCriteria.Default, c);
        // Viga em CAA II: 30 mm.
        Assert.Equal(0.030, c.NominalCover(ConcreteKind.Reinforced, CoverElement.BeamOrColumn), 9);
    }

    [Fact]
    public void ReadsAllKeys()
    {
        var c = ConcreteCriteria.FromOptions(new Dictionary<string, string>
        {
            [ConcreteCriteriaKeys.Exposure] = "3",
            [ConcreteCriteriaKeys.RigorousControl] = "true",
        });
        Assert.Equal(ExposureClass.III, c.Exposure);
        // Laje CAA III: 35 mm, menos 5 mm do controle rigoroso.
        Assert.Equal(0.030, c.NominalCover(ConcreteKind.Reinforced, CoverElement.Slab), 9);

        var given = ConcreteCriteria.FromOptions(new Dictionary<string, string> { [ConcreteCriteriaKeys.Cover] = "0.045" });
        Assert.Equal(0.045, given.NominalCover(ConcreteKind.Reinforced, CoverElement.Slab), 9);
        Assert.Equal(0.050, given.NominalCover(ConcreteKind.Reinforced, CoverElement.Slab, barDiameterMm: 50), 9);
    }

    [Theory]
    [InlineData(ConcreteCriteriaKeys.Exposure, "5")]
    [InlineData(ConcreteCriteriaKeys.Exposure, "II")]
    [InlineData(ConcreteCriteriaKeys.Cover, "0")]
    [InlineData(ConcreteCriteriaKeys.Cover, "3,5")]
    [InlineData(ConcreteCriteriaKeys.RigorousControl, "sim")]
    public void InvalidValuesNameTheKey(string key, string value)
    {
        var ex = Assert.Throws<FormatException>(() => ConcreteCriteria.FromOptions(new Dictionary<string, string> { [key] = value }));
        Assert.Contains(key, ex.Message);
    }
}
