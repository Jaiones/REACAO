using Reacao.Catalogs.Slabs;
using Reacao.Codes.Design;
using Reacao.Core.Model;

namespace Reacao.Codes.Nbr;

/// <summary>
/// Dados da laje mista que o arquivo não guarda (o <see cref="SlabSystem"/> do formato 21 traz só a chapa, a
/// espessura de concreto e a largura da faixa): espessura nominal da chapa, materiais e o m-k do fabricante.
/// </summary>
/// <param name="SheetThickness">Espessura nominal da chapa (mm), uma das do catálogo.</param>
/// <param name="Fck">f_ck do concreto (kN/m²).</param>
/// <param name="Fy">f_y da chapa (kN/m²).</param>
/// <param name="M">m do ensaio do fabricante (kN/m²); nulo quando não se tem: o cisalhamento longitudinal fica sem verificar.</param>
/// <param name="K">k do ensaio do fabricante (kN/m²).</param>
/// <param name="GammaSl">γ_sℓ da norma do ensaio.</param>
public sealed record DeckSlabData(double SheetThickness, double Fck, double Fy, double? M = null, double? K = null, double GammaSl = 1.25);

/// <summary>
/// Verificação da faixa de steel deck que o motor gera (ADR 0132, formato 21): pega a chapa do catálogo pelo nome
/// gravado na placa, passa os esforços da faixa para um metro de largura e faz as verificações do Anexo N da NBR 8800
/// (<see cref="Nbr8800CompositeSlab"/>) em cada combinação última, devolvendo o resultado no mesmo formato das barras
/// de aço, para a aba de verificações e a apostila.
/// </summary>
public static class Nbr8800CompositeSlabStrip
{
    /// <summary>Verifica a faixa.</summary>
    /// <param name="memberId">Número da faixa nos esforços.</param>
    /// <param name="system">Sistema da laje (tipo steel deck).</param>
    /// <param name="data">Dados que o arquivo não guarda.</param>
    /// <param name="span">Vão da faixa, L_F (m).</param>
    /// <param name="forces">Esforços da análise.</param>
    /// <param name="catalog">Catálogo de lajes; nulo = o embutido.</param>
    public static MemberCheckResult Check(int memberId, SlabSystem system, DeckSlabData data, double span, IDesignForces forces, SlabCatalog? catalog = null)
    {
        ArgumentNullException.ThrowIfNull(system);
        ArgumentNullException.ThrowIfNull(data);
        ArgumentNullException.ThrowIfNull(forces);
        var notes = new List<CriteriaIssue>();
        MemberCheckResult Refuse(string id, string message) =>
            new(memberId, null, Array.Empty<MemberCheck>(), notes.Append(new CriteriaIssue(CriteriaIssueKind.Error, id, message, Nbr8800.Ref("N.1"))).ToList());

        if (system.Type != SlabType.SteelDeck)
            return Refuse("LAJE_NAO_MISTA", "A placa não é de steel deck.");
        if (!system.Composite)
            return Refuse("FORMA_PERDIDA", "Steel deck como fôrma perdida: a laje é de concreto armado e a chapa não colabora.");
        if ((catalog ?? SlabCatalog.Embedded).Find(system.Product ?? string.Empty) is not SteelDeck deck)
            return Refuse("CHAPA_FORA_DO_CATALOGO", $"A chapa \"{system.Product}\" não está no catálogo de lajes.");
        if (system.Topping is not > 0)
            return Refuse("SEM_CONCRETO", "Falta a espessura de concreto sobre a chapa.");
        if (deck.Pitch is not { } pitch || deck.TopWidth is not { } top || deck.RibBaseWidth is not { } baseW)
            return Refuse("CHAPA_SEM_GEOMETRIA", $"A chapa \"{deck.Designation}\" não tem passo e larguras no catálogo.");

        var section = DeckSection.FromCatalog(deck, data.SheetThickness);
        var slab = new CompositeSlab(system.Topping.Value, data.Fck, 0, section.Height);
        var width = system.StripWidth ?? SlabSystem.DefaultStripWidth;

        // Nervura de concreto de largura média entre a abertura (passo − mesa superior da chapa) e o fundo
        // (passo − base da nervura), até o centro da chapa (Figura N.5).
        // shortcut: A_v com a largura média da nervura de concreto; trocar pela Figura N.5 exata se a chapa for reentrante.
        var ribWidth = (2 * pitch - top - baseW) / 2 / 1000;
        var dF = slab.Thickness + section.Height - section.Centroid;
        var concreteArea = ribWidth * dF;
        var ribSpacing = pitch / 1000;

        if (data.M is null || data.K is null)
            notes.Add(new(CriteriaIssueKind.Note, "SEM_MK", "Sem m e k do fabricante: o cisalhamento longitudinal não foi verificado.", Nbr8800.Ref("N.3.1.2")));

        var checks = new Dictionary<string, MemberCheck>();
        void Keep(string id, string title, string item, string combination, double x, double demand, Func<double?, CompositeSlabResult> run)
        {
            var r = run(demand);
            var u = demand / r.Resistance;
            if (!checks.TryGetValue(id, out var old) || u > old.Utilization)
                checks[id] = new MemberCheck(id, title, Nbr8800.Ref(item), combination, x, u, r.Trail);
        }

        foreach (var c in forces.Combinations.Where(c => c.Ultimate))
        {
            var stations = forces.Stations(memberId, c.Name);
            if (stations.Count == 0)
                continue;
            // Faixa biapoiada: momento positivo e cortante pelo valor absoluto, por metro de largura.
            var m = stations.MaxBy(s => Math.Abs(s.My))!;
            var v = stations.MaxBy(s => Math.Abs(s.Vz))!;
            Keep("nbr8800.lajemista.momento", "Laje mista: momento positivo", "N.3.1.1.2", c.Name, m.X, Math.Abs(m.My) / width,
                d => Nbr8800CompositeSlab.PositiveMoment(section, slab, data.Fy, d));
            Keep("nbr8800.lajemista.cortante", "Laje mista: cortante vertical", "N.3.1.3", c.Name, v.X, Math.Abs(v.Vz) / width,
                d => Nbr8800CompositeSlab.VerticalShear(concreteArea, ribSpacing, data.Fck, shear: d));
            if (data.M is { } mm && data.K is { } kk)
            {
                Keep("nbr8800.lajemista.mk", "Laje mista: cisalhamento longitudinal (m-k)", "N.3.1.2.1", c.Name, v.X, Math.Abs(v.Vz) / width,
                    d => Nbr8800CompositeSlab.LongitudinalShear(section, slab, mm, kk, data.GammaSl, Nbr8800CompositeSlab.UniformShearSpan(span), d));
            }
        }

        if (checks.Count == 0)
            notes.Add(new(CriteriaIssueKind.Error, "SEM_ESFORCOS", "Não há esforços de combinação última para a faixa."));
        else
            notes.Add(new(CriteriaIssueKind.Note, PendingChecks.CompositeSlabOmissions,
                "Ainda não verificados: momento negativo e armadura sobre apoios internos (N.3.1.1.3), punção e cortante sob carga "
                + "concentrada (N.3.1.4), fissuração do concreto sobre os apoios (N.3.2.1) e flecha da laje mista na fase final.",
                Nbr8800.Ref("N.3")));
        return new MemberCheckResult(memberId, SteelDesignCode.Nbr8800, checks.Values.ToList(), notes);
    }
}
