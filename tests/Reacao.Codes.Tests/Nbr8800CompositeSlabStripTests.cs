using Reacao.Catalogs.Slabs;
using Reacao.Codes.Design;
using Reacao.Codes.Nbr;
using Reacao.Core.Model;

namespace Reacao.Codes.Tests;

/// <summary>
/// Faixa de steel deck do formato 21 ligada ao Anexo N da NBR 8800:2024: a chapa vem do catálogo pelo nome da placa e
/// os esforços da faixa de 0,40 m passam a um metro. Os valores de referência são as próprias funções do Anexo N com
/// os esforços já por metro (conferidas em Nbr8800CompositeSlabTests).
/// </summary>
public class Nbr8800CompositeSlabStripTests
{
    private sealed class Forces(params SectionForces[] stations) : IDesignForces
    {
        public IReadOnlyList<DesignCombination> Combinations { get; } = [new("ELU", true), new("ELS", false)];

        public IReadOnlyList<SectionForces> Stations(int memberId, string combination) => combination == "ELU" ? stations : [];
    }

    private static readonly SlabSystem Deck = new(SlabType.SteelDeck) { Product = "MF-50", Topping = 0.10, Composite = true, StripWidth = 0.40 };

    // Faixa biapoiada de 3 m: 8 kN·m no meio e 6 kN nos apoios, isto é, 20 kN·m/m e 15 kN/m.
    private static readonly Forces Strip = new(new SectionForces(0, 0, 0, 6, 0, 0, 0), new SectionForces(1.5, 0, 0, 0, 0, 8, 0), new SectionForces(3, 0, 0, -6, 0, 0, 0));

    [Fact]
    public void Faixa_verificada_por_metro()
    {
        var data = new DeckSlabData(0.80, 25e3, 280e3, M: 100e3, K: 100);
        var r = Nbr8800CompositeSlabStrip.Check(7, Deck, data, 3.0, Strip);

        var deck = (SteelDeck)SlabCatalog.Embedded.Find("MF-50")!;
        var section = DeckSection.FromCatalog(deck, 0.80);
        var slab = new CompositeSlab(0.10, 25e3, 0, section.Height);
        var moment = r.Checks.Single(c => c.Id == "nbr8800.lajemista.momento");
        Assert.Equal(20 / Nbr8800CompositeSlab.PositiveMoment(section, slab, 280e3).Resistance, moment.Utilization, 9);
        Assert.Equal(1.5, moment.X);
        var mk = r.Checks.Single(c => c.Id == "nbr8800.lajemista.mk");
        Assert.Equal(15 / Nbr8800CompositeSlab.LongitudinalShear(section, slab, 100e3, 100, 1.25, 0.75).Resistance, mk.Utilization, 9);
        Assert.Contains(r.Checks, c => c.Id == "nbr8800.lajemista.cortante");
        Assert.Equal(CheckStatus.Ok, r.Status);
        Assert.Equal("ELU", moment.Combination);
        // O que o Anexo N pede e a faixa não verifica fica como pendência, não some.
        Assert.Contains(r.Pending(), n => n.Id == PendingChecks.CompositeSlabOmissions);
    }

    [Fact]
    public void Sem_m_k_fica_a_nota_e_forma_perdida_e_recusada()
    {
        var r = Nbr8800CompositeSlabStrip.Check(7, Deck, new DeckSlabData(0.80, 25e3, 280e3), 3.0, Strip);
        Assert.DoesNotContain(r.Checks, c => c.Id == "nbr8800.lajemista.mk");
        Assert.Contains(r.Notes, n => n.Id == "SEM_MK");
        Assert.NotEqual(CheckStatus.NotChecked, r.Status);

        var lost = Nbr8800CompositeSlabStrip.Check(7, Deck with { Composite = false }, new DeckSlabData(0.80, 25e3, 280e3), 3.0, Strip);
        Assert.Equal(CheckStatus.NotChecked, lost.Status);
        var unknown = Nbr8800CompositeSlabStrip.Check(7, Deck with { Product = "XYZ" }, new DeckSlabData(0.80, 25e3, 280e3), 3.0, Strip);
        Assert.Contains(unknown.Notes, n => n.Id == "CHAPA_FORA_DO_CATALOGO");
    }
}
