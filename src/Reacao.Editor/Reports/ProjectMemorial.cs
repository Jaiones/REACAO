using System.Globalization;
using Reacao.Codes;
using Reacao.Codes.Concrete;
using Reacao.Codes.Concrete.Detailing;
using Reacao.Codes.Concrete.Foundations;
using Reacao.Codes.Concrete.Slabs;
using Reacao.Codes.Design;
using Reacao.Codes.Memorial;
using Reacao.Codes.Nbr;
using Reacao.Codes.Timber;
using Reacao.Codes.Trail;
using Reacao.Connections.Design;
using Reacao.Connections.Model;
using Reacao.Core.Model;
using Reacao.Core.Preprocessing;
using Reacao.Editor.Results;
using Reacao.Solver;

namespace Reacao.Editor.Reports;

/// <summary>
/// Memorial do projeto inteiro (10.2b): junta numa <see cref="ApostilaDocument"/> as verificações de cada material e
/// elemento, com os resultados do último cálculo. São barras de aço, concreto e madeira, ligações e fundações, com o
/// vento, o sismo, as lajes e a punção em capítulos. Nenhuma conta é nova: cada parte chama a verificação da sua tela.
/// </summary>
public static partial class ProjectMemorial
{
    private static readonly CultureInfo PtBr = CultureInfo.GetCultureInfo("pt-BR");

    public const string SteelGroup = "Barras de aço";
    public const string ConcreteGroup = "Barras de concreto";
    public const string TimberGroup = "Barras de madeira";
    public const string ConnectionGroup = "Ligações";
    public const string FoundationGroup = "Fundações";

    public const string DeckGroup = "Lajes mistas (steel deck)";

    /// <summary>Monta o memorial. <paramref name="document"/> é o modelo do documento (barras inteiras, números da tela).</summary>
    /// <param name="exampleMember">Barra da análise explicada (só no nível apostila); nula: a de maior aproveitamento.</param>
    public static ApostilaDocument Build(StructuralModel document, ResultSet set, ApostilaLevel level, int? exampleMember = null) =>
        BuildWithProgress(document, set, level, exampleMember, null, CancellationToken.None);

    /// <summary><see cref="Build"/> com andamento e Cancelar (a verificação do galpão com ponte leva minutos).</summary>
    /// <param name="progress">Andamento: uma unidade por barra verificada e uma por etapa depois delas (ligações, fundações, capítulos).</param>
    public static ApostilaDocument BuildWithProgress(StructuralModel document, ResultSet set, ApostilaLevel level, int? exampleMember,
        IProgress<Reacao.Editor.Results.AnalysisProgress>? progress, CancellationToken cancellationToken)
    {
        // O memorial é em português: as notas das verificações formatam números com a cultura corrente, então sem isto o
        // mesmo projeto saía "6,3 mm" num Windows em português e "6.3 mm" noutro. A cultura segue para as tarefas paralelas.
        var (culture, ui) = (System.Globalization.CultureInfo.CurrentCulture, System.Globalization.CultureInfo.CurrentUICulture);
        // Perfis do usuário gravados no arquivo (formato 37): sem eles, o memorial montado fora da tela (varredura de projetos,
        // revisão antiga no Comparar revisões) deixava as barras desses perfis sem verificação (seção sem catálogo).
        ArgumentNullException.ThrowIfNull(document);
        using var profiles = Catalog.ProfileScope.For(document);
        try
        {
            System.Globalization.CultureInfo.CurrentCulture = System.Globalization.CultureInfo.CurrentUICulture = PtBr;
            return BuildInPortuguese(document, set, level, exampleMember, progress, cancellationToken);
        }
        finally
        {
            (System.Globalization.CultureInfo.CurrentCulture, System.Globalization.CultureInfo.CurrentUICulture) = (culture, ui);
        }
    }

    private static ApostilaDocument BuildInPortuguese(StructuralModel document, ResultSet set, ApostilaLevel level, int? exampleMember,
        IProgress<Reacao.Editor.Results.AnalysisProgress>? progress, CancellationToken cancellationToken)
    {
        ArgumentNullException.ThrowIfNull(document);
        ArgumentNullException.ThrowIfNull(set);
        var forces = new ResultDesignForces(set);
        var ultimate = forces.Combinations.Any(c => c.Ultimate);
        var results = new List<MemberCheckResult>();
        var elements = new List<ApostilaElement>();
        IReadOnlyList<SpacingIssue> spacing = [];
        var total = (ultimate ? document.Members.Count : 0) + 6;
        var done = 0;
        void Step(string what, int count = 1)
        {
            cancellationToken.ThrowIfCancellationRequested();
            done += count;
            progress?.Report(new Reacao.Editor.Results.AnalysisProgress(Math.Min(done, total), total, what));
        }

        if (ultimate)
        {
            // Medido uma vez: vira pendência de cada viga (ESPACAMENTO_LIVRE) e o capítulo do espaçamento.
            spacing = document.Members.Any(m => ConcreteMemberDesigner.IsConcrete(m.Material)) ? ConcreteMemberDesigner.SpacingIssues(document, forces, cancellationToken) : [];
            void Members(IMemberDesigner designer, Func<Member, bool> which, string group)
            {
                var ids = document.Members.Where(which).Select(m => m.Id).ToList();
                if (ids.Count == 0)
                    return;
                var checks = CheckWithProgress(designer, document, forces, ids, n => Step(group, n), cancellationToken);
                if (designer is ConcreteMemberDesigner)
                    checks = ConcreteMemberDesigner.WithDetailing(checks, document, forces, spacing);
                results.AddRange(checks);
                elements.AddRange(checks.OrderBy(r => r.MemberId).Select(r => ApostilaDocument.Named(document, r) with { Group = group }));
            }

            Members(new SteelMemberDesigner(new ConnectionNetSections(document)),
                m => m.Material.Kind != MaterialKind.Timber && !ConcreteMemberDesigner.IsConcrete(m.Material), SteelGroup);
            Members(new ConcreteMemberDesigner(), m => ConcreteMemberDesigner.IsConcrete(m.Material), ConcreteGroup);
            Members(new TimberMemberDesigner(), m => m.Material.Kind == MaterialKind.Timber, TimberGroup);
            elements.AddRange(Connections(document, forces));
            // Apoio de pilar de aço sem ligação gravada: a base que o gerador faria, verificada e marcada como pendência (não
            // está no modelo). A linha "base sem ligação gravada" das pendências continua, como na tela.
            elements.AddRange(ConnectionElements(document, ConnectionChecks.PreliminaryBases(document, forces), preliminary: true));
            Step(ConnectionGroup);
            // Steel deck: a faixa que governa de cada laje mista (Anexo N), com a trilha.
            elements.AddRange(SlabChecks.SteelDeck(document, set).Select(d => d.Result is { } r
                ? new ApostilaElement($"Laje {d.Name} ({d.Product}, vão {N(d.Span)} m, a pior de {d.Strips} faixa(s))", "ABNT NBR 8800", r.Checks, r.Notes) { Group = DeckGroup }
                : new ApostilaElement($"Laje {d.Name} ({d.Product})", null, [], [new(CriteriaIssueKind.Error, "LAJE_MISTA", d.Error ?? "Laje não verificada.")]) { Group = DeckGroup }));
        }

        elements.AddRange(Foundations(document, set));
        Step(FoundationGroup);

        var chapters = new List<MemorialChapter>();
        if (Wind(document) is { } wind)
            chapters.Add(wind with { Paragraphs = [.. wind.Paragraphs, .. WindHowTo(document)], Tables = [.. wind.Tables, .. WindTrace(document)], Figures = WindFigures(document) });
        if (WindTunnel(document) is { } tunnel)
            chapters.Add(tunnel);
        if (Seismic(document) is { } seismic)
            chapters.Add(seismic);
        if (ultimate && Slabs(document, set) is { } slabs)
            chapters.Add(slabs with { Tables = [.. slabs.Tables, .. PrestressDesign(document, set)] });
        if (Stairs(document) is { } stairs)
            chapters.Add(stairs);
        if (ultimate && MemberSteel(document, forces, results) is { } memberSteel)
            chapters.Add(memberSteel);
        Step("Lajes e punção");
        var ultimateNames = forces.Combinations.Where(c => c.Ultimate).Select(c => c.Name).ToHashSet(StringComparer.Ordinal);
        var supports = SupportEnvelopes(document, set, ultimateNames);
        var (loads, loadsOutside) = Loads(document, set);
        if (SupportTable(supports) is { } reactions)
        {
            var l = loads ?? new MemorialChapter("Cargas e reações", [], []);
            loads = l with
            {
                Paragraphs = [.. l.Paragraphs, "Reações de apoio: valores de cálculo (ELU) nos eixos globais; Fz > 0 = o apoio empurra a estrutura para cima (compressão na fundação), Fz < 0 = arrancamento. \"livre\" = o apoio não prende essa direção."],
                Tables = [.. l.Tables, reactions],
            };
        }
        if (LoadReductionApplied(document, forces) is { } reduction)
        {
            var l = loads ?? new MemorialChapter("Cargas e reações", [], []);
            loads = l with { Paragraphs = [.. l.Paragraphs, reduction.Text], Tables = [.. l.Tables, reduction.Table, .. reduction.Cuts is { } c ? [c] : Array.Empty<MemorialTable>()] };
        }

        if (loads is not null)
            chapters.Add(loads);
        if (MemorialFigures.Chapter(document, set, elements) is { } figures)
            chapters.Add(figures);
        Step("Figuras");
        if (Piles(document, set) is { } piles)
            chapters.Add(piles);
        if (FoundationSteel(document, ultimate ? forces : null) is { } steel)
            chapters.Add(steel);
        if (ultimate && BarSpacing(document, spacing) is { } spacingChapter)
            chapters.Add(spacingChapter);
        if (ultimate && Stability(document, set, forces) is { } stability)
            chapters.Add(stability);
        Step("Estabilidade global");
        if (Rates(document, ultimate ? forces : null, ultimate ? set : null) is { } rates)
            chapters.Add(Profiles(document) is { } profiles ? rates with { Tables = [.. rates.Tables, profiles] } : rates);
        Step("Quantitativos e taxas");

        // Avisos e erros do cálculo (carga que ficou fora, pano sem vento, caso fora das combinações) vão para as pendências.
        // O que as verificações não cobrem é a mesma lista do assistente (DesignCoverage).
        // Sem combinação última nem as barras nem as lajes são verificadas: o memorial diz isso em vez de sair sem elas.
        // Limite de combinações da NBR 8681 (galpão com ponte rolante): o motivo vai na abertura, com destaque, e a conclusão
        // do resumo diz que nada foi verificado, em vez de um memorial vazio ou "atende".
        var data = MemorialBuilder.Build(document);
        // shortcut: o código do Motor em texto; trocar por AnalysisRunner.MemoryShortCode quando o PR #1101 entrar.
        const string memoryShort = "MEMORIA_INSUFICIENTE";
        var notGenerated = set.Messages.FirstOrDefault(m => m.Code == AnalysisRunner.CombinationsMissingCode)?.Text
            ?? (set.Messages.FirstOrDefault(m => m.Code == memoryShort) is { } memory ? $"Nada foi verificado: {memory.Text}" : null);
        var limit = data.Criteria.Issues.FirstOrDefault(i => i.Kind == CriteriaIssueKind.Error && i.Id == "LIMITE");
        var incomplete = notGenerated
            ?? (ultimate && limit is not null
                ? $"As combinações gravadas não são as da NBR 8681 com os critérios atuais, que não puderam ser geradas: {limit.Message} As verificações usaram as combinações gravadas."
                : null);
        // Erro dos critérios (combinações geradas que não batem mais com eles, classe desconhecida): fica nas pendências e a
        // conclusão não pode dizer "atende" sem ressalva.
        var criteriaErrors = data.Criteria.Issues.Where(i => i.Kind == CriteriaIssueKind.Error && i.Id != "LIMITE").Select(i => $"Critérios: {i.Message}").Distinct().ToList();
        var stale = ultimate && incomplete is null && criteriaErrors.Count > 0;
        IEnumerable<string> noUltimate = incomplete is not null ? [incomplete, .. criteriaErrors]
            : ultimate || document.Members.Count == 0 ? criteriaErrors
            : [$"Sem combinação última (ELU) no cálculo: as {document.Members.Count} barra(s) não foram verificadas.", .. criteriaErrors];
        if (stale)
            incomplete = string.Join(" ", criteriaErrors.Select(e => e["Critérios: ".Length..]));
        // Redução da NBR 6120 (6.12): sem a opção ligada, os usos dos pisos ficam gravados só para consulta.
        if (document.LoadReductionFloors.Any(f => f.Reducible) && !document.Analysis.LoadReduction)
            noUltimate = noUltimate.Append("Redução das cargas variáveis da NBR 6120 (6.12) informada nos pisos e não aplicada: pilares e fundações foram verificados com a carga variável inteira, a favor da segurança.");
        // Barra sem limite de flecha sai "atende" (só com a nota): uma linha com a contagem para não passar despercebido.
        if (results.Count(r => r.Notes.Any(n => n.Id == "FLECHA_NAO_VERIFICADA")) is > 0 and var noDeflection)
            noUltimate = noUltimate.Append($"{noDeflection} barra(s) sem verificação de flecha: sem limite de flecha nos critérios ou sem combinação de serviço (ELS).");
        // Laje protendida fora do resultado (lançada depois do cálculo) não gera linha nenhuma nas tabelas dela.
        noUltimate = noUltimate.Concat(document.Plates.Where(p => p.Tendons is { Count: > 0 }
                && set.Model?.Shells.Any(s => (s.Id - 1) / AnalysisModel.PlateShellBlock == p.Id) != true)
            .Select(p => $"Laje {Slab(p.Id, SlabChecks.NameOf(document, p))} (com cabos) sem resultado no último cálculo: não foi verificada. Calcule de novo."));
        var outside = noUltimate.Concat(loadsOutside).Concat(DesignCoverage.Outside(document, slabsChecked: ultimate).Select(WithoutTools)).Concat(set.Messages
            .Where(m => m.Severity is MessageSeverity.Error or MessageSeverity.Warning && m.Code != AnalysisRunner.CombinationsMissingCode && m.Code != memoryShort)
            .Select(m => $"Cálculo: {m.Text}").Distinct()).ToList();
        data = data with { Criteria = data.Criteria with { Options = data.Criteria.Options.Select(o => o with { Value = OptionLabel(o.Value) }).ToList() } };
        var doc = new ApostilaDocument(level, data, elements) { Chapters = chapters, Outside = outside, Project = document.Project };
        var conclusion = incomplete ?? (ultimate || document.Members.Count == 0 ? null : "Nada foi verificado: o cálculo não tem combinação última (ELU). Gere as combinações e calcule de novo.");
        doc = doc with { Opening = [Summary(document, elements, ultimateNames, supports, doc.PendingSummary().Count, conclusion, chapters, loadsOutside)] };
        if (level != ApostilaLevel.Tutorial)
            return doc;
        var member = exampleMember ?? results.Where(r => r.Checks.Count > 0).MaxBy(r => r.Utilization)?.MemberId ?? document.Members.FirstOrDefault()?.Id;
        var caseResult = set.States.FirstOrDefault(s => s.Kind == ResultKind.Case && s.State is AnalysisResult)?.State as AnalysisResult;
        return member is { } mid && caseResult is not null && set.Model!.Members.Any(m => m.Id == mid)
            ? doc with { Analysis = MemberWalkthroughBuilder.Explain(set.Model!, caseResult, mid) }
            : doc;
    }

    /// <summary>
    /// Verifica as barras com andamento (galpão com ponte: minutos), avisado de 40 em 40 avos. Todas de uma vez: em pedaços,
    /// as threads esperavam a barra mais demorada de cada um (um quarto do tempo no prédio de aço).
    /// </summary>
    /// <param name="checkedCount">Quantas barras ficaram prontas desde o aviso anterior; nunca dois avisos ao mesmo tempo.</param>
    public static IReadOnlyList<MemberCheckResult> CheckWithProgress(IMemberDesigner designer, StructuralModel model, IDesignForces forces,
        IReadOnlyList<int> ids, Action<int>? checkedCount = null, CancellationToken cancellationToken = default)
    {
        var (gate, ready, step) = (new object(), 0, Math.Max(1, ids.Count / 40));
        var all = designer.Check(model, forces, ids, cancellationToken, () =>
        {
            lock (gate)
            {
                if (++ready < step)
                    return;
                checkedCount?.Invoke(ready);
                ready = 0;
            }
        });
        if (ready > 0)
            checkedCount?.Invoke(ready);
        return all;
    }

    // As linhas da cobertura terminam com as ferramentas do assistente "(gerar_ligacoes e reacao_ligacoes)": servem à IA,
    // não a quem assina o memorial nem a quem lê a tela.
    public static string WithoutTools(string line) =>
        System.Text.RegularExpressions.Regex.Replace(line, @" \((?:proposta \w+|gerar_\w+) e reacao_\w+\)(?=\.$)", "");

    // Valores das opções dos critérios como a tela da Configuração os mostra (configuracao.pt-BR.json, criteria.value.*): o
    // memorial saía com o valor gravado no arquivo ("pelo-material", "psi0", "nao") e com a classe de ψ vazia.
    private static readonly Dictionary<string, string> OptionLabels = new(StringComparer.Ordinal)
    {
        [""] = "(nenhuma)", ["metalica"] = "Metálica", ["pre-moldada-ou-madeira"] = "Pré-moldada ou madeira",
        ["moldada-no-local"] = "Concreto moldado no local", ["nao-informada"] = "Não informada", ["pelo-material"] = "Pelo material de cada elemento",
        ["separadas"] = "Separadas", ["agrupadas"] = "Agrupadas", ["conjuntas"] = "Conjuntas", ["sim"] = "Sim", ["nao"] = "Não",
        ["por-acao"] = "Por ação", ["auto"] = "Automático", ["psi0"] = "ψ0", ["psi2"] = "ψ2", ["elu"] = "Nas combinações últimas", ["todas"] = "Todas",
    };

    private static string OptionLabel(string value) => OptionLabels.GetValueOrDefault(value, value);

    // Laje sem nome saía com a coluna vazia no memorial: vale o id, como na tela.
    /// <summary>Momentos da nervurada em serviço: o da frequente em valor absoluto, com o lugar da fissura que governa (que diz a face e a unidade).</summary>
    internal static string RibbedMoments(SlabServiceRow r) =>
        $"{N(r.MaQuasiPermanent)} / {N(Math.Abs(r.MaFrequent))}{(r.CrackAt is { } at ? $" ({at})" : "")}";

    private static string Slab(int plate, string? name) => string.IsNullOrEmpty(name) ? $"L{plate}" : name;

    private static string N(double v, string format = "0.##")
    {
        if (!double.IsFinite(v))
            return "—";
        var s = v.ToString(format, PtBr);
        return s.StartsWith('-') && s.AsSpan(1).IndexOfAnyExcept("0,.") < 0 ? s[1..] : s; // sem "-0,0" nas reações
    }

    private static string Kind(SteelConnection c) => c switch
    {
        ShearPlateConnection => "chapa de cisalhamento",
        DoubleAngleConnection => "dupla cantoneira",
        EndPlateConnection => "chapa de topo",
        ColumnBaseConnection => "base de pilar",
        SpliceConnection => "emenda",
        _ => "ligação genérica",
    };

    /// <summary>Figura da ligação (vista do lado da viga apoiada); sem figura quando a geometria não fecha.</summary>
    private static string? Figure(StructuralModel model, SteelConnection c)
    {
        try
        {
            return ConnectionFigure.Svg(model, c);
        }
        catch (ArgumentException)
        {
            return null;
        }
    }

    /// <summary>Ligações de aço (ConnectionChecks), com a trilha da verificação que governa.</summary>
    private static IEnumerable<ApostilaElement> Connections(StructuralModel model, IDesignForces forces)
    {
        if (model.Connections.Count == 0)
            yield break;
        // Do mesmo cálculo, a verificação já feita pela leitura das ligações (sobre o modelo calculado) vale aqui.
        var checks = forces is Results.ResultDesignForces rd && rd.Set.Model?.Connections.Count == model.Connections.Count
            ? rd.ConnectionChecks() : ConnectionChecks.Run(model, forces);
        foreach (var e in ConnectionElements(model, checks, preliminary: false))
            yield return e;
    }

    /// <summary>
    /// Uma linha por ligação nos quadros; por extenso, uma conta por grupo de ligações iguais, a da que governa, com os números
    /// das outras (pedido do João, 29/12/2026).
    /// </summary>
    private static IEnumerable<ApostilaElement> ConnectionElements(StructuralModel model, IReadOnlyList<ConnectionCheckResult> checks, bool preliminary)
    {
        var groups = ConnectionGroups.Of(model, checks).Where(g => g.All.Count > 1).SelectMany(g => g.All.Select(r => (r.Connection.Id, g))).ToDictionary(x => x.Id, x => x.g);
        foreach (var (r, e) in checks.Zip(SingleConnections(model, checks, preliminary)))
        {
            if (!groups.TryGetValue(r.Connection.Id, out var g))
                yield return e;
            else if (g.Governing.Connection.Id != r.Connection.Id)
                yield return e with { Covered = true };
            else
            {
                var others = g.All.Where(x => x != g.Governing).ToList();
                var lowest = g.All.Where(x => x.Trail!.All().Any(s => s.Id.StartsWith(MinimumForce.StepId, StringComparison.Ordinal))).Select(x => x.Connection.Id).ToList();
                yield return e with
                {
                    Alike = $"Grupo de {g.All.Count} ligações iguais (geometria, perfis, tipo e detalhe). Esta é a mais solicitada, e a conta dela vale para "
                        + (preliminary ? $"as dos nós {ConnectionGroups.Ids(others.Select(x => x.Connection.Node))}" : $"as ligações {ConnectionGroups.Ids(others.Select(x => x.Connection.Id))}")
                        + ". Cada uma foi conferida com os esforços dela, com aproveitamento igual ou menor que este."
                        + (lowest.Count > 0 && !preliminary ? $" Dimensionadas pela força mínima da norma, por terem força de cálculo menor: {ConnectionGroups.Ids(lowest)}." : ""),
                };
            }
        }
    }

    private static IEnumerable<ApostilaElement> SingleConnections(StructuralModel model, IReadOnlyList<ConnectionCheckResult> checks, bool preliminary)
    {
        foreach (var r in checks)
        {
            var c = r.Connection;
            var name = preliminary ? $"Base pré-dimensionada ({Kind(c)}, nó {c.Node})" : $"Ligação {c.Id} ({Kind(c)}, nó {c.Node})";
            if (r.Problem is not null || r.Trail is null)
            {
                yield return new ApostilaElement(name, null, [], [new(CriteriaIssueKind.Error, "LIGACAO", r.Problem ?? "Ligação não verificada.")])
                {
                    Group = ConnectionGroup,
                    Node = c.Node,
                };
                continue;
            }

            // a raiz resume a ligação; governa o passo com o maior aproveitamento abaixo dela. Conta que só entra na raiz (o
            // diâmetro do chumbador e a largura da placa da base) governa pela raiz: o quadro não mostra menos que a tela.
            var verdicts = r.Trail.All().Where(s => s.Verdict is not null && !ReferenceEquals(s, r.Trail)).ToList();
            if (r.Trail.Verdict is { } whole && !verdicts.Any(s => s.Verdict!.Utilization >= whole.Utilization - 1e-9))
                verdicts.Add(r.Trail);
            var governing = verdicts.MaxBy(s => s.Verdict!.Utilization);
            var norm = governing?.Norm ?? r.Trail.Norm ?? new NormReference("ABNT NBR 8800", "2024");
            var check = new MemberCheck(r.Trail.Id, governing?.Title ?? r.Trail.Title, norm, r.Combination ?? "", 0,
                governing?.Verdict?.Utilization ?? 0, r.Trail);
            var warnings = r.Trail.All().Where(s => s.Id.EndsWith(".aviso", StringComparison.Ordinal))
                .Select(s => new CriteriaIssue(CriteriaIssueKind.Note, "LIGACAO_AVISO", $"{s.Title}. {s.Comment}", s.Norm)).ToList();
            // Modo de falha que a verificação não cobre: com o veredito "atende", a ligação atende com pendência.
            warnings.AddRange(r.Pending.Select(p => new CriteriaIssue(CriteriaIssueKind.Note, PendingChecks.ConnectionPendingNote, $"{p} (não verificado nesta ligação).")));
            if (preliminary)
                warnings.Insert(0, new CriteriaIssue(CriteriaIssueKind.Note, PendingChecks.PreliminaryBaseNote,
                    "Pré-dimensionamento: base gerada e verificada pelo programa, mas não gravada no modelo; grave as ligações (Gerar ligações) para que ela faça parte do projeto."));
            yield return new ApostilaElement(name, norm.Code, verdicts.Count == 0 ? [] : [check], warnings) { Group = ConnectionGroup, Figure = Figure(model, c), Node = c.Node };
        }
    }

    /// <summary>
    /// Trechos do detalhamento automático das vigas com barras paralelas a menos do espaçamento livre de 18.3.2.2 (que vale
    /// também nas emendas), com o local; sem trechos, o capítulo não sai. Cada encontro entre duas vigas sai uma vez (o
    /// aviso vem das duas), separado em nó ou emenda (até 0,5 m da ponta da viga: resolver no detalhamento ou na obra) e
    /// aperto no vão.
    /// </summary>
    internal static MemorialChapter? BarSpacing(StructuralModel model, IReadOnlyList<SpacingIssue> issues)
    {
        var once = issues.Where(i => i.Member <= i.OtherMember || model.Members.All(o => o.Id != i.OtherMember)
            || !issues.Any(o => o.Member == i.OtherMember && o.OtherMember == i.Member && o.Mark == i.OtherMark && o.OtherMark == i.Mark)).ToList();
        if (once.Count == 0)
            return null;
        bool AtJoint(SpacingIssue i) => model.Members.FirstOrDefault(o => o.Id == i.Member) is not { } m || i.X < 0.5 || i.X + i.Length > m.Length - 0.5;
        var (joints, spans) = (once.Where(AtJoint).ToList(), once.Where(i => !AtJoint(i)).ToList());
        MemorialTable Table(string title, IEnumerable<SpacingIssue> rows) => new(title, ["Viga", "Barra", "Com", "x (m)", "Trecho (m)", "Livre (mm)", "Mínimo (mm)"],
            rows.Select(i => (IReadOnlyList<string>)[i.Member.ToString(PtBr), i.Mark, i.OtherMember == i.Member ? i.OtherMark : $"{i.OtherMark} ({i.OtherMember})",
                N(i.X), N(i.Length), N(i.Clear * 1000, "0.#"), N(i.Required * 1000, "0.#")]).ToList());
        return new MemorialChapter("Espaçamento livre das barras",
            [$"Pendência: {once.Count} encontros do detalhamento automático das vigas ficam com barras paralelas a menos do espaçamento livre mínimo entre faces (NBR 6118:2023, 18.3.2.2, que vale também nas emendas por traspasse): {joints.Count} em nó ou emenda, a resolver no detalhamento ou na obra (desencontrar a emenda, encostar as barras do traspasse ou passar a barra por dentro da gaiola do pilar), e {spans.Count} no vão, a corrigir nas barras da viga na tela do concreto."],
            [.. new[] { ("Em nó ou emenda (resolver no detalhamento ou na obra)", joints), ("No vão (corrigir as barras)", spans) }
                .Where(t => t.Item2.Count > 0).Select(t => Table(t.Item1, t.Item2))])
        {
            Norms = [new NormReference("ABNT NBR 6118", "2023", "18.3.2.2")],
        };
    }

    /// <summary>
    /// Lista de ferros das fundações (<see cref="ConcreteMemberDesigner.FoundationRebars"/>, a mesma do módulo Fundações):
    /// cada posição com bitola, quantidade e comprimento (<see cref="ConcreteMemberDesigner.BarLength"/>), e o resumo por bitola (<see cref="BarSchedule"/>).
    /// </summary>
    private static MemorialChapter? FoundationSteel(StructuralModel model, IDesignForces? forces)
    {
        // Uma fundação por vez levava ~10 s no prédio de 8 pavimentos (cada uma verifica todas as combinações); a ordem fica.
        var marks = model.Foundations.OrderBy(f => f.Id).AsParallel().AsOrdered()
            .SelectMany(f => ConcreteMemberDesigner.FoundationRebars(model, f.Id, forces) is not { } rebars ? []
                : rebars.Bars.Select(b => new BarMark(b.Mark, b.Diameter, Math.Max(1, b.Count), ConcreteMemberDesigner.BarLength(b))).Concat(rebars.Listed).Select(b => (Foundation: f.Id, Mark: b)))
            // As esperas vêm uma barra por linha (8 linhas iguais "F1.E 1 × 1,28 m"): mesma posição, bitola e comprimento somam.
            .GroupBy(m => (m.Foundation, m.Mark.Mark, m.Mark.Diameter, Length: Math.Round(m.Mark.Length, 3)))
            .Select(g => (g.Key.Foundation, Mark: g.First().Mark with { Quantity = g.Sum(m => m.Mark.Quantity) }))
            .Select(g => (Foundation: g.Foundation.ToString(PtBr), g.Mark)).AsEnumerable()
            .Concat(model.StripFootings.OrderBy(f => f.Id).SelectMany(f => FoundationDesigner.StripSchedule(f.On(model)), (f, mark) => (Foundation: $"corrida {f.Id}", Mark: mark)))
            .ToList();

        if (marks.Count == 0)
            return null;
        var all = marks.Select(m => m.Mark).ToList();
        return new MemorialChapter("Armadura das fundações",
            ["Posições das barras de cada fundação, com a armadura gravada ou, sem ela, a do detalhamento automático; massa pela massa linear nominal do aço (NBR 6118:2023, 8.3.3), sem perda de corte e dobra." + (marks.Any(m => ConcreteMemberDesigner.IsLeverMark(m.Mark.Mark)) ? " Na viga alavanca: AS em cima, AI embaixo, AP de pele, AE1 estribos na sapata e AE2 no vão." : "")],
            [
                new MemorialTable("Lista de ferros", ["Fundação", "Posição", "φ (mm)", "Quant.", "Compr. unit. (m)", "Massa (kg)"],
                    marks.Select(m => (IReadOnlyList<string>)[m.Foundation, m.Mark.Mark, N(m.Mark.Diameter * 1000, "0.#"),
                        m.Mark.Quantity.ToString(PtBr), N(m.Mark.Length), N(m.Mark.Mass, "0.0")]).ToList()),
                new MemorialTable($"Resumo por bitola (total {N(all.Sum(m => m.Mass), "0.0")} kg)", ["φ (mm)", "Comprimento (m)", "Massa (kg)"],
                    BarSchedule.Summary(all).Select(l => (IReadOnlyList<string>)[N(l.Diameter * 1000, "0.#"), N(l.Length, "0.0"), N(l.Mass, "0.0")]).ToList()),
            ])
        {
            Norms = [new NormReference("ABNT NBR 6118", "2023", "8.3.3")],
        };
    }

    /// <summary>
    /// Fundações gravadas (formato 24) verificadas por <see cref="FoundationDesigner.Check"/> com as reações de cada
    /// combinação, nos eixos a e b da fundação, como a janela de Fundações faz.
    /// </summary>
    private static IEnumerable<ApostilaElement> Foundations(StructuralModel model, ResultSet set) =>
        FoundationChecks.Run(model, set).Select(r => ApostilaElement.From(r.Result) with
        {
            Name = $"Fundação {r.Foundation.Id} ({FoundationChecks.Kind(r.Foundation)}, nó {r.Node}, {N(r.Foundation.A)} × {N(r.Foundation.B)} × {N(r.Foundation.H)} m{(r.Foundation.LeverBeam is { } v ? $", viga alavanca {N(v.Width)} × {N(v.Height)} m" : "")}{(r.Foundation.Socket is { } s ? $", cálice com embutimento de {N(s.Embedment)} m" : "")})",
            Group = FoundationGroup,
            Member = null,
            Node = r.Node,
            Figure = FoundationFigure.Svg(r.Foundation, id => model.Nodes.FirstOrDefault(n => n.Id == id) is { } n ? (n.X, n.Y) : null,
                lever: r.Foundation.Kind is not (FoundationKind.EdgeFooting or FoundationKind.CombinedFooting) || ConcreteMemberDesigner.FoundationRebars(model, r.Foundation.Id) is not { } bars ? null
                    : model.GetNode(r.Node).Z - r.Foundation.Pedestal(model).Height - r.Foundation.H is var z
                        ? ConcreteMemberDesigner.DrawLever(model, r.Foundation, bars.Bars, z) ?? ConcreteMemberDesigner.DrawCombined(model, r.Foundation, bars.Bars, z) : null),
        }).Concat(SlabChecks.PileGroups(model, set).Select(r => ApostilaElement.From(r.Result) with
        {
            Name = $"Grupo de estacas {r.Group.Id} ({r.Piles.Count} estacas de {N(r.Group.Diameter)} m)",
            Group = FoundationGroup,
            Member = null,
            Node = r.Result.MemberId,
        })).Concat(StripFootingChecks.Run(model, set).Select(r => ApostilaElement.From(r.Result) with
        {
            Name = $"Sapata corrida {r.Footing.Id} ({(r.Footing.Wall is { } wall ? $"parede {wall}" : $"parede de alvenaria, G = {N(r.Footing.Dead)} e Q = {N(r.Footing.Live)} kN/m")}, {N(r.Footing.B)} × {N(r.Footing.H)} m, {N(r.Footing.Length)} m de comprimento{(r.Footing.Edge == StripEdge.None ? "" : ", parede na borda")})",
            Group = FoundationGroup,
            Member = null,
            Node = null,
            Figure = FoundationFigure.Strip(r.Footing),
        }));

    /// <summary>Reação e recalque de cada estaca dos grupos (formato 44, ADR 0268), com os dados da interação.</summary>
    private static MemorialChapter? Piles(StructuralModel model, ResultSet set)
    {
        var groups = SlabChecks.PileGroups(model, set);
        if (groups.Count == 0)
            return null;
        static string Or(double? v, string format) => v is { } x ? double.IsFinite(x) ? N(x, format) : "∞" : "—";
        return new MemorialChapter("Estacas em grupo",
            ["Cada estaca carregada afunda as vizinhas (interação de Randolph e Wroth, 1979, com o fator ξ de Mylonakis e Gazetas, 1998). Rk são as reações de serviço, Rd a de cálculo e w o maior recalque de serviço da cabeça; valor negativo é tração. A punção usa a taxa mínima de armadura da laje.",
             .. groups.Select(g => $"Grupo {g.Group.Id}: D = {N(g.Group.Diameter)} m, raio de influência r_m = {N(g.Group.InfluenceRadius)} m, ξ = {N(g.Group.Interaction)}, carga admissível {(g.Group.Capacity is { } c ? N(c, "0.#") + " kN" : "não informada")}.")],
            groups.Select(g => new MemorialTable($"Grupo {g.Group.Id}: reações e recalques",
                ["Nó", "x (m)", "y (m)", "Rk,máx (kN)", "Rk,mín (kN)", "Rd,máx (kN)", "w (mm)", "Rk / Radm", "Punção"],
                g.Piles.Select(p => (IReadOnlyList<string>)[p.Node.ToString(PtBr), N(p.X), N(p.Y), Or(p.Max, "0.0"), Or(p.Min, "0.0"), Or(p.Design, "0.0"),
                    Or(p.Settlement * 1000, "0.00"), Or(p.Utilization, "0.00"), Or(p.Punching, "0.00")]).ToList())
            {
                Failing = g.Piles.Select((p, i) => (p, i)).Where(t => t.p.Utilization > 1 || t.p.Punching > 1).Select(t => t.i).ToHashSet(),
            }).ToList())
        {
            Norms = [new NormReference("ABNT NBR 6122", "2019"), new NormReference("ABNT NBR 6118", "2023", "19.5")],
        };
    }

    /// <summary>Escadas do modelo (formato 61): medidas, cargas, reações nas vigas e o dimensionamento por metro de largura.</summary>
    private static MemorialChapter? Stairs(StructuralModel model)
    {
        if (model.Stairs.Count == 0)
            return null;
        static string Name(StairRun s) => s.Name.Length > 0 ? $"{s.Id} ({s.Name})" : s.Id.ToString(PtBr);
        static string Cm2(double m2) => N(m2 * 1e4, "0.00");
        var checks = StairChecks.Run(model);
        var details = checks.Select(c => StairDetail.Of(c, model.Members, model.Plates)).ToList();
        bool Ok(int i) => checks[i].Ok && details[i] is not { Anchored: false };
        var anchored = details.OfType<StairDetail>().SelectMany(d => d.Anchorages.Select(a => (d.Stair, A: a))).ToList();
        return new MemorialChapter("Escadas",
            ["Cada lance é uma laje inclinada biapoiada, armada no sentido do lance, com a carga por m² de projeção horizontal: 25·h/cos α da laje, 25·e/2 dos degraus, revestimento e uso (roteiro de Carvalho e Pinheiro, vol. 2). A escada não entra com rigidez no pórtico: as reações vão, uniformes na largura, para a viga ou a laje de cada ponta, sem torção na viga nem empuxo horizontal. A ancoragem é conferida nas vigas de concreto dos apoios, com espera na de baixo; em laje, viga de aço ou terreno ela não é verificada, nem a vibração e o patamar apoiado em três bordas."],
            [
                new MemorialTable("Medidas e reações de serviço",
                    ["Escada", "Vão (m)", "Largura (m)", "Espelhos", "e / s (cm)", "h (cm)", "g patamar / lance (kN/m²)", "q (kN/m²)", "R embaixo g / q (kN/m)", "R em cima g / q (kN/m)"],
                    checks.Select(c => c.Stair).Select(s =>
                    {
                        var (g, q) = (s.Reactions(1, 0), s.Reactions(0, 1));
                        return (IReadOnlyList<string>)[Name(s), N(s.Span), N(s.Width), s.Risers.ToString(PtBr), $"{N(s.Riser * 100, "0.0")} / {N(s.Tread * 100, "0.0")}", N(s.Thickness * 100, "0.#"),
                            $"{N(s.DeadLoad.Landing)} / {N(s.DeadLoad.Flight)}", N(s.Live), $"{N(g.Start)} / {N(q.Start)}{(s.OnGround ? " (no terreno)" : "")}", $"{N(g.End)} / {N(q.End)}"];
                    }).ToList()),
                new MemorialTable("Dimensionamento por metro de largura (17.2.2, 19.4.1, Tabela 19.1, 17.3.2.1 e 17.3.3.2)",
                    ["Escada", "fck (MPa)", "Md (kN·m/m)", "As principal (cm²/m)", "Distribuição (cm²/m)", "Vd / VRd1 (kN/m)", "Flecha / limite (mm)", "wk / limite (mm)", "Situação"],
                    checks.Select((c, i) => (IReadOnlyList<string>)(c is { Flight: { } f, Service: { } v }
                        ? [Name(c.Stair), N(c.Stair.Fck, "0"), N(f.Md), Cm2(f.Main.As), Cm2(f.Distribution), $"{N(f.Vd)} / {N(f.VRd1)}", $"{N(v.Deflection * 1000, "0.0")} / {N(v.DeflectionLimit * 1000, "0.0")}",
                            $"{N(v.CrackWidth * 1000, "0.00")} / {N(v.CrackLimit * 1000, "0.0")}", Ok(i) ? "atende" : "NÃO ATENDE"]
                        : [Name(c.Stair), N(c.Stair.Fck, "0"), "", "", "", "", "", "", $"NÃO ATENDE: {c.Error}"])).ToList())
                {
                    Failing = checks.Select((c, i) => (c, i)).Where(t => !Ok(t.i)).Select(t => t.i).ToHashSet(),
                },
                new MemorialTable("Ancoragem da barra principal nas vigas de apoio, da face de dentro (18.3.2.4.1)",
                    ["Escada", "Apoio", "Ponta", "Pedido (cm)", "Disponível (cm)", "Situação"],
                    anchored.Select(x => (IReadOnlyList<string>)[Name(x.Stair), x.A.End ? "de cima" : "de baixo (espera)", x.A.Hook ? "com gancho" : "reta",
                        N(x.A.Need * 100, "0.0"), N(x.A.Room * 100, "0.0"), x.A.Ok ? "atende" : "NÃO ATENDE"]).ToList())
                {
                    Failing = anchored.Select((x, i) => (x, i)).Where(t => !t.x.A.Ok).Select(t => t.i).ToHashSet(),
                },
                new MemorialTable("Barras (18.2.3 no canto reentrante, 20.1 e Tabela 19.1)",
                    ["Escada", "Posição", "Quantidade", "φ (mm)", "Espaçamento (cm)", "Comprimento (cm)", "Massa (kg)"],
                    details.OfType<StairDetail>().SelectMany(d => d.Bars.Select(b => (IReadOnlyList<string>)
                        [Name(d.Stair), b.Mark, b.Count.ToString(PtBr), N(b.Diameter * 1000, "0.0"), N(b.Spacing * 100, "0.#"), N(b.Length * 100, "0"), N(b.Mass, "0.0")])).ToList()),
            ])
        {
            Norms = [new NormReference("ABNT NBR 6118", "2023"), new NormReference("ABNT NBR 6120", "2019")],
        };
    }

    /// <summary>Vento da NBR 6123: os dados do projeto e a pressão dinâmica no topo, com S1, S2 e S3 citados.</summary>
    private static MemorialChapter? Wind(StructuralModel model)
    {
        if (model.Wind is not { } w || w.Validate().Count > 0)
            return null;
        var code = w.Edition switch
        {
            "NBR6123:2023" => Nbr6123.Edition2023,
            "NBR6123:1988" => Nbr6123.Edition1988,
            _ => null,
        };
        var paragraphs = new List<string>();
        var tables = new List<MemorialTable>();
        var norms = new List<NormReference>();
        var rows = new List<IReadOnlyList<string>>
        {
            new[] { "Velocidade básica V0", N(w.V0, "0.#") + " m/s", "" },
            new[] { "Categoria de rugosidade", w.Category, "" },
            new[] { "Grupo do S3", w.S3Group.ToString(PtBr), "" },
            new[] { "Cpi", string.Join("; ", w.Cpi.Select(c => N(c))), "" },
            new[] { "Direções", string.Join("; ", w.Directions.Select(d => N(d, "0") + "°")), "" },
        };
        if (code is not null && model.Nodes.Count > 0)
        {
            var zTop = model.Nodes.Max(n => n.Z) - model.Nodes.Min(n => n.Z);
            var plan = Math.Max(model.Nodes.Max(n => n.X) - model.Nodes.Min(n => n.X), model.Nodes.Max(n => n.Y) - model.Nodes.Min(n => n.Y));
            var largest = Math.Max(plan, zTop);
            var buildingClass = w.BuildingClass is { } bc ? Enum.Parse<BuildingClass>(bc) : code.ClassFor(largest);
            var s2 = code.S2(Enum.Parse<TerrainCategory>(w.Category), buildingClass, Math.Max(zTop, 0.1));
            var s3 = code.S3(w.S3Group);
            var vk = code.CharacteristicSpeed(w.V0, w.S1, s2.Value, s3.Value);
            var q = code.DynamicPressure(vk);
            rows.Add([$"Classe da edificação (maior dimensão {N(largest)} m)", buildingClass.ToString(), ""]);
            rows.Add(["S1", N(w.S1, "0.###"), ""]);
            rows.Add([$"S2 no topo (z = {N(zTop)} m)", N(s2.Value, "0.###"), s2.Source.ToString()]);
            rows.Add(["S3", N(s3.Value, "0.###"), s3.Source.ToString()]);
            rows.Add(["Vk = V0·S1·S2·S3", N(vk, "0.#") + " m/s", ""]);
            rows.Add(["q = 0,613·Vk²", N(q, "0.###") + " kN/m²", ""]);
            norms.AddRange([s2.Source, s3.Source]);
            paragraphs.Add($"Vento pela {code.Designation}:{code.Edition}. Os casos de vento foram gerados nos panos de carga com as pressões de cada direção e Cpi; a pressão no topo resume a ação.");
        }
        else
        {
            paragraphs.Add($"Vento pela {w.Edition}.");
        }

        tables.Add(new MemorialTable("Dados do vento", ["Grandeza", "Valor", "Fonte"], rows));
        var cases = model.LoadCases.Where(c => c.WindOrigin is not null).ToList();
        if (cases.Count > 0)
        {
            tables.Add(new MemorialTable("Casos de vento gerados", ["Caso", "Direção", "Cpi"],
                cases.Select(c => (IReadOnlyList<string>)[c.Name, N(c.WindOrigin!.Direction, "0") + "°", N(c.WindOrigin.Cpi)]).ToList()));
        }

        return new MemorialChapter("Vento", paragraphs, tables) { Norms = norms };
    }

    /// <summary>
    /// Túnel virtual (OpenFOAM, ADR 0230): o que ficou gravado no arquivo (versão, malha, Vk(h), Cp e σ por pano) e o Ce
    /// da NBR 6123 no mesmo pano, pelo gerador de casos com Cpi 0 e 1, para comparar. O Cp é do OpenFOAM, não do Reação.
    /// </summary>
    // Panos soltos pela mensagem que a ponte OpenFOAM grava com a direção ("Panos soltos (...): 4, 5. ..."); o Editor não
    // enxerga Reacao.OpenFoam. shortcut: lê o texto; quando a lista virar campo do arquivo (formato novo), ler o campo.
    private static HashSet<int> FreeTunnelPanels(WindTunnelDirection t)
    {
        var line = t.Messages?.FirstOrDefault(m => m.StartsWith("Panos soltos", StringComparison.Ordinal));
        var i = line?.IndexOf("): ", StringComparison.Ordinal) ?? -1;
        if (line is null || i < 0) return [];
        var list = line[(i + 3)..].Split('.')[0];
        return list.Split(',').Select(x => int.TryParse(x.Trim(), NumberStyles.Integer, CultureInfo.InvariantCulture, out var n) ? n : -1).Where(n => n > 0).ToHashSet();
    }

    // Líquido do pano solto vem contra a normal do contorno (OpenFoamWindCases.AsTable): troca o sinal quando ela aponta
    // para dentro. Parede (normal quase horizontal): fora é longe do centro dos panos rodados; cobertura: fora é para cima.
    private static double TableSignCp(StructuralModel model, WindTunnelDirection t, int id, double cp)
    {
        if (model.FindLoadPanel(id) is not { } panel) return cp;
        var pts = t.Panels.Select(p => model.FindLoadPanel(p.Panel)).OfType<LoadPanel>().SelectMany(p => p.Outline).ToList();
        var center = new Vector3((pts.Min(p => p.X) + pts.Max(p => p.X)) / 2, (pts.Min(p => p.Y) + pts.Max(p => p.Y)) / 2, (pts.Min(p => p.Z) + pts.Max(p => p.Z)) / 2);
        var normal = PlaneGeometry.Normal(panel.Outline);
        if (Math.Abs(normal.Z) >= 0.05) return normal.Z >= 0 ? cp : -cp;
        var c = panel.Outline.Aggregate(Vector3.Zero, (s, v) => s + v) * (1.0 / panel.Outline.Count);
        return Vector3.Dot(normal, c - center) >= 0 ? cp : -cp;
    }

    // Casos do túnel gravados e, por caso, os panos que ficaram com o Ce da tabela (OpenFoamWindCases, opção tableFloor:
    // "... no lugar do túnel nos panos: 3, 5."). shortcut: lê a descrição; se a lista virar campo do arquivo, ler o campo.
    private const string TableFloorPanels = " no lugar do túnel nos panos: ";
    private const string OppositePanels = " no caso alternativo, com o sinal da tabela nos panos: ";

    // Panos com o Ce da tabela no caso alternativo "(OpenFOAM, tabela)" de cada direção (túnel maior e de sinal contrário).
    private static List<(double Direction, HashSet<int> Panels)> OppositeCases(StructuralModel model) =>
        model.LoadCases.Where(c => c.Nature == LoadNature.Wind && c.WindOrigin is not null && c.Name.EndsWith("(OpenFOAM, tabela)", StringComparison.Ordinal))
            .Select(c =>
            {
                var i = c.Description?.IndexOf(OppositePanels, StringComparison.Ordinal) ?? -1;
                var set = i < 0 ? [] : c.Description![(i + OppositePanels.Length)..].Split('.')[0].Split(',')
                    .Select(x => int.TryParse(x.Trim(), NumberStyles.Integer, CultureInfo.InvariantCulture, out var n) ? n : -1).Where(n => n > 0).ToHashSet();
                return (c.WindOrigin!.Direction, set);
            }).ToList();

    private static List<(double Direction, double Cpi, HashSet<int> Table)> TunnelCases(StructuralModel model) =>
        model.LoadCases.Where(c => c.Nature == LoadNature.Wind && c.WindOrigin is not null && c.Name.EndsWith("(OpenFOAM)", StringComparison.Ordinal))
            .Select(c =>
            {
                var i = c.Description?.IndexOf(TableFloorPanels, StringComparison.Ordinal) ?? -1;
                var table = i < 0 ? [] : c.Description![(i + TableFloorPanels.Length)..].Split('.')[0].Split(',')
                    .Select(x => int.TryParse(x.Trim(), NumberStyles.Integer, CultureInfo.InvariantCulture, out var n) ? n : -1).Where(n => n > 0).ToHashSet();
                return (c.WindOrigin!.Direction, c.WindOrigin.Cpi, table);
            }).ToList();

    // Origem da carga aplicada no pano: túnel, tabela (em todos os Cpi ou só em alguns) ou traço sem caso do túnel.
    private static string Adopted(List<(double Direction, double Cpi, HashSet<int> Table)> cases, double direction, int panel)
    {
        var mine = cases.Where(c => Math.Abs(c.Direction - direction) < 1e-6).ToList();
        if (mine.Count == 0) return "—";
        var table = mine.Where(c => c.Table.Contains(panel)).ToList();
        if (table.Count == 0) return "túnel";
        return table.Count == mine.Count ? "NBR 6123" : "NBR 6123 (Cpi " + string.Join("; ", table.Select(c => N(c.Cpi, "+0.0#;−0.0#;0"))) + ")";
    }

    internal static MemorialChapter? WindTunnel(StructuralModel model)
    {
        var runs = model.WindTunnel.Where(t => t.Validate().Count == 0).OrderBy(t => t.Direction).ToList();
        if (runs.Count == 0)
            return null;
        var paragraphs = new List<string>
        {
            "Coeficientes de pressão externa calculados pelo túnel virtual, com o OpenFOAM instalado pelo usuário: RANS " +
            "permanente com k-ω SST, edificação isolada em terreno plano, domínio com 10H a montante e 15H a jusante (COST 732, com a entrada no dobro do mínimo). " +
            "O perfil de entrada é o Vk(z) da NBR 6123 pela categoria de rugosidade, com z0 equivalente. O Cp de cada pano é a " +
            "média da pressão nas últimas 40% das iterações sobre ½·Vk(h)², com o desvio padrão (σ) nessas iterações.",
            // Margem medida no túnel do Reação contra ensaios abertos (docs/benchmarks.md, 25 e 26/12/2026).
            "O Cp do túnel não é exato. Contra ensaios em túnel de vento real, a diferença média por face foi de 0,16 (prédios em " +
            "planta H, Carvalho et al. 2023, CC BY, malha grossa). O barlavento bateu, mas a sotavento e na cobertura de prédio baixo " +
            "o túnel deu até 0,26 a mais de sucção, e nas faces laterais e cantos reentrantes até 0,27 a menos. No centro da face de " +
            "barlavento do cubo de Silsoe (Gough et al. 2019) deu +1,00 contra 0,85. Por isso o Cp é mostrado ao lado do Ce da norma " +
            "no mesmo pano. A NBR 6123:2023 não fixa um limite mínimo para coeficientes de " +
            "estudos especiais em relação às suas tabelas. Ela os aceita para formas que não cobre, desde que reproduzam as " +
            "características do vento natural (Seção 1, Nota 4).",
        };
        var tables = new List<MemorialTable>
        {
            new("Rodadas do túnel virtual", ["Direção", "OpenFOAM", "Malha de fundo", "Refino na superfície", "Vk(h)", "Cp estável"],
                runs.Select(t => (IReadOnlyList<string>)[
                    N(t.Direction, "0") + "°", t.Version,
                    $"{t.Mesh.Nx} × {t.Mesh.Ny} × {t.Mesh.Nz} células de {N(t.Mesh.CellSize)} m", $"nível {t.Mesh.SurfaceLevel}",
                    N(t.ReferenceSpeed, "0.#") + " m/s", t.Stable ? "sim" : "não"]).ToList()),
        };
        var ce = NormCe(model, runs.Select(t => t.Direction).ToList());
        var rows = new List<IReadOnlyList<string>>();
        var failing = new HashSet<int>();
        var anyFree = false;
        var applied = TunnelCases(model);
        var opposite = OppositeCases(model);
        foreach (var t in runs)
        {
            var free = FreeTunnelPanels(t);
            anyFree |= free.Count > 0;
            foreach (var p in t.Panels.OrderBy(p => p.Panel))
            {
                var norm = ce?.GetValueOrDefault((t.Direction, p.Panel));
                var cp = free.Contains(p.Panel) ? TableSignCp(model, t, p.Panel, p.Cp) : p.Cp;
                // Pressão do túnel menor que a da norma (sucção menor em módulo ou sinal oposto): fica destacada.
                if (norm is { } e && (Math.Sign(cp) != Math.Sign(e) || Math.Abs(cp) < Math.Abs(e) - 0.1))
                    failing.Add(rows.Count);
                IReadOnlyList<string> row = [N(t.Direction, "0") + "°", p.Panel.ToString(PtBr) + (free.Contains(p.Panel) ? " (solto)" : ""), N(cp, "+0.00;−0.00"), N(p.StandardDeviation, "0.00"),
                    norm is { } v ? N(v, "+0.00;−0.00") : "—"];
                var origin = Adopted(applied, t.Direction, p.Panel);
                if (opposite.Any(o => Math.Abs(o.Direction - t.Direction) < 1e-6 && o.Panels.Contains(p.Panel)))
                    origin += "; NBR 6123 no caso alternativo";
                rows.Add(applied.Count > 0 ? [.. row, origin] : row);
            }
        }

        string[] header = ["Direção", "Pano", "Cp (OpenFOAM)", "σ", "Ce (norma)"];
        tables.Add(new MemorialTable("Cp por pano e Ce da NBR 6123", applied.Count > 0 ? [.. header, "Carga aplicada"] : header, rows) { Failing = failing });
        if (applied.Any(c => c.Table.Count > 0))
            paragraphs.Add("Nos casos de vento gerados, os panos marcados com NBR 6123 na coluna \"Carga aplicada\" receberam o Ce da tabela, " +
                           "porque ele dá carga maior que o Cp do túnel naquele Cpi (|Ce − Cpi| > |Cp − Cpi|). O túnel, por ser RANS " +
                           "permanente, dá menos sucção que a norma depois das quinas e a sotavento.");
        if (opposite.Count > 0)
            paragraphs.Add("Onde o túnel dá carga maior e de sinal contrário ao da tabela, o caso principal fica com o túnel e um caso " +
                           "alternativo da mesma direção e Cpi, terminado em \"(OpenFOAM, tabela)\", leva o Ce da tabela nesses panos " +
                           "(\"NBR 6123 no caso alternativo\" na coluna \"Carga aplicada\").");
        if (failing.Count > 0)
            paragraphs.Add("Em destaque, os panos em que o túnel dá carga menor que a da norma (sinal oposto ou módulo menor por mais de 0,1). " +
                           "Para esses panos, confira qual valor adotar.");
        if (anyFree)
            paragraphs.Add("Pano solto (ar dos dois lados: platibanda, marquise ou parede de edificação aberta) traz o Cp líquido, fora menos dentro, " +
                           "no sentido da tabela: positivo empurra para dentro da edificação.");
        if (ce is null)
            paragraphs.Add("Sem Ce da norma para comparar: faltam os dados de vento do projeto ou o gerador não trata esta geometria.");
        var messages = runs.SelectMany(t => (t.Messages ?? []).Select(m => $"{N(t.Direction, "0")}°: {m}")).ToList();
        if (messages.Count > 0)
            paragraphs.Add("Mensagens das rodadas: " + string.Join(" ", messages));
        return new MemorialChapter("Túnel virtual (OpenFOAM)", paragraphs, tables);
    }

    // Ce = −L(0)/(L(1) − L(0)) pelos carregamentos do gerador com Cpi 0 e 1: não depende do q do pano.
    private static Dictionary<(double Direction, int Panel), double>? NormCe(StructuralModel model, IReadOnlyList<double> directions)
    {
        if (model.Wind is not { } w || w.Validate().Count > 0)
            return null;
        var code = w.Edition switch { "NBR6123:2023" => Nbr6123.Edition2023, "NBR6123:1988" => Nbr6123.Edition1988, _ => null };
        if (code is null)
            return null;
        try
        {
            var g = Codes.Wind.WindCaseGenerator.Generate(model, code, w.V0, w.S1, Enum.Parse<TerrainCategory>(w.Category),
                w.BuildingClass is null ? null : Enum.Parse<BuildingClass>(w.BuildingClass), w.S3Group, [0.0, 1.0], directions, w.Panels);
            var result = new Dictionary<(double, int), double>();
            foreach (var d in directions)
            {
                var at = g.Cases.Where(c => c.Case.WindOrigin!.Direction == d).ToList();
                var zero = at.First(c => c.Case.WindOrigin!.Cpi == 0).Case.PanelLoads.ToDictionary(l => l.Panel, l => l.Value);
                foreach (var l in at.First(c => c.Case.WindOrigin!.Cpi == 1).Case.PanelLoads) // o da norma vem antes do "canto"
                    if (zero.TryGetValue(l.Panel, out var l0) && Math.Abs(l.Value - l0) > 1e-12)
                        result[(d, l.Panel)] = -l0 / (l.Value - l0);
            }

            return result;
        }
        catch (Exception e) when (e is InvalidOperationException or ArgumentException)
        {
            return null;
        }
    }

    /// <summary>
    /// Sismo: os casos de forças horizontais equivalentes (casos de carga, que entram nas combinações) e os espectrais
    /// (NBR 15421), com os parâmetros gravados no espectro. O texto antigo falava só em análise espectral, e o prédio de teste
    /// combinava só as forças equivalentes.
    /// </summary>
    private static MemorialChapter? Seismic(StructuralModel model)
    {
        var equivalent = model.LoadCases.Where(c => c.Nature == LoadNature.Seismic).ToList();
        if (model.SeismicCases.Count == 0 && equivalent.Count == 0)
            return null;
        var tables = new List<MemorialTable>();
        var text = new List<string>();
        if (equivalent.Count > 0)
        {
            text.Add("Forças horizontais equivalentes (seção 9) lançadas como casos de carga de natureza sísmica: são elas que entram nas combinações excepcionais.");
            tables.Add(new MemorialTable("Casos de forças horizontais equivalentes", ["Caso", "Descrição"],
                equivalent.Select(c => (IReadOnlyList<string>)[c.Name, string.IsNullOrEmpty(c.Description) ? "—" : c.Description]).ToList()));
        }

        if (model.SeismicCases.Count > 0)
        {
            text.Add(equivalent.Count > 0
                ? "Análise espectral calculada à parte com os casos abaixo (modos e combinação das direções pelo motor de análise); os resultados espectrais servem de conferência e não entram nas combinações geradas."
                : "Análise espectral com os casos abaixo; os modos e as combinações das direções são do motor de análise.");
            var rows = model.SeismicCases.Select(c =>
            {
                var parameters = c.Spectrum is ISpectrumParameters { Parameters: { Count: > 0 } p }
                    ? string.Join("; ", p.OrderBy(kv => kv.Key, StringComparer.Ordinal).Select(kv =>
                        $"{kv.Key} = {(double.TryParse(kv.Value, NumberStyles.Float, CultureInfo.InvariantCulture, out var v) ? N(v, "0.###") : kv.Value)}"))
                    : "—";
                return (IReadOnlyList<string>)[c.Name, $"X {N(c.FactorX)}; Y {N(c.FactorY)}; Z {N(c.FactorZ)}",
                    c.Directions == DirectionCombination.Srss ? "raiz da soma dos quadrados" : "regra dos 100/30", N(c.Damping * 100, "0.#") + " %", parameters];
            }).ToList();
            tables.Add(new MemorialTable("Casos espectrais", ["Caso", "Fatores por direção", "Combinação das direções", "Amortecimento", "Parâmetros do espectro"], rows));
        }

        return new MemorialChapter("Sismo", text, tables)
        {
            Norms = [new NormReference("ABNT NBR 15421", "2006")],
        };
    }

    private static string DeflectionText(SlabServiceRow r) => (r.SlabDeflection is { } own ? $"laje {N(own * 1000, "0.0")} / {N(r.SlabLimit!.Value * 1000, "0.0")}; com as vigas " : "") + $"{N(r.Deflection * 1000, "0.0")} / {N(r.DeflectionLimit * 1000, "0.0")}"
        + (r.Camber > 0 ? $"; contraflecha {N(r.Camber * 1000, "0.#")}" : "")
        + (r.EarlyCracking is { } early ? $"; até {N(early * 1000, "0.0")} se fissurar com 2/3 de Mr" : "")
        + (r.WallDeflection is { } wall ? $"; depois da parede {N(wall * 1000, "0.0")} / {N(r.WallLimit!.Value * 1000, "0.0")}" : "");

    /// <summary>Lajes maciças, nervuradas e punção (as mesmas contas da tela do concreto, <see cref="SlabChecks"/>).</summary>
    private static MemorialChapter? Slabs(StructuralModel model, ResultSet set)
    {
        var flexure = SlabChecks.Flexure(model, set);
        var ribbed = SlabChecks.Ribbed(model, set);
        var all = SlabChecks.PunchingChecks(model, set);
        var punching = all.Where(r => !r.Minor).ToList();
        var service = flexure.Count == 0 ? [] : SlabChecks.Serviceability(model, set);
        var prestressed = SlabChecks.Prestressed(model, set);
        var walls = SlabChecks.Walls(model, set);
        if (flexure.Count == 0 && ribbed.Count == 0 && punching.Count == 0 && prestressed.Count == 0 && walls.Count == 0)
            return null;
        static string Cm2(double m2) => N(m2 * 1e4, "0.00");
        var tables = new List<MemorialTable>();
        if (flexure.Count > 0)
        {
            tables.Add(new MemorialTable("Lajes maciças e pré-lajes: armadura de flexão (Wood e Armer, direções locais da malha)",
                ["Laje", "h (cm)", "Md inf. x / y (kN·m/m)", "Md sup. x / y (kN·m/m)", "As inf. x / y (cm²/m)", "As sup. x / y (cm²/m)", "As,mín inf. / sup. (cm²/m)", "Situação"],
                flexure.Select(r => (IReadOnlyList<string>)[Slab(r.Plate, r.Name), N(r.Thickness * 100, "0.#"),
                    $"{N(r.MdBottomX)} / {N(r.MdBottomY)}", $"{N(-r.MdTopX)} / {N(-r.MdTopY)}",
                    $"{Cm2(r.AsBottomX)} / {Cm2(r.AsBottomY)}", $"{Cm2(r.AsTopX)} / {Cm2(r.AsTopY)}", $"{Cm2(r.AsMinBottom)} / {Cm2(r.AsMinTop)}",
                    r.Error ?? (r.MeshOk ? (r.Pending.Count > 0 ? "atende com pendência: " + string.Join(" ", r.Pending.Select(x => x.Message)) : "atende") + (r.RoofOnly ? " só como cobertura: piso pede 8 cm (13.2.4.1)" : "") : !r.ThicknessOk ? $"NÃO ATENDE: espessura mínima de {N(r.MinimumThickness * 100, "0.#")} cm (13.2.4.1)" : r.NeedsCompressionSteel ? "NÃO ATENDE: pede armadura de compressão (14.6.4.3)"
                        : r.NoBars ? "NÃO ATENDE: nenhuma bitola até h/8 cobre a armadura (20.1)"
                        : r.ShearUtilization > 1 + 1e-9 ? $"NÃO ATENDE: cortante sem estribos ({N(r.ShearUtilization, "0.00")} em {r.ShearCombination}, 19.4.1)"
                        : r.InterfaceUtilization > 1 + 1e-9 ? $"NÃO ATENDE: contato da pré-laje com a capa ({N(r.InterfaceUtilization, "0.00")} em {r.InterfaceCombination}, NBR 9062:2017, 6.3.3)" : $"NÃO ATENDE: malha gravada ({N(r.MeshUtilization, "0.00")})")
                        + (r.GammaN > 1 ? $"; esforços com γn = {N(r.GammaN, "0.00")} de laje em balanço (Tabela 13.2)" : "")]).ToList())
            {
                Failing = flexure.Select((r, i) => (r, i)).Where(t => !t.r.MeshOk).Select(t => t.i).ToHashSet(),
                Pending = flexure.Select((r, i) => (r, i)).Where(t => t.r.Pending.Count > 0).Select(t => t.i).ToHashSet(),
            });
        }

        if (flexure.Where(r => r.Ok && r.InterfaceUtilization > 0).ToList() is { Count: > 0 } planks)
        {
            tables.Add(new MemorialTable("Pré-lajes: cisalhamento no contato com a capa (NBR 9062:2017, 6.3.3 e 6.3.4; face de cima da placa com rugosidade de 0,5 cm em 3 cm, sem costura)",
                ["Laje", "Placa / capa (cm)", "τSd/τRd", "Combinação", "Situação"],
                planks.Select(r => (r, plate: model.Plates.First(p => p.Id == r.Plate))).Select(x => (IReadOnlyList<string>)[Slab(x.r.Plate, x.r.Name),
                    $"{N(x.plate.PlankThickness * 100, "0.#")} / {N((x.plate.Thickness - x.plate.PlankThickness) * 100, "0.#")}", N(x.r.InterfaceUtilization, "0.00"), x.r.InterfaceCombination,
                    x.r.InterfaceUtilization <= 1 + 1e-9 ? "atende" : "NÃO ATENDE"]).ToList())
            {
                Failing = planks.Select((r, i) => (r, i)).Where(t => t.r.InterfaceUtilization > 1 + 1e-9).Select(t => t.i).ToHashSet(),
            });
        }

        if (service.Count > 0)
        {
            tables.Add(new MemorialTable("Lajes maciças: flecha (17.3.2.1, Tabela 13.3) e abertura de fissuras (17.3.3.2, Tabela 13.4)",
                ["Laje", "ℓx (m)", "Flecha elástica (mm)", "Fissuração", "Fluência", "Flecha total / limite (mm)", "Ma quase perm. / freq. com a tração no plano (kN·m/m)", "φ (mm)", "wk / limite (mm)", "Situação"],
                service.Select(r => (IReadOnlyList<string>)(r.Error is { } e
                    ? [Slab(r.Plate, r.Name), "", "", "", "", "", "", "", "", e]
                    : [Slab(r.Plate, r.Name), N(r.Lx), N(r.ElasticDeflection * 1000, "0.0"), N(r.StiffnessFactor),
                        N(r.CreepFactor), DeflectionText(r),
                        $"{N(r.MaQuasiPermanent)} / {N(r.MaFrequent)}", N(r.Diameter * 1000, "0.#"),
                        $"{N(r.Wk * 1000, "0.00")} / {N(r.WkLimit * 1000, "0.0")}", r.Ok ? "atende" : "NÃO ATENDE"])).ToList())
            {
                // Sem combinação de serviço a laje não foi verificada: laranja, como na aba Status (nota), e não "não atende".
                Failing = service.Select((r, i) => (r, i)).Where(t => t.r.Error is null && !t.r.Ok).Select(t => t.i).ToHashSet(),
                Pending = service.Select((r, i) => (r, i)).Where(t => t.r.Error is not null).Select(t => t.i).ToHashSet(),
            });
        }

        if (walls.Count > 0)
        {
            tables.Add(new MemorialTable("Paredes: armadura por face, com flexão, tração no plano, compressão com 2ª ordem, fissura e flecha (17.2, 15.8.3.3.2, 17.3.3.2, 17.3.2.1). A face leva o nome do lado para onde olha",
                ["Parede", "h (cm)", "Faces", "Md vertical (kN·m/m)", "Md horizontal (kN·m/m)", "Compressão / tração (kN/m)", "λ", "As vertical (cm²/m)", "As horizontal (cm²/m)", "Barras sugeridas (mm, cm)", "wk / limite (mm)", "Flecha / limite (mm)", "Cortante", "Situação"],
                walls.Select(r => (IReadOnlyList<string>)(r.Error is { } e
                    ? [string.IsNullOrEmpty(r.Name) ? $"Parede {r.Plate}" : r.Name, N(r.Thickness * 100, "0.#"), "", "", "", "", "", "", "", "", "", "", "", e]
                    : [string.IsNullOrEmpty(r.Name) ? $"Parede {r.Plate}" : r.Name, N(r.Thickness * 100, "0.#"), $"{r.Front} / {r.Back}",
                        $"{N(r.Md.VerticalFront)} / {N(r.Md.VerticalBack)}", $"{N(r.Md.HorizontalFront)} / {N(r.Md.HorizontalBack)}",
                        $"{N(r.Compression)} / {N(r.Tension)}", N(r.Lambda, "0"), $"{Cm2(r.VerticalFront)} / {Cm2(r.VerticalBack)}",
                        $"{Cm2(r.HorizontalFront)} / {Cm2(r.HorizontalBack)}", r.BarText, $"{N(r.Wk * 1000, "0.00")} / {N(r.WkLimit * 1000, "0.0")}", $"{N(r.Deflection * 1000, "0.0")} / {N(r.DeflectionLimit * 1000, "0.0")}",
                        N(r.ShearUtilization, "0.00"), (r.Issue ?? "atende") + (r.GammaN > 1 ? $"; compressão com γn = {N(r.GammaN, "0.00")} (13.2.3)" : "")])).ToList())
            {
                // A mesma regra da aba Status: erro que começa por "Não atende" reprova; outro erro (sem dados) fica pendente.
                Failing = walls.Select((r, i) => (r, i)).Where(t => !t.r.Ok && (t.r.Error is null || t.r.Error.StartsWith("Não atende", StringComparison.Ordinal))).Select(t => t.i).ToHashSet(),
                Pending = walls.Select((r, i) => (r, i)).Where(t => t.r.Error is { } e && !e.StartsWith("Não atende", StringComparison.Ordinal)).Select(t => t.i).ToHashSet(),
            });
            var marks = SlabChecks.WallLayers(walls).SelectMany(w => ConcreteMemberDesigner.WallSchedule(model, model.Plates.First(p => p.Id == w.Key), w.Value.Layers, w.Value.Cover, w.Value.Tied).Select(b => (Wall: w.Key, Bar: b))).ToList();
            if (marks.Count > 0)
                tables.Add(new MemorialTable("Paredes: lista de ferros. N1 e N2 são as verticais da primeira e da segunda face, N3 e N4 as horizontais, N5 e N6 as esperas do pé, N7 o reforço das aberturas, N8 os grampos entre as faces da parede comprimida (18.2.4)",
                    ["Parede", "Posição", "φ (mm)", "Quantidade", "Comprimento (m)", "Massa (kg)"],
                    marks.Select(m => (IReadOnlyList<string>)[walls.First(w => w.Plate == m.Wall) is { Name: { Length: > 0 } name } ? name : $"Parede {m.Wall}", m.Bar.Mark, N(m.Bar.Diameter * 1000, "0.#"), N(m.Bar.Quantity, "0"), N(m.Bar.Length), N(m.Bar.Mass, "0.0")]).ToList()));
        }

        if (SlabChecks.Vibration(model, service, ribbed, set) is { Count: > 0 } floor)
        {
            tables.Add(new MemorialTable("Vibração dos pisos: frequência natural da laje com as vigas, com a massa da combinação frequente (23.3, Tabela 23.1)",
                ["Laje", "Frequência (Hz)", "1,2·fcrit (Hz)", "Situação"],
                floor.Select(r => (IReadOnlyList<string>)[Slab(r.Plate, r.Name), r.Error is null ? $"{(r.AtLeast ? "> " : "")}{N(r.Frequency, "0.0")}" : "", N(r.Limit, "0.0"),
                    r.Error ?? (r.Ok ? "atende" : "NÃO ATENDE")]).ToList())
            {
                Failing = floor.Select((r, i) => (r, i)).Where(t => t.r.Error is null && !t.r.Ok).Select(t => t.i).ToHashSet(),
                Pending = floor.Select((r, i) => (r, i)).Where(t => t.r.Error is not null).Select(t => t.i).ToHashSet(),
            });
        }

        if (SlabChecks.RaftSoil(model, set) is { Count: > 0 } rafts)
        {
            Plate Raft(RaftSoilRow r) => model.Plates.First(p => p.Id == r.Plate);
            tables.Add(new MemorialTable("Radier: tensão no solo nas combinações de serviço, com base de Winkler que só empurra, e área comprimida de pelo menos 2/3 da base (ABNT NBR 6122:2019, 7.6.2)"
                + (rafts.Any(r => SlabChecks.SoilModulusOrigin(Raft(r)).Contains("tabela", StringComparison.Ordinal)) ? $"; k pela {SoilSubgrade.ModulusSource}" : "")
                + (rafts.Any(r => SlabChecks.SoilFromBorings(model.Foundations, Raft(r)) is { } b && Math.Abs(b.Allowable - (Raft(r).SoilPressure ?? 0)) < 0.5) ? $"; σadm pela sondagem, {SoilSubgrade.SptSource}" : ""),
                ["Laje", "k (kN/m³)", "Origem de k", "Combinação", "σmáx (kN/m²)", "σadm (kN/m²)", "Ponto x; y (m)", "Recalque (mm)", "Área comprimida", "Situação"],
                rafts.Select(r => (IReadOnlyList<string>)[Slab(r.Plate, r.Name), N(Raft(r).FoundationModulus!.Value, "0.#"), SlabChecks.SoilModulusOrigin(Raft(r)), r.Combination,
                    N(r.Pressure, "0.0"), r.Limit > 0 ? N(r.Limit, "0.0") : "—", $"{N(r.X)}; {N(r.Y)}", N(r.Settlement * 1000, "0.0"), $"{N(r.Contact * 100, "0")} %",
                    r.Error ?? (r.Ok ? "atende" : "NÃO ATENDE")]).ToList())
            {
                Failing = rafts.Select((r, i) => (r, i)).Where(t => t.r.Error is null && !t.r.Ok).Select(t => t.i).ToHashSet(),
                Pending = rafts.Select((r, i) => (r, i)).Where(t => t.r.Error is not null).Select(t => t.i).ToHashSet(),
            });
        }

        if (SlabChecks.Fire(model, flexure, ribbed).WithWalls(walls) is { Count: > 0 } fire)
        {
            tables.Add(new MemorialTable($"{(walls.Any(w => w.Fire is not null) ? "Lajes e paredes" : "Lajes")} em situação de incêndio: método tabular (ABNT NBR 15200:2024, 8.2.3{(walls.Any(w => w.Fire is not null) ? " e 8.2.4" : "")}), TRRF de {fire[0].Minutes} min",
                [walls.Any(w => w.Fire is not null) ? "Elemento" : "Laje", "Tabela", "h ou capa / mínimo (mm)", "Nervura / mínimo (mm)", "c1 / mínimo (mm)", "Situação"],
                fire.Select(r => (IReadOnlyList<string>)(r.Error is { } e ? [Slab(r.Plate, r.Name), "", "", "", "", e]
                    : [Slab(r.Plate, r.Name), r.Kind, $"{N(r.Height * 1000, "0")} / {N(r.HeightNeeded * 1000, "0")}",
                        r.RibWidth is { } bw ? $"{N(bw * 1000, "0")} / {N(r.RibWidthNeeded!.Value * 1000, "0")}" : "—",
                        $"{N(r.C1 * 1000, "0.#")} / {N(r.C1Needed * 1000, "0.#")}", r.Ok ? "atende" : "NÃO ATENDE"])).ToList())
            {
                Failing = fire.Select((r, i) => (r, i)).Where(t => t.r.Error is null && !t.r.Ok).Select(t => t.i).ToHashSet(),
                Pending = fire.Select((r, i) => (r, i)).Where(t => t.r.Error is not null).Select(t => t.i).ToHashSet(),
            });
        }

        if (prestressed.Count > 0)
        {
            static string Mpa(double kn) => N(kn / 1000, "0.00");
            tables.Add(new MemorialTable("Lajes protendidas: tensões nas faces no ato e em serviço (17.2.4.3.2 e 17.2.4.4), tração positiva",
                ["Laje", "Situação", "Combinação", "Ponto (x; y, direção)", "σ topo / base (MPa)", "Limite compressão / tração (MPa)", "Item", "Aproveitamento", "Situação"],
                prestressed.Select(r => (IReadOnlyList<string>)[Slab(r.Plate, r.Name), r.Check.Situation, r.Combination, $"{N(r.X)}; {N(r.Y)}, {r.Direction}",
                    $"{Mpa(r.Check.Top)} / {Mpa(r.Check.Bottom)}", $"{Mpa(r.Check.CompressionLimit)} / {Mpa(r.Check.TensionLimit)}", r.Check.Item,
                    N(r.Check.Utilization, "0.00"), r.Ok ? "atende" : "NÃO ATENDE"]).ToList())
            {
                Failing = prestressed.Select((r, i) => (r, i)).Where(t => !t.r.Ok).Select(t => t.i).ToHashSet(),
            });
        }

        var ribbedService = ribbed.Where(r => r.Service is not null).Select(r => r.Service!).ToList();
        if (ribbedService.Count > 0)
        {
            tables.Add(new MemorialTable("Lajes nervuradas, treliçadas e de vigota: flecha (17.3.2.1, Tabela 13.3) e fissuras (17.3.3.2) da nervura como viga T",
                ["Laje", "ℓx (m)", "Flecha elástica (mm)", "Fissuração", "Fluência", "Flecha total / limite (mm)", "Ma quase perm. / freq. com a tração no plano (kN·m por nervura; na região maciça, kN·m/m)", "φ (mm)", "wk / limite (mm)", "Situação"],
                ribbedService.Select(r => (IReadOnlyList<string>)(r.Error is { } e
                    ? [Slab(r.Plate, r.Name), "", "", "", "", "", "", "", "", e]
                    : [Slab(r.Plate, r.Name), N(r.Lx), N(r.ElasticDeflection * 1000, "0.0"), N(r.StiffnessFactor),
                        N(r.CreepFactor), DeflectionText(r),
                        RibbedMoments(r), N(r.Diameter * 1000, "0.#"),
                        $"{N(r.Wk * 1000, "0.00")} / {N(r.WkLimit * 1000, "0.0")}", r.Ok ? "atende" : "NÃO ATENDE"])).ToList())
            {
                Failing = ribbedService.Select((r, i) => (r, i)).Where(t => t.r.Error is null && !t.r.Ok).Select(t => t.i).ToHashSet(),
            });
        }

        if (ribbed.Count > 0)
        {
            // Nervurada em duas direções: x / y, com x na direção das nervuras da laje.
            static string Ways(RibbedSlabRow r, Func<RibSteel, string> of, string single) => r.Ways is var (x, y) ? $"{of(x)} / {of(y)}" : single;
            tables.Add(new MemorialTable("Lajes nervuradas, treliçadas e de vigota: nervura mais solicitada como viga T (nas duas direções, x / y)",
                ["Laje", "Nervuras", "Md+ (kN·m)", "As+ (cm²)", "Md− (kN·m)", "As− (cm²)", "Vd (kN)", "Cortante", "Mesa: Md (kN·m/m); As (cm²/m)", "Situação"],
                ribbed.Select(r => (IReadOnlyList<string>)[Slab(r.Plate, r.Name), r.Ribs == 0 ? "casca equivalente" : r.Ribs.ToString(PtBr),
                    Ways(r, w => N(w.MdPositive), N(r.MdPositive)), Ways(r, w => Cm2(w.AsPositive), Cm2(r.AsPositive)), Ways(r, w => N(w.MdNegative), N(r.MdNegative)),
                    Ways(r, w => Cm2(w.AsNegative), Cm2(r.AsNegative)), Ways(r, w => N(w.Vd), N(r.Vd)), N(r.ShearUtilization, "0.00") + (r.AswPerS is { } asw ? $"; Asw/s {Cm2(asw)} cm²/m" : ""),
                    r.Flange is { } mesa ? $"{N(mesa.Md)}; {Cm2(mesa.As)}{(mesa.Point > 0 ? $"; força de {N(mesa.Point)} kN em 5 × 5 cm, punção {N(mesa.Punching, "0.00")}" : "")}" : "",
                    r.Error ?? (!r.GeometryOk ? "geometria fora de 13.2.4.2" : !r.Ok ? "NÃO ATENDE"
                        : r.Pending.Count > 0 ? "atende com pendência: " + string.Join(" ", r.Pending.Select(x => x.Message)) : "atende")]).ToList())
            {
                Failing = ribbed.Select((r, i) => (r, i)).Where(t => !t.r.Ok).Select(t => t.i).ToHashSet(),
                Pending = ribbed.Select((r, i) => (r, i)).Where(t => t.r.Ok && t.r.Error is null && t.r.GeometryOk && t.r.Pending.Count > 0).Select(t => t.i).ToHashSet(),
            });
        }

        var shoring = model.Plates.Where(p => p.System is { Type: SlabType.PrecastPlank } || p.System is { Type: SlabType.Lattice } && ribbed.Any(r => r.Plate == p.Id))
            .OrderBy(p => p.Id).Select(p => (Plate: p, Plan: LatticeShoring.Of(p))).ToList();
        if (shoring.Count > 0)
        {
            tables.Add(new MemorialTable("Lajes treliçadas e pré-lajes: escoramento na concretagem (sobrecarga de obra de "
                    + $"{N(LatticeShoring.ConstructionLoad, "0.0")} kN/m² na vigota ou na placa; carga na linha de escoras com 2,0 kN/m² e total de ao menos 4,0 kN/m², NBR 15696). Vale também o limite do fabricante da treliça, se for menor",
                ["Laje", "Vão (m)", "Peso da laje fresca (kN/m²)", "Linhas de escoras", "Distância entre linhas (m)", "O que limita", "Aproveitamento", "Flecha entre linhas (mm)", "Carga por linha (kN/m)"],
                shoring.Select(x => (IReadOnlyList<string>)(x.Plan is { } e
                    ? [Slab(x.Plate.Id, SlabChecks.NameOf(model, x.Plate)), N(e.Span), N(e.Weight), e.Lines == 0 ? "dispensa" : e.Lines.ToString(PtBr), e.Lines == 0 ? "" : N(e.Spacing), e.Governing, N(e.Utilization, "0.00"),
                        N(e.Deflection * 1000, "0.0"), e.Lines == 0 ? "" : N(e.LineLoad, "0.0")]
                    : [Slab(x.Plate.Id, SlabChecks.NameOf(model, x.Plate)), "", "", "não calculado: a treliça não está no catálogo ou falta medida da laje", "", "", "", "", ""])).ToList()));
        }

        if (punching.Count > 0)
        {
            // A laje pelo nome, como na aba Lajes (antes ia o número interno da placa).
            string PlateName(int id) => Slab(id, model.Plates.FirstOrDefault(p => p.Id == id) is { } p ? SlabChecks.NameOf(model, p) : null);
            static string Position(PunchingRow r) => (r.Position switch
            {
                PunchingPosition.Edge => "borda",
                PunchingPosition.Corner => "canto",
                _ => "interno",
            }) + (r.Case switch
            {
                PunchingCase.Capital => ", com capitel",
                PunchingCase.Openings => ", com aberturas",
                PunchingCase.Band => ", sob viga-faixa",
                PunchingCase.BandTied => ", sob viga-faixa, com os estribos dela (τRd3)",
                PunchingCase.Framed => ", entre as vigas",
                _ => "",
            });
            tables.Add(new MemorialTable("Punção das lajes nos pilares",
                ["Pilar", "Laje", "Posição", "Combinação", "FSd (kN)", "τSd / τRd2 em C (MPa)", "τSd / τRd1 em C' (MPa)", "Asw por contorno (cm²)", "Conectores", "Situação"],
                punching.Select(r => (IReadOnlyList<string>)(r.Error is { } e ? [r.Column.ToString(PtBr), PlateName(r.Plate), "", "", "", "", "", "", "", e] :
                    [r.Column.ToString(PtBr), PlateName(r.Plate), Position(r), r.Combination, N(r.Fsd, "0.#") + (r.PileRelief > 0 ? $" − {N(r.PileRelief, "0.#")} (estacas)" : "") + (r.SoilRelief > 0 ? $" − {N(r.SoilRelief, "0.#")} (solo)" : ""),
                    $"{N(r.Result.TauSdC / 1000, "0.00")} / {N(r.Result.TauRd2 / 1000, "0.00")}",
                    $"{N(r.Result.TauSdC1 / 1000, "0.00")} / {N(r.Result.TauRd1 / 1000, "0.00")}",
                    r.Result.NeedsReinforcement ? Cm2(r.Result.AswRequired) : "—",
                    r.StudText,
                    !r.Ok ? "NÃO ATENDE" : r.Result.NeedsReinforcement ? "armar punção" : "atende"])).ToList())
            {
                Failing = punching.Select((r, i) => (r, i)).Where(t => !t.r.Ok).Select(t => t.i).ToHashSet(),
            });
            if (punching.Where(r => r.Studs is not null).ToList() is { Count: > 0 } studs)
                tables.Add(new MemorialTable("Lista de ferros dos conectores de punção (só as hastes, sem as cabeças)",
                    ["Pilar", "Laje", "Posição", "φ (mm)", "Quant.", "Compr. unit. (m)", "Massa (kg)"],
                    studs.Select(r => (IReadOnlyList<string>)[r.Column.ToString(PtBr), r.Plate.ToString(PtBr), r.Studs!.Mark, N(r.Studs.Diameter * 1000, "0.#"),
                        r.Studs.Quantity.ToString(PtBr), N(r.Studs.Length, "0.000"), N(r.Studs.Mass, "0.0")]).ToList()));
        }

        return new MemorialChapter("Lajes e punção",
            ["Lajes de concreto pela NBR 6118:2023: maciças pelos esforços das cascas da malha, nervuradas pela nervura em T e punção nos pilares que apoiam a laje direto.",
                .. all.Any(r => r.Case == PunchingCase.Framed) ? (string[])["Punção em pilar com vigas mais estreitas que a viga-faixa: cortante das cascas a 2d da face, só na laje entre as vigas (critério do programa, com a distribuição de 19.5.2.2)."
                    + (all.Count - punching.Count is > 0 and var minor ? $" Em {minor} encontro(s) de laje e pilar ela fica abaixo de metade da resistência, sem linha na tabela." : "")] : [],
                .. model.Plates.Where(p => p.Kind == PlateKind.Slab && p.TwistFactor < 1).GroupBy(p => p.TwistFactor).OrderBy(g => g.Key)
                    .Select(g => $"Rigidez à torção reduzida no cálculo, fator {N(g.Key)}: {string.Join(", ", g.Select(p => Slab(p.Id, SlabChecks.NameOf(model, p))))}."),
                .. model.Plates.Where(p => p.Hinged).ToList() is { Count: > 0 } hinged
                    ? (string[])[$"Apoiadas nas vigas e paredes sem continuidade no cálculo (a borda gira livre; a armadura negativa ali é a mínima): {string.Join(", ", hinged.Select(p => Slab(p.Id, SlabChecks.NameOf(model, p))))}."] : []],
            tables)
        {
            Norms = [new NormReference("ABNT NBR 6118", "2023", "19.3.3.2"), new NormReference("ABNT NBR 6118", "2023", "19.5"),
                new NormReference("ABNT NBR 6118", "2023", "13.2.4.2")],
        };
    }
}
