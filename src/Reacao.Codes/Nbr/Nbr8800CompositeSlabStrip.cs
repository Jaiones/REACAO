using Reacao.Catalogs.Slabs;
using Reacao.Codes.Design;
using Reacao.Codes.Trail;
using Reacao.Core.Model;

namespace Reacao.Codes.Nbr;

/// <summary>
/// Carga concentrada sobre a laje mista (força de nó ou pilar que nasce ou morre nela), para a punção de N.3.1.4.
/// </summary>
/// <param name="Where">Onde está, para o texto.</param>
/// <param name="LoadWidth">b_p, largura da carga perpendicular às nervuras (m); 0 = pontual.</param>
/// <param name="LoadLength">b_1, largura na direção das nervuras (m).</param>
/// <param name="Forces">Força de cálculo em cada combinação última (kN), em módulo; nula onde a fonte não a dá.</param>
public sealed record ConcentratedDeckLoad(string Where, double LoadWidth, double LoadLength, IReadOnlyDictionary<string, double?> Forces);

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
    /// <param name="variableCases">Casos das ações variáveis, para a flecha de N.3.2.2; nulo = flecha não verificada.</param>
    public static MemberCheckResult Check(int memberId, SlabSystem system, DeckSlabData data, double span, IDesignForces forces, SlabCatalog? catalog = null,
        IReadOnlyList<string>? variableCases = null, IReadOnlyList<ConcentratedDeckLoad>? concentrated = null)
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

        // Momento negativo (formato 51): d até o centro da armadura, com o cobrimento da laje ou 25 mm (ABNT NBR 6118,
        // Tabela 7.2, laje na classe II) e bitola de 10 mm; b_c é o fundo das nervuras de concreto por metro.
        // shortcut: bitola de 10 mm e aço CA-50 adotados, porque o arquivo não os guarda; ler quando o formato tiver.
        var negativeDepth = slab.Thickness + section.Height - (system.NegativeCover ?? 0.025) - 0.005;
        var compressedWidth = (pitch - baseW) / pitch;

        if (data.M is null || data.K is null)
            notes.Add(new(CriteriaIssueKind.Note, "SEM_MK", "Sem m e k do fabricante: o cisalhamento longitudinal não foi verificado.", Nbr8800.Ref("N.3.1.2")));

        var checks = new Dictionary<string, MemberCheck>();
        var hogging = (Value: 0.0, Combination: "");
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
            // Momento positivo traciona a face de baixo (M_y > 0, docs/convencoes.md). Com os dois sinais, a faixa é contínua:
            // o positivo vai ao Anexo N e o negativo fica para a armadura sobre o apoio. Com um sinal só, biapoiada, pelo valor
            // absoluto (cortante também), por metro de largura.
            var peak = stations.Max(s => Math.Abs(s.My));
            var both = stations.Max(s => s.My) > 0.01 * peak && stations.Min(s => s.My) < -0.01 * peak;
            var m = both ? stations.MaxBy(s => s.My)! : stations.MaxBy(s => Math.Abs(s.My))!;
            if (both && -stations.Min(s => s.My) / width > hogging.Value)
                hogging = (-stations.Min(s => s.My) / width, c.Name);
            if (both && system.NegativeRebar is { } negative)
            {
                var h = stations.MinBy(s => s.My)!;
                Keep("nbr8800.lajemista.negativo", "Laje mista: momento negativo", "N.3.1.1.1", c.Name, h.X, -h.My / width,
                    d => Nbr8800CompositeSlab.NegativeMoment(negative, negativeDepth, compressedWidth, data.Fck, moment: d));
            }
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
        {
            if (hogging.Value > 0 && system.NegativeRebar is { } negative)
            {
                // Fissuração (N.3.2.1.1): pela pior combinação de serviço, que não é menor que a frequente pedida (a favor da segurança).
                var service = forces.Combinations.Where(c => !c.Ultimate)
                    .Select(c => (c.Name, Stations: forces.Stations(memberId, c.Name)))
                    .Where(t => t.Stations.Count > 0)
                    .Select(t => (t.Name, Station: t.Stations.MinBy(s => s.My)!))
                    .Where(t => t.Station.My < 0)
                    .ToList();
                if (service.Count == 0)
                    notes.Add(new(CriteriaIssueKind.Note, PendingChecks.CompositeSlabHogging,
                        "Laje contínua: não há combinação de serviço com momento negativo nos resultados; a fissuração sobre o apoio não foi verificada.", Nbr8800.Ref("N.3.2.1.1")));
                else
                {
                    var worst = service.MinBy(t => t.Station.My);
                    var crack = Nbr8800CompositeSlab.NegativeCracking(negative, negativeDepth, compressedWidth, data.Fck, -worst.Station.My / width);
                    checks["nbr8800.lajemista.fissuracao"] = new MemberCheck("nbr8800.lajemista.fissuracao", "Laje mista: fissuração sobre o apoio",
                        Nbr8800.Ref("N.3.2.1.1"), worst.Name, worst.Station.X, crack.Trail.Value / crack.Resistance, crack.Trail);
                }
            }
            else if (hogging.Value > 0)
                notes.Add(new(CriteriaIssueKind.Note, PendingChecks.CompositeSlabHogging,
                    $"Laje contínua: momento negativo de {hogging.Value:0.##} kN·m/m sobre o apoio (combinação {hogging.Combination}). A armadura negativa "
                    + "e a fissuração do concreto nessa região não são verificadas: informe a armadura negativa da laje.", Nbr8800.Ref("N.3.2.1.1")));
            else
                notes.Add(new(CriteriaIssueKind.Note, "LAJE_MISTA_RETRACAO",
                    $"Laje biapoiada: armadura de retração e temperatura de no mínimo 0,1 % do concreto sobre a chapa, A_s ≥ {system.Topping.Value * 1000:0} mm²/m, "
                    + "o mais perto possível da face de cima e com o cobrimento mínimo. O programa não detalha essa armadura.", Nbr8800.Ref("N.3.2.1.2")));
            if (concentrated is null)
                notes.Add(new(CriteriaIssueKind.Note, "LAJE_MISTA_PUNCAO",
                    "Punção: só existe sob carga concentrada sobre a laje, e as cargas concentradas não foram informadas para esta faixa.", Nbr8800.Ref("N.3.1.4")));
            else if (concentrated.Count == 0)
                notes.Add(new(CriteriaIssueKind.Note, "LAJE_MISTA_PUNCAO", "Punção: não há carga concentrada sobre a laje (força em nó ou pilar apoiado nela).", Nbr8800.Ref("N.3.1.4")));
            else
            {
                var missing = new List<string>();
                foreach (var load in concentrated)
                {
                    foreach (var (combination, value) in load.Forces)
                    {
                        if (value is not { } f)
                        {
                            missing.Add(load.Where);
                            continue;
                        }

                        if (f <= 0)
                            continue;
                        var r = Nbr8800CompositeSlab.Punching(section, slab, load.LoadWidth, load.LoadLength, transverseRebar: system.TransverseRebar ?? 0, force: f);
                        var u = f / r.Resistance;
                        if (!checks.TryGetValue("nbr8800.lajemista.puncao", out var old) || u > old.Utilization)
                        {
                            r.Trail.Comment = (r.Trail.Comment is { } c ? c + " " : "") + $"Carga: {load.Where}.";
                            checks["nbr8800.lajemista.puncao"] = new MemberCheck("nbr8800.lajemista.puncao", "Laje mista: punção", Nbr8800.Ref("N.3.1.4"), combination, 0, u, r.Trail);
                        }
                    }
                }

                if (missing.Count > 0)
                    notes.Add(new(CriteriaIssueKind.Note, PendingChecks.CompositeSlabPunching,
                        $"Punção não verificada sob {string.Join(", ", missing.Distinct())}: a fonte dos resultados não dá a força nessa carga.", Nbr8800.Ref("N.3.1.4")));
            }
        }

        // Fase inicial (N.2): a fôrma sozinha leva o próprio peso, o concreto fresco e 1,0 kN/m² de construção. O arquivo não diz se há
        // escora nem se a fôrma passa contínua sobre as vigas, então a biapoiada que não passa é pendência, e não reprovação.
        // M_Rd = W_ef·f_y/1,10 (NBR 14762, 9.8.2.1) com o W_ef do fabricante; chapa sem propriedades no catálogo fica sem a conta.
        if (span > 0 && deck.Properties?.FirstOrDefault(x => Math.Abs(x.DesignThickness / 1000 - section.Thickness) < 1e-9) is { } sheet)
        {
            var dead = 78.5e-6 * sheet.Area + 25 * (slab.Thickness + section.Height * ribWidth / ribSpacing);
            var demand = (1.4 * dead + 1.5 * 1.0) * span * span / 8;
            var capacity = sheet.SectionModulus * 1e-9 * data.Fy / 1.10;
            var sag = 5 * dead * Math.Pow(span, 4) / (384 * 200e6 * sheet.Inertia * 1e-12);
            var sagLimit = Nbr8800CompositeSlab.InitialDeflectionLimit(span);
            if (demand > capacity || sag > sagLimit)
                notes.Add(new(CriteriaIssueKind.Note, PendingChecks.DeckPropping,
                    $"Concretagem: a fôrma sozinha, biapoiada em {span:0.##} m e sem escora, não leva o concreto fresco (momento {demand:0.##} de {capacity:0.##} kN·m/m; "
                    + $"flecha {sag * 1000:0.#} de {sagLimit * 1000:0.#} mm). Escore a laje na concretagem ou confira o vão sem escora na tabela do fabricante.", Nbr8800.Ref("N.2")));
        }

        // Flecha das ações variáveis (N.3.2.2): soma das flechas dos casos variáveis, em módulo (a favor da segurança).
        if (variableCases is { Count: > 0 } && span > 0)
        {
            var each = variableCases.Select(c => forces.CaseDeflectionLocal(memberId, c)?.Z).ToList();
            if (each.Any(d => d is null))
                notes.Add(new(CriteriaIssueKind.Note, "LAJE_MISTA_FLECHA", "A fonte dos resultados não tem as flechas dos casos: a flecha das ações variáveis não foi verificada.", Nbr8800.Ref("N.3.2.2")));
            else
            {
                var delta = each.Sum(d => Math.Abs(d!.Value));
                var limit = span / 350;
                var u = delta / limit;
                checks["nbr8800.lajemista.flecha"] = new MemberCheck("nbr8800.lajemista.flecha", "Laje mista: flecha das ações variáveis", Nbr8800.Ref("N.3.2.2"),
                    string.Join(" + ", variableCases), span / 2, u, new CalcStep
                    {
                        Id = "nbr8800.lajemista.flecha",
                        Title = "Flecha das ações variáveis",
                        Formula = "δ_q ≤ δ_lim, δ_lim = L_F/350",
                        Symbols =
                        [
                            new("δ_q", delta, "m", "soma das flechas dos casos variáveis, em módulo"),
                            new("L_F", span, "m", "vão da laje na direção das nervuras"),
                            new("δ_lim", limit, "m", "flecha limite"),
                        ],
                        Value = delta,
                        Norm = Nbr8800.Ref("N.3.2.2"),
                        Verdict = new TrailVerdict(u <= 1 + 1e-12, u),
                    });
            }
        }
        return new MemberCheckResult(memberId, SteelDesignCode.Nbr8800, checks.Values.ToList(), notes);
    }
}
