using Reacao.Catalogs.Quantities;
using Reacao.Codes;
using Reacao.Codes.Concrete;
using Reacao.Codes.Design;
using Reacao.Codes.Memorial;
using Reacao.Codes.Stability;
using Reacao.Connections.Model;
using Reacao.Core.Model;
using Reacao.Editor.Editing;
using Reacao.Editor.Results;

namespace Reacao.Editor.Reports;

// Capítulos de estabilidade global (γz e B2, por pórtico no galpão sem diafragma) e de quantitativos com as taxas de aço.
public static partial class ProjectMemorial
{
    /// <summary>
    /// γz (NBR 6118, 15.5.3) e B2 (NBR 8800, Anexo C) de cada combinação última nas direções X e Y, com os pavimentos do
    /// <see cref="StoreyBuilder"/> (o mesmo da aba Estabilidade global; sem pavimento rígido, o pórtico que governa).
    /// </summary>
    internal static MemorialChapter? Stability(StructuralModel document, ResultSet set, IDesignForces forces)
    {
        if (set.Model is not { } model)
            return null;
        var states = set.States.Where(s => s.Kind == ResultKind.Combination && s.State is not null).ToDictionary(s => s.Name, s => s.State!);
        var rows = new List<IReadOnlyList<string>>();
        var failing = new HashSet<int>();
        var refused = new HashSet<int>();
        var worst = new List<(int Axis, double Value, bool Notes)>();
        var maxGammaZ = double.NaN;
        static double Value(string b2, string gz) =>
            double.TryParse(b2 == "—" ? gz : b2, System.Globalization.NumberStyles.Float, PtBr, out var v) ? v : double.NaN;
        // Os pavimentos de cada combinação e direção saem em paralelo (uma por vez levava ~4 s no prédio de 8 pavimentos).
        var storeys = new[] { StoreyBuilder.For(set, 0), StoreyBuilder.For(set, 1) };
        var built = forces.Combinations.Where(c => c.Ultimate && states.ContainsKey(c.Name))
            .SelectMany(c => new[] { 0, 1 }.Select(axis => (c, axis))).AsParallel().AsOrdered()
            .Select(p => (p.c, p.axis, Input: storeys[p.axis](p.c.Name, states[p.c.Name]))).ToList();
        foreach (var group in built.GroupBy(b => b.c))
        {
            var c = group.Key;
            foreach (var (_, axis, built1) in group)
            {
                if (built1 is not { } input)
                    continue;
                string gz = "—", gzClass = "—", b2 = "—", sway = "—";
                var notes = new List<string>();
                try
                {
                    var r = GlobalStability.GammaZ(input.Storeys);
                    maxGammaZ = double.IsNaN(maxGammaZ) ? r.GammaZ : Math.Max(maxGammaZ, r.GammaZ);
                    (gz, gzClass) = (N(r.GammaZ, "0.000"), r.Class switch
                    {
                        GammaZClass.FixedNodes => "nós fixos",
                        GammaZClass.Approximate => "nós móveis (0,95·γz)",
                        _ => "nós móveis (2ª ordem)",
                    });
                }
                catch (ArgumentException e)
                {
                    notes.Add("γz: " + e.Message);
                }

                try
                {
                    // Com P-Delta o esforço já é o de 2ª ordem: andar que se desloca contra a força (vento de sucção no telhado)
                    // fica sem B2 e não reprova; os outros seguem conferidos, e instabilidade ou B2 grande seguem em vermelho.
                    IReadOnlyList<StoreyDrift> drifts = set.SecondOrder == true ? [.. input.Drifts.Where(d => d.Drift >= 0 || d.AxialLoad < 0)] : input.Drifts;
                    if (drifts.Count < input.Drifts.Count)
                        notes.Add("B2: andar com deslocamento contra a força horizontal, em que o B2 não se aplica; os esforços já são de 2ª ordem (P-Delta).");
                    if (drifts.Count > 0)
                    {
                        var r = GlobalStability.Sway(drifts, set.Reduced is not null);
                        if (drifts.Any(d => d.SecondOrderDrift is not null))
                            notes.Add("B2: razão u₂/u₁ medida entre a P-Delta e a 1ª ordem (NBR 8800, 4.10.4.8).");
                        (b2, sway) = (N(r.B2.Max(), "0.000"), r.Class switch
                        {
                            SwayClass.Small => "pequena",
                            SwayClass.Medium => "média",
                            _ => "grande",
                        });
                        if (r.Class == SwayClass.Large)
                            failing.Add(rows.Count);
                    }
                }
                catch (ArgumentException e)
                {
                    // Recusa com força horizontal no andar: a combinação não passa (antes ficava só como observação).
                    (b2, sway) = ("—", "recusada");
                    notes.Add("B2: " + e.Message);
                    failing.Add(rows.Count);
                    refused.Add(rows.Count);
                }

                rows.Add([c.Name, axis == 0 ? "X" : "Y", gz, gzClass, b2, sway, string.Join(" ", notes)]);
                worst.Add((axis, Value(b2, gz), notes.Count > 0));
            }
        }

        if (rows.Count == 0)
            return null;
        // Uma linha por combinação dava 48 linhas quase iguais no prédio de aço: o quadro fica com a pior de cada direção e
        // as que não passam (grande deslocabilidade ou sem resultado), e diz quantas foram calculadas.
        // Observação repetida (no galpão com ponte, 66 combinações com "B2 sem valor finito" em andares diferentes): fica a
        // primeira de cada direção e texto, e as outras são só citadas abaixo do quadro.
        // A recusa do B2 repetida também fica uma por direção e texto, em vermelho.
        var noted = Enumerable.Range(0, rows.Count).Where(i => worst[i].Notes && (!failing.Contains(i) || refused.Contains(i)))
            .GroupBy(i => (worst[i].Axis, System.Text.RegularExpressions.Regex.Replace(rows[i][6], @"Andar \d+: ", string.Empty))).ToList();
        var repeated = noted.SelectMany(g => g.Skip(1)).Order().ToList();
        var keep = Enumerable.Range(0, rows.Count).Where(i => failing.Contains(i) && !refused.Contains(i)).Concat(noted.Select(g => g.First())).ToHashSet();
        foreach (var axis in new[] { 0, 1 })
        {
            var ofAxis = Enumerable.Range(0, rows.Count).Where(i => worst[i].Axis == axis && double.IsFinite(worst[i].Value)).ToList();
            if (ofAxis.Count > 0)
                keep.Add(ofAxis.MaxBy(i => worst[i].Value));
            // O maior γz também fica no quadro: o texto cita "γz (até …)", e no Beachlife o 8,412 (combinação com força
            // horizontal quase nula) não aparecia em linha nenhuma, porque a pior da direção é escolhida pelo B2.
            var gzOfAxis = Enumerable.Range(0, rows.Count).Where(i => worst[i].Axis == axis
                && double.TryParse(rows[i][2], System.Globalization.NumberStyles.Float, PtBr, out _)).ToList();
            if (gzOfAxis.Count > 0)
                keep.Add(gzOfAxis.MaxBy(i => double.Parse(rows[i][2], System.Globalization.NumberStyles.Float, PtBr)));
        }

        repeated.RemoveAll(keep.Contains);

        var picked = keep.Order().ToList();
        var computed = rows.Count;
        var rowsAll = rows;
        rows = picked.Select(i => rows[i]).ToList();
        failing = picked.Select((i, k) => (i, k)).Where(t => failing.Contains(t.i)).Select(t => t.k).ToHashSet();
        return new MemorialChapter("Estabilidade global",
            [
                "γz pela NBR 6118 e B2 pela NBR 8800 em cada combinação última, com os pavimentos cortados nos nós de cada cota (os mesmos valores da aba Estabilidade global). Sem pavimento rígido, cada pórtico tem o seu γz e o seu B2, e vale o pior.",
                set.Sway is not null ? "As imperfeições iniciais (h/333) entraram no cálculo."
                    : document.LoadCases.Any(c => c.Imperfection is not null)
                        ? "Imperfeições iniciais pelos casos de imperfeição do modelo, nas combinações últimas que os incluem."
                        // A opção "Imperfeições globais nas combinações últimas" dos critérios só liga casos de imperfeição que existam.
                        // A comparação vento × desaprumo é da NBR 6118 (prédio de concreto); o aço segue a nota de sempre.
                        : document.Members.Any(m => ConcreteMemberDesigner.IsConcrete(m.Material))
                            ? SwayVersusWind(built.Select(b => (b.c.Name, b.axis, b.Input)), model.Supports.Count)
                            : "Sem as imperfeições iniciais no cálculo: o modelo não tem casos de imperfeição e o desaprumo da análise está desligado.",
                .. set.Reduced is null ? Array.Empty<string>() : ["Combinações últimas com EI e EA das barras de aço a 80 % (imperfeições iniciais de material, NBR 8800:2024, 4.10.7.1.2), porque a estrutura passa da pequena deslocabilidade; os limites de u₂/u₁ são 1,13 e 1,55."],
                .. SecondOrderMethod(set),
                .. Order(document, set, maxGammaZ) is { } order ? [order] : Array.Empty<string>(),
                .. set.TwistFactor is not { } twist ? Array.Empty<string>() : twist <= 1 ? ["Giro em planta: a carga vertical passa da crítica; o prédio é instável à rotação."]
                    : [$"Giro em planta (não visto pelo γz nem pelo B2): a 2ª ordem multiplica a rotação do prédio por {N(1 / (1 - 1 / twist), "0.000")}{(twist < AnalysisRunner.TwistLimit ? ", acima de 1,1. Pendência: calcule com P-Delta" : " ≤ 1,1 e pode ser desprezada (critério do programa; Wight e MacGregor, 12-9)")}."],
                .. repeated.Count == 0 ? Array.Empty<string>()
                    : [$"Mais {repeated.Count} combinação(ões) com a mesma observação de uma linha do quadro: {string.Join(", ", repeated.Take(12).Select(i => $"{rowsAll[i][0]} ({rowsAll[i][1]})"))}{(repeated.Count > 12 ? $" e mais {repeated.Count - 12}" : "")}."], // a lista inteira ocupava meia página
            ],
            [new MemorialTable(StabilityTitle(computed, failing.Count), ["Combinação", "Direção", "γz", "Classificação (NBR 6118)", "B2", "Deslocabilidade (NBR 8800)", "Observação"], rows) { Failing = failing }])
        {
            Norms = [new NormReference("ABNT NBR 6118", "2023", "15.5.3"), new NormReference("ABNT NBR 8800", "2024", "Anexo C")],
        };
    }

    /// <summary>
    /// Por que a análise linear basta ou não no concreto (NBR 6118): γz ≤ 1,1 é nós fixos (15.5.3) e a linear basta; entre
    /// 1,1 e 1,3 os esforços teriam de sair majorados por 0,95·γz (15.7.2), o que o cálculo não faz; acima de 1,3 só a 2ª
    /// ordem. Os efeitos locais dos pilares (15.8) seguem na verificação de cada pilar em qualquer caso.
    /// </summary>
    // O quadro guarda também as que não passam: o título dizia só "a pior em cada direção" sobre 186 linhas (Beachlife, 01/01/2027).
    internal static string StabilityTitle(int computed, int failing) =>
        $"γz e B2: a pior combinação em cada direção{(failing > 0 ? " e as que não passam" : "")} (de {computed} calculadas)";

    internal static string? Order(StructuralModel document, ResultSet set, double maxGammaZ)
    {
        if (double.IsNaN(maxGammaZ) || set.SecondOrder is null
            || !document.Members.Any(m => m.Material.Kind is MaterialKind.CastInPlaceConcrete or MaterialKind.PrecastConcrete))
            return null;
        var gz = N(maxGammaZ, "0.000");
        var local = (Stiffness(document) is { } factors ? $" Rigidez à flexão no cálculo (15.7.3): {N(factors.Beam)} nas vigas, {N(factors.Column)} nos pilares e {N(factors.Slab)} nas lajes."
                + (factors.WithinNorm ? factors.Beam > 0.4 ? " Acima de 0,4 nas vigas, a norma pede As' = As." : "" : " Aviso: há fator acima do que a norma aceita (0,8 nos pilares, 0,5 nas vigas e 0,3 nas lajes), contra a segurança no γz e nos esforços.") : " Aviso: a não linearidade física de 15.7.3 está desligada (0,8 nos pilares, 0,4 nas vigas e 0,3 nas lajes), e o γz e os esforços saíram com a rigidez integral, contra a segurança: ligue-a na aba Concreto e calcule de novo.")
            + " Os efeitos locais de 2ª ordem dos pilares (15.8) seguem na verificação de cada pilar."
            // A mesma condição nos pilares do método analítico e das tabelas; a verificação de cada pilar não conhece o γz do prédio.
            + (maxGammaZ > 1.3 && document.DesignCriteria.Any(c => c.Options?.GetValueOrDefault(ConcreteCriteriaKeys.FireMinutes) is { Length: > 0 }) && document.Members.Any(m => document.EffectiveDesign(m).Role == MemberRole.Column && ConcreteMemberDesigner.IsConcrete(m.Material))
                ? " Pendência: a situação de incêndio dos pilares (NBR 15200:2024) só vale com γz ≤ 1,30; enrijeça a estrutura ou verifique os pilares ao fogo por outro método." : "");
        return set.SecondOrder == true
            ? $"Análise de 2ª ordem (P-Delta): os esforços já têm os efeitos globais de 2ª ordem, e o γz (até {gz}) fica só como classificação (NBR 6118, 15.5.3)." + local
            : maxGammaZ <= 1.1
                ? $"Análise linear: o maior γz é {gz} ≤ 1,1, a estrutura é de nós fixos e os efeitos globais de 2ª ordem podem ser desprezados (NBR 6118, 15.5.3)." + local
                : maxGammaZ <= 1.3
                    ? $"Pendência: análise linear com o maior γz = {gz}, entre 1,1 e 1,3 (nós móveis). Os esforços não estão majorados por 0,95·γz nas ações horizontais (NBR 6118, 15.7.2): calcule com P-Delta." + local
                    : $"Pendência: análise linear com o maior γz = {gz} > 1,3. A majoração por 0,95·γz só vale até 1,3 (NBR 6118, 15.7.2) e a análise de 2ª ordem é obrigatória: calcule com P-Delta." + local;
    }

    /// <summary>
    /// Fatores de rigidez de 15.7.3 das vigas, dos pilares e das lajes de concreto do modelo calculado
    /// (as de <see cref="ConcreteSettingsEdits.HasPhysicalNonlinearity"/>); nulo quando alguma peça está sem eles.
    /// </summary>
    private static ConcreteStiffness? Stiffness(StructuralModel document)
    {
        static bool Concrete(Material m) => m.Kind is MaterialKind.CastInPlaceConcrete or MaterialKind.PrecastConcrete;
        return ConcreteSettingsEdits.Stiffness(
            document.Members.Where(m => Concrete(m.Material)).Select(m => (m, document.EffectiveDesign(m).Role)).Where(t => t.Role is MemberRole.Beam or MemberRole.Column),
            document.Plates.Where(p => p.Kind == PlateKind.Slab && Concrete(p.Material)));
    }

    /// <summary>
    /// Sem desaprumo no cálculo: a comparação da 11.3.3.4.1 em cada direção, na combinação de maior momento do vento na
    /// base, diz se o vento dispensa o desaprumo (alínea a) ou se ele precisa entrar.
    /// </summary>
    private static string SwayVersusWind(IEnumerable<(string Combination, int Axis, StoreyInput? Input)> built, int columns)
    {
        var parts = new List<string>();
        var pending = false;
        foreach (var axis in new[] { 0, 1 })
        {
            var best = built.Where(b => b.Axis == axis && b.Input is { Height: > 0, Storeys.Count: > 0 })
                .Select(b => (b.Combination, R: GlobalStability.WindVersusSway(b.Input!.Storeys, b.Input.Height, Math.Max(1, columns))))
                .Where(b => b.R.WindMoment > 0).OrderByDescending(b => b.R.WindMoment).FirstOrDefault();
            if (best.R is not { } r)
                continue;
            pending |= r.Rule != SwayRule.WindOnly;
            parts.Add($"em {(axis == 0 ? "X" : "Y")}, θa = 1/{N(1 / r.ThetaA, "0")}, vento {N(r.WindMoment, "0")} kN·m contra desaprumo {N(r.SwayMoment, "0")} kN·m na base ({best.Combination}): "
                + (r.Rule == SwayRule.WindOnly ? "30 % do vento passa o desaprumo, só o vento (alínea a)" : r.Rule == SwayRule.SwayOnly ? "o desaprumo governa (alínea b)" : "vento e desaprumo combinados (alínea c)"));
        }
        if (parts.Count == 0)
            return "Sem as imperfeições iniciais no cálculo: o modelo não tem casos de imperfeição, o desaprumo da análise está desligado e não há vento para a comparação da NBR 6118, 11.3.3.4.1.";
        return $"Desaprumo global pela NBR 6118, 11.3.3.4.1, com n = {columns} prumadas: {string.Join("; ", parts)}."
            + (pending ? " Pendência: ligue o desaprumo da análise (ou os casos de imperfeição) e calcule de novo." : " O desaprumo fica dispensado.");
    }

    /// <summary>
    /// Método de 2ª ordem do cálculo: 1ª ordem, P-Delta em cada combinação ou P-Delta com rigidez geométrica única (opção
    /// do Motor, #1312), com as mensagens dele: a combinação de referência, o aviso da barra mais comprimida que na
    /// referência (PDELTA_RIGIDEZ_UNICA_COMPRESSAO) e a nota de quando a opção não valeu.
    /// </summary>
    internal static IReadOnlyList<string> SecondOrderMethod(ResultSet set) =>
        set.Model?.Analysis.SheetingLateralStiffness is { } k
            ? [.. Method(set), $"Terças com mola lateral da telha de {N(k, "0.###")} kN/m por metro de terça, informada pelo usuário (eixo y local de cada terça, nos nós do modelo de análise); sem ela, a terça só tem as correntes e os apoios de lado."]
            : Method(set);

    private static IReadOnlyList<string> Method(ResultSet set)
    {
        var single = set.Messages.Where(m => m.Code.StartsWith("PDELTA_RIGIDEZ_UNICA", StringComparison.Ordinal)).ToList();
        string? Text(string code) => single.FirstOrDefault(m => m.Code == code)?.Text;
        if (set.SecondOrder is null)
            return ["Resultados de outro motor ou importados: a ordem da análise não é informada."];
        if (set.SecondOrder == false)
            return ["Análise de 1ª ordem (linear); os efeitos globais de 2ª ordem são avaliados pelo γz e pelo B2 abaixo."];
        var method = single.Any(m => m.Code is "PDELTA_RIGIDEZ_UNICA" or "PDELTA_RIGIDEZ_UNICA_COMPRESSAO")
            ? "Análise de 2ª ordem: " + (Text("PDELTA_RIGIDEZ_UNICA") ?? "P-Delta com uma rigidez geométrica só, a da combinação de maior carga vertical, usada em todas as combinações.")
                + " Cada caso é resolvido com essa rigidez e cada combinação é a soma dos casos."
            : "Análise de 2ª ordem por P-Delta, iterado em cada combinação." + (Text("PDELTA_RIGIDEZ_UNICA_IGNORADA") is { } ignored ? " " + ignored : "");
        return Text("PDELTA_RIGIDEZ_UNICA_COMPRESSAO") is { } warning ? [method, "Atenção: " + warning] : [method];
    }

    /// <summary>
    /// Quantitativos e taxas: aço das barras e das ligações por área em planta (kg/m²) e, no concreto, volume, fôrma e
    /// aço das armaduras por volume (kg/m³), com as barras do detalhamento (<see cref="ConcreteMemberDesigner.Quantities"/>).
    /// </summary>
    internal static MemorialChapter? Rates(StructuralModel document, IDesignForces? forces, ResultSet? set = null)
    {
        var notes = new List<string>();
        var rows = new List<IReadOnlyList<string>>();
        var takeoff = ConnectionQuantities.Of(document);
        var steel = Quantities.SteelMass(document.Members) + takeoff.SteelMass;
        var (plan, slabs) = RateArea(document);
        if (steel > 0)
        {
            rows.Add(["Aço das barras e das ligações", N(steel, "#,##0") + " kg", plan > 0 ? N(plan, "0.#") + (slabs ? " m² de lajes" : " m² em planta") : "—",
                plan > 0 ? N(steel / plan, "0.0") + " kg/m²" : "—"]);
        }

        if (forces is not null && (document.Stairs.Count > 0 || document.StripFootings.Count > 0 || document.Plates.Any(SlabChecks.IsConcreteWall) || document.Members.Any(m => ConcreteMemberDesigner.IsConcrete(m.Material))))
        {
            // Lajes com a armadura da flexão, como na tela do concreto e no assistente; sem elas o total saía sem o aço das lajes.
            var flexure = set is null ? null : SlabChecks.Flexure(document, set);
            var punching = set is null ? [] : SlabChecks.PunchingChecks(document, set);
            var q = ConcreteMemberDesigner.Quantities(document, forces,
                slabSteel: flexure?.ToDictionary(s => s.Plate, s => (s.AsBottomX, s.AsBottomY, s.AsTopX, s.AsTopY)),
                slabMoments: set is null ? null : SlabChecks.Moments(document, set), ribbedSteel: set is null ? null : SlabChecks.RibbedSteel(document, set),
                slabStuds: SlabChecks.Studs(punching), wallLayers: set is null ? null : SlabChecks.WallLayers(SlabChecks.Walls(document, set))) with { Stairs = StairDetail.Quantities(document) };
            rows.Add(["Concreto", N(q.Volume, "0.##") + " m³", N(q.Formwork, "0.#") + " m² de fôrma", "—"]);
            if (q.SteelMass > 0) // sem peça detalhada não há taxa
            {
                rows.Add(["Armadura do concreto", N(q.SteelMass, "#,##0") + " kg", N(q.DetailedVolume, "0.##") + " m³ das peças com barras", N(q.Rate, "0") + " kg/m³"]);
                rows.AddRange(q.Rates.Select(r => (IReadOnlyList<string>)[$"  {r.Kind}", "—", "—", N(r.Rate, "0") + " kg/m³" + (r.Unusual ? $" (fora da faixa usual {N(r.Low, "0")}–{N(r.High, "0")})" : "")]));
            }

            if (q.Undetailed is { Count: > 0 } outside)
                notes.Add("Fora da armadura: sem barras no detalhamento automático, o aço destas peças não está na armadura do concreto acima: "
                    + string.Join("; ", outside.Select(u => $"{u.Kind.ToLowerInvariant()}, {u.Count} peça(s) com {N(u.Volume, "0.##")} m³"))
                    + ". Some o aço delas antes de orçar.");
            if (punching.Where(r => r.Result.NeedsReinforcement && r.Studs is null).Select(r => r.Column.ToString(PtBr)).ToList() is { Count: > 0 } open)
                notes.Add($"Fora da armadura: a punção pede armadura sem disposição de conectores em {open.Count} pilar(es): {string.Join(", ", open)}.");
        }

        return rows.Count == 0 ? null : new MemorialChapter("Quantitativos e taxas",
            ["Massas pelos perfis e pelas peças das ligações. A taxa do aço é por m² de laje (todos os pavimentos) quando o modelo tem lajes; sem lajes, pela área em planta, o contorno das barras (num prédio em L conta o canto vazio). A armadura do concreto é a do detalhamento automático (ou a adotada na tela), das peças com barras.", .. notes],
            [new MemorialTable("Taxas", ["Item", "Quantidade", "Base", "Taxa"], rows), .. Fabrication(takeoff)]);
    }

    /// <summary>Lista de fabricação das ligações: peças, parafusos, chumbadores, solda e massa de cada uma, com o total.</summary>
    private static IEnumerable<MemorialTable> Fabrication(ConnectionTakeoff takeoff)
    {
        if (takeoff.PerConnection is not { Count: > 0 } each)
            yield break;
        IReadOnlyList<string> Row(string id, int plates, int bolts, int anchors, double weld, double mass) =>
            [id, plates.ToString(PtBr), bolts.ToString(PtBr), anchors.ToString(PtBr), N(weld, "0.00") + " m", N(mass, "0.0") + " kg"];
        yield return new MemorialTable("Ligações: lista de fabricação (chapas e solda em kg; parafusos e chumbadores em unidades)",
            ["Ligação", "Chapas", "Parafusos", "Chumbadores", "Solda", "Massa"],
            [.. each.Select(l => Row(l.Connection.ToString(PtBr), l.Plates, l.Bolts, l.Anchors, l.WeldLength, l.Mass)),
                Row("Total", each.Sum(l => l.Plates), each.Sum(l => l.Bolts), each.Sum(l => l.Anchors), each.Sum(l => l.WeldLength), each.Sum(l => l.Mass))]);
    }

    /// <summary>
    /// Área da taxa de aço: a soma das lajes horizontais (todos os pavimentos) ou, sem laje, a planta. Pela planta, o prédio
    /// de aço de 5 pavimentos dava 230 kg/m², cinco vezes a taxa por área construída.
    /// </summary>
    public static (double Area, bool Slabs) RateArea(StructuralModel document)
    {
        var slabs = document.Plates.Where(p => p.Kind == PlateKind.Slab && Math.Abs(PlaneGeometry.Normal(p.Outline).Z) > 0.99)
            .Sum(p => PlaneGeometry.Area(p.Outline));
        return slabs > 0 ? (slabs, true) : (Quantities.PlanArea(document.Members), false);
    }
}
