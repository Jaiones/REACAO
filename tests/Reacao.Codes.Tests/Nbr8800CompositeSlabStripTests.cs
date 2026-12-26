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

        public SectionForces[] Service { get; init; } = [];

        public IReadOnlyList<SectionForces> Stations(int memberId, string combination) => combination == "ELU" ? stations : combination == "ELS" ? Service : [];

        public Dictionary<string, double> CaseDeflections { get; } = [];

        public (double Z, double Y)? CaseDeflectionLocal(int memberId, string loadCase) =>
            CaseDeflections.TryGetValue(loadCase, out var d) ? (d, 0) : null;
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
        // Fase inicial (N.2), à mão, MF-50 de 0,80 mm: g = 78,5·997e-6 + 25·(0,10 + 0,05·b_n/p) kN/m²; M_Rd = 14.599 mm³/m·280 MPa/1,10 =
        // 3,72 kN·m/m contra (1,4·g + 1,5)·3²/8 ≈ 6,4 em 3 m (não passa sem escora) e 2,9 em 2 m (passa).
        var propping = Assert.Single(r.Pending());
        Assert.Equal(PendingChecks.DeckPropping, propping.Id);
        Assert.Contains("3,72 kN·m/m", propping.Message.Replace('.', ','), StringComparison.Ordinal);
        Assert.DoesNotContain(Nbr8800CompositeSlabStrip.Check(7, Deck, data, 2.0, Strip).Notes, n => n.Id == PendingChecks.DeckPropping);
        // Biapoiada: a armadura de retração (0,1 % de 100 mm × 1000 mm = 100 mm²/m) e a punção ficam como nota.
        Assert.Contains("A_s ≥ 100 mm²/m", r.Notes.Single(n => n.Id == "LAJE_MISTA_RETRACAO").Message, StringComparison.Ordinal);
        Assert.Contains(r.Notes, n => n.Id == "LAJE_MISTA_PUNCAO");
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

    [Fact]
    public void Flecha_das_variaveis_contra_L_350_e_laje_continua_fica_pendente()
    {
        // N.3.2.2: δ_q = 4 + 2 mm (dois casos variáveis, em módulo) contra 3000/350 = 8,571 mm.
        var strip = new Forces(Strip.Stations(7, "ELU").ToArray());
        strip.CaseDeflections["Q1"] = -0.004;
        strip.CaseDeflections["Q2"] = 0.002;
        var data = new DeckSlabData(0.80, 25e3, 280e3);
        var r = Nbr8800CompositeSlabStrip.Check(7, Deck, data, 3.0, strip, variableCases: ["Q1", "Q2"]);
        Assert.Equal(0.006 / (3.0 / 350), r.Checks.Single(c => c.Id == "nbr8800.lajemista.flecha").Utilization, 9);
        // Caso sem flecha na fonte: nota, não conta.
        var blind = Nbr8800CompositeSlabStrip.Check(7, Deck, data, 3.0, strip, variableCases: ["Q1", "Q3"]);
        Assert.DoesNotContain(blind.Checks, c => c.Id == "nbr8800.lajemista.flecha");
        Assert.Contains(blind.Notes, n => n.Id == "LAJE_MISTA_FLECHA");

        // Faixa contínua (momento dos dois sinais): o positivo vai ao Anexo N e o negativo, −4 kN·m em 0,40 m = 10 kN·m/m,
        // vira pendência da armadura negativa.
        var continuous = new Forces(new SectionForces(0, 0, 0, 6, 0, -4, 0), new SectionForces(1.5, 0, 0, 0, 0, 3, 0), new SectionForces(3, 0, 0, -6, 0, 0, 0));
        var c = Nbr8800CompositeSlabStrip.Check(7, Deck, data, 3.0, continuous);
        var deck = (SteelDeck)SlabCatalog.Embedded.Find("MF-50")!;
        var section = DeckSection.FromCatalog(deck, 0.80);
        var slab = new CompositeSlab(0.10, 25e3, 0, section.Height);
        Assert.Equal(7.5 / Nbr8800CompositeSlab.PositiveMoment(section, slab, 280e3).Resistance, c.Checks.Single(x => x.Id == "nbr8800.lajemista.momento").Utilization, 9);
        Assert.Contains("10 kN·m/m", Assert.Single(c.Pending(), n => n.Id == PendingChecks.CompositeSlabHogging).Message, StringComparison.Ordinal);
        Assert.DoesNotContain(c.Notes, n => n.Id == "LAJE_MISTA_RETRACAO");
    }

    [Fact]
    public void Puncao_sob_carga_concentrada()
    {
        // N.3.1.4 à mão, MF-50 com 0,80 mm, t_c = 100 mm, f_ck = 25 MPa, carga de 200 × 200 mm. Sem armadura transversal,
        // ρ_s = 0 e τ_Rd = 0,30·f_ctd; perímetro da Figura N.6 com os cantos em quarto de elipse (t_c, d_F).
        var deck = (SteelDeck)SlabCatalog.Embedded.Find("MF-50")!;
        var section = DeckSection.FromCatalog(deck, 0.80);
        var slab = new CompositeSlab(0.10, 25e3, 0, section.Height);
        var dF = 0.10 + section.Height - section.Centroid;
        var d1 = (dF + 0.10) / 2;
        var fctd = 0.21 * Math.Pow(25, 2.0 / 3) / 1.4;
        var ellipse = Math.PI * (3 * (0.10 + dF) - Math.Sqrt((3 * 0.10 + dF) * (0.10 + 3 * dF)));
        var ucr = 0.8 + ellipse;
        Assert.Equal(ucr * d1 * 0.30 * fctd * 1000, Nbr8800CompositeSlab.Punching(section, slab, 0.2, 0.2).Resistance, 9);

        // Com tela de 1,0 cm²/m nas duas direções: ρ = √(ρ_F·ρ_s), k_p = 1 + √(200/d_1).
        var rhoF = (section.Area + 1e-4) / dF;
        var rhoS = 1e-4 / 0.10;
        var rho = Math.Min(Math.Sqrt(rhoF * rhoS), 0.02);
        var kp = Math.Min(1 + Math.Sqrt(200 / (d1 * 1000)), 2);
        var tau = Math.Max(0.13 * kp * Math.Pow(100 * rho * 25, 1.0 / 3), 0.30 * fctd);
        Assert.Equal(ucr * d1 * tau * 1000, Nbr8800CompositeSlab.Punching(section, slab, 0.2, 0.2, 0, 1e-4, 1e-4).Resistance, 9);

        // Na faixa: sem carga concentrada, nota; com a força, a verificação; sem a força, pendência.
        var data = new DeckSlabData(0.80, 25e3, 280e3);
        var none = Nbr8800CompositeSlabStrip.Check(7, Deck, data, 3.0, Strip, concentrated: []);
        Assert.Contains(none.Notes, n => n.Id == "LAJE_MISTA_PUNCAO");
        Assert.DoesNotContain(none.Pending(), n => n.Id.StartsWith("LAJE_MISTA_PUNCAO", StringComparison.Ordinal));
        var load = new ConcentratedDeckLoad("força no nó 9", 0.2, 0.2, new Dictionary<string, double?> { ["ELU"] = 40 });
        var r = Nbr8800CompositeSlabStrip.Check(7, Deck, data, 3.0, Strip, concentrated: [load]);
        Assert.Equal(40 / Nbr8800CompositeSlab.Punching(section, slab, 0.2, 0.2).Resistance, r.Checks.Single(c => c.Id == "nbr8800.lajemista.puncao").Utilization, 9);
        var blind = Nbr8800CompositeSlabStrip.Check(7, Deck, data, 3.0, Strip, concentrated: [load with { Forces = new Dictionary<string, double?> { ["ELU"] = null } }]);
        Assert.Contains(blind.Pending(), n => n.Id == PendingChecks.CompositeSlabPunching);
    }

    [Fact]
    public void Laje_continua_com_armadura_negativa_verifica_momento_negativo_e_fissuracao()
    {
        // Conta à mão (NBR 8800:2024, N.3.1.1.1 e N.3.2.1.1 com a Tabela L.5; E_cs pela NBR 6118:2023, 8.2.8): Ø10 c/15 =
        // 5,24 cm²/m, cobrimento 25 mm, CA-50; concreto comprimido no fundo das nervuras, (passo − base da nervura da chapa)
        // por passo. ELU: −4 kN·m em 0,40 m = 10 kN·m/m; ELS: −3 kN·m = 7,5 kN·m/m.
        var deck = (SteelDeck)SlabCatalog.Embedded.Find("MF-50")!;
        var section = DeckSection.FromCatalog(deck, 0.80);
        const double As = 5.24e-4;
        var d = 0.10 + section.Height - 0.025 - 0.005;
        var bc = (deck.Pitch!.Value - deck.RibBaseWidth!.Value) / deck.Pitch.Value;
        var fyd = 500e3 / 1.15;
        var y = As * fyd / (0.85 * 25e3 / 1.4 * bc);
        var mrd = As * fyd * (d - y / 2);
        var ecs = 0.85 * 5600 * 5 * (0.8 + 0.2 * 25 / 80.0);
        var n = 210000 / ecs * As;
        var x = (-n + Math.Sqrt(n * n + 2 * bc * n * d)) / bc;
        var sigma = 7.5 / (As * (d - x / 3)) / 1000;

        var system = Deck with { NegativeRebar = As, NegativeCover = 0.025, TransverseRebar = As };
        var forces = new Forces(new SectionForces(0, 0, 0, 6, 0, -4, 0), new SectionForces(1.5, 0, 0, 0, 0, 3, 0), new SectionForces(3, 0, 0, -6, 0, 0, 0))
        {
            Service = [new SectionForces(0, 0, 0, 4, 0, -3, 0), new SectionForces(1.5, 0, 0, 0, 0, 2, 0)],
        };
        var r = Nbr8800CompositeSlabStrip.Check(7, system, new DeckSlabData(0.80, 25e3, 280e3), 3.0, forces);
        Assert.Equal(10 / mrd, r.Checks.Single(c => c.Id == "nbr8800.lajemista.negativo").Utilization, 9);
        var crack = r.Checks.Single(c => c.Id == "nbr8800.lajemista.fissuracao");
        Assert.Equal(sigma / 400, crack.Utilization, 9);
        Assert.Contains("Tabela L.5", crack.Trail.Comment, StringComparison.Ordinal);
        Assert.DoesNotContain(r.Pending(), p => p.Id == PendingChecks.CompositeSlabHogging);

        // Sem combinação de serviço com momento negativo, a fissuração fica pendente.
        var blind = Nbr8800CompositeSlabStrip.Check(7, system, new DeckSlabData(0.80, 25e3, 280e3), 3.0, new Forces(forces.Stations(7, "ELU").ToArray()));
        Assert.Contains(blind.Pending(), p => p.Id == PendingChecks.CompositeSlabHogging);
    }
}
