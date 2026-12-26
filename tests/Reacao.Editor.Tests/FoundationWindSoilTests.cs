using Reacao.Codes.Concrete;
using Reacao.Codes.Concrete.Foundations;
using Reacao.Core.Model;
using Reacao.Editor.Results;
using Xunit;

namespace Reacao.Editor.Tests;

/// <summary>
/// Acréscimo da tensão admissível do solo com o vento como ação variável principal (NBR 6122:2019, 6.3.2): critério do
/// projeto, desligado por padrão, que vale só nas combinações de serviço em que um caso de vento tem o maior coeficiente
/// entre as ações variáveis.
/// </summary>
public sealed class FoundationWindSoilTests
{
    private static StructuralModel Model()
    {
        var m = new StructuralModel();
        var g = m.AddLoadCase(new LoadCase("G") { Nature = LoadNature.Permanent });
        var q = m.AddLoadCase(new LoadCase("Q") { Nature = LoadNature.Variable });
        var w = m.AddLoadCase(new LoadCase("V") { Nature = LoadNature.Wind });
        m.AddCombination("Rara Q", (g, 1.0), (q, 1.0), (w, 0.3));
        m.AddCombination("Rara V", (g, 1.0), (w, 1.0), (q, 0.7));
        m.AddCombination("Só G", (g, 1.0));
        return m;
    }

    [Fact]
    public void Acrescimo_so_com_o_vento_principal()
    {
        var m = Model();
        Assert.Equal(1.15, FoundationChecks.SoilFactor(m, "Rara V", 0.15), 12);
        Assert.Equal(1.0, FoundationChecks.SoilFactor(m, "Rara Q", 0.15), 12);
        Assert.Equal(1.0, FoundationChecks.SoilFactor(m, "Só G", 0.15), 12);
        // Desligado (o padrão do critério) não muda nada.
        Assert.Equal(1.0, FoundationChecks.SoilFactor(m, "Rara V", 0), 12);
        Assert.Equal(0.0, ConcreteCriteria.Default.WindSoilIncrease);
    }

    [Fact]
    public void Chave_do_criterio_em_porcentagem_ate_30()
    {
        Assert.Equal(0.15, ConcreteCriteria.FromOptions(new Dictionary<string, string> { [ConcreteCriteriaKeys.WindSoilIncrease] = "15" }).WindSoilIncrease);
        Assert.Throws<FormatException>(() => ConcreteCriteria.FromOptions(new Dictionary<string, string> { [ConcreteCriteriaKeys.WindSoilIncrease] = "40" }));
    }

    /// <summary>
    /// Sapata 2 × 2 m, carga centrada de serviço: σ = (N + W)/4. Com 15 % a mais só na combinação de vento, a de vento
    /// passa com σ/(1,15·σadm), e a sem vento segue contra σadm: a verificação olha as duas, não só a de maior tensão.
    /// </summary>
    [Fact]
    public void Solo_compara_cada_combinacao_com_o_seu_limite()
    {
        var f = new FootingData(2, 2, 0.6, 0.4, 0.4, 0.05, 30, 300);
        var w = f.Weight;
        var wind = new FoundationLoad("Rara V", false, 1.1 * 1200 - w) { SoilFactor = 1.15 };
        var live = new FoundationLoad("Rara Q", false, 1100 - w);
        var r = FoundationDesigner.Footing(1, f, [wind, live, new("ELU", true, 1500)]);
        var soil = r.Checks.Single(c => c.Id == "SOLO");
        // Vento: 330/(1,15·300) = 0,9565; sem vento: 275/300 = 0,9167. A pior é a de vento.
        Assert.Equal("Rara V", soil.Combination);
        Assert.Equal(330.0 / 345.0, soil.Utilization, 9);
        Assert.Equal(345.0, soil.Trail.All().SelectMany(x => x.Symbols).Single(x => x.Name == "σadm").Value, 9);
        // Sem o acréscimo, a de vento reprovaria (330/300).
        var plain = FoundationDesigner.Footing(1, f, [wind with { SoilFactor = 1 }, live, new("ELU", true, 1500)]).Checks.Single(c => c.Id == "SOLO");
        Assert.Equal(1.1, plain.Utilization, 9);
    }

    /// <summary>
    /// A nota da 6.3.2 lembra o fator de segurança global de 1,6 e, acima de 15 %, que o valor vale só para as obras que o
    /// item lista.
    /// </summary>
    [Theory]
    [InlineData(1.15, false)]
    [InlineData(1.30, true)]
    public void Nota_do_acrescimo_com_o_limite_das_obras_listadas(double factor, bool listed)
    {
        var f = new Foundation(1, FoundationKind.Footing, [new FoundationColumn(1, 0.3, 0.3)], 2.0, 2.0, 0.6, 0.05, 25_000) { SoilPressure = 300 };
        IReadOnlyList<FoundationLoad> Loads(int node) => [new("Rara V", false, 500) { SoilFactor = factor }, new("ELU", true, 700)];
        var r = FoundationDesigner.Check(f, Loads, _ => (0, 0));
        var note = Assert.Single(r.Notes, n => n.Id == "SOLO_VENTO");
        Assert.Contains("1,6", note.Message);
        Assert.Equal(listed, note.Message.Contains("galpões industriais"));
        Assert.Equal("6.3.2", note.Reference!.Item);
        // Sem acréscimo, sem nota.
        Assert.DoesNotContain(FoundationDesigner.Check(f, _ => [new("Rara", false, 500), new("ELU", true, 700)], _ => (0, 0)).Notes, n => n.Id == "SOLO_VENTO");
    }

    /// <summary>
    /// A 6.3.2 vale também para a carga admissível das estacas. Bloco de duas estacas, carga centrada: R = (N + W)/2,
    /// comparada com 1,15·Radm na combinação de vento.
    /// </summary>
    [Fact]
    public void Carga_admissivel_da_estaca_com_vento_principal()
    {
        var cap = new Foundation(7, FoundationKind.PileCap, [new FoundationColumn(1, 0.3, 0.3)], 3.0, 1.0, 0.8, 0.05, 25_000)
        {
            Piles = [new FoundationPile(-1, 0), new FoundationPile(1, 0)], PileDiameter = 0.40, PileCapacity = 800, FillHeight = 0,
        };
        var r = FoundationDesigner.Check(cap, _ => [new("Rara V", false, 1700) { SoilFactor = 1.15 }, new("ELU", true, 2000)], _ => (0, 0));
        var piles = r.Checks.Single(c => c.Id == "ESTACAS");
        var reaction = piles.Trail.All().SelectMany(x => x.Symbols).Single(x => x.Name == "Rmáx").Value;
        Assert.Equal(920.0, piles.Trail.All().SelectMany(x => x.Symbols).Single(x => x.Name == "Radm").Value, 9);
        Assert.Equal(reaction / 920.0, piles.Utilization, 9);
        Assert.True(reaction > 800, "sem o acréscimo a estaca reprovaria");
    }
}
