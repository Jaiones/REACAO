using System.Globalization;
using System.Text;
using Reacao.Codes.Design;
using Reacao.Codes.Trail;
using Reacao.Core.Model;

namespace Reacao.Codes.Memorial;

/// <summary>Nível do documento do cálculo (ADR 0019, item 3).</summary>
public enum ApostilaLevel
{
    /// <summary>Para cliente e prefeitura: dados, critérios e quadro de aproveitamentos.</summary>
    Summary,

    /// <summary>Para o revisor: mais ações e combinações e, por extenso, a verificação que governa cada elemento.</summary>
    Technical,

    /// <summary>Para quem estuda: tudo, com todas as verificações por extenso e os comentários didáticos.</summary>
    Tutorial,
}

/// <summary>
/// Elemento verificado no documento (barra de aço, viga ou pilar de concreto, ligação…): nome, norma e as verificações
/// já feitas, cada uma com a combinação e a seção que governam e a trilha (<see cref="MemberCheck"/>).
/// </summary>
/// <param name="Name">Nome para o leitor (por exemplo, "Barra 12").</param>
/// <param name="Code">Norma de dimensionamento; nula quando o elemento não foi verificado.</param>
/// <param name="Checks">Verificações, na ordem da norma.</param>
/// <param name="Notes">Avisos, hipóteses e motivos de recusa.</param>
public sealed record ApostilaElement(string Name, string? Code, IReadOnlyList<MemberCheck> Checks, IReadOnlyList<CriteriaIssue> Notes)
{
    /// <summary>Grupo do quadro e das verificações (por exemplo, "Barras de aço", "Ligações", "Fundações").</summary>
    public string Group { get; init; } = "Barras";

    /// <summary>Figura do elemento em SVG inline, gerada pelo programa (ligação); vai antes das verificações por extenso.</summary>
    public string? Figure { get; init; }

    /// <summary>Elementos iguais que a conta deste cobre (ligações), em texto para o leitor; nulo quando ele está sozinho.</summary>
    public string? Alike { get; init; }

    /// <summary>A conta por extenso está no elemento igual que governa o grupo (<see cref="Alike"/>): este só entra nos quadros.</summary>
    public bool Covered { get; init; }

    /// <summary>Barra do modelo a que o elemento se refere (para levar a tela até ela); nula nos outros.</summary>
    public int? Member { get; init; }

    /// <summary>Nó do modelo do elemento (ligação, fundação); nulo nos outros.</summary>
    public int? Node { get; init; }

    /// <summary>Verificação de maior aproveitamento; nula sem verificações.</summary>
    public MemberCheck? Governing => Checks.MaxBy(c => c.Utilization);

    /// <summary>Situação, com a mesma regra de <see cref="MemberCheckResult.Status"/>.</summary>
    public CheckStatus Status =>
        Checks.Count == 0 || Notes.Any(n => n.Kind == CriteriaIssueKind.Error) ? CheckStatus.NotChecked
        : Governing!.Utilization <= 1.0 ? CheckStatus.Ok
        : CheckStatus.Fails;

    /// <summary>Atende, mas parte da verificação não foi feita (<see cref="PendingChecks"/>).</summary>
    public bool Pending => Status == CheckStatus.Ok && Notes.Any(PendingChecks.IsPending);

    /// <summary>Elemento a partir do resultado do dimensionamento de uma barra.</summary>
    public static ApostilaElement From(MemberCheckResult result) => new(
        $"Barra {result.MemberId}",
        result.Code switch
        {
            SteelDesignCode.Nbr8800 => "ABNT NBR 8800",
            SteelDesignCode.Nbr14762 => "ABNT NBR 14762",
            // Concreto e madeira não têm código de aço: a norma vem das verificações (NBR 6118, NBR 7190-1).
            _ => result.Checks.FirstOrDefault()?.Reference.Code,
        },
        result.Checks,
        result.Notes)
    {
        Member = result.MemberId,
    };
}

/// <summary>Tabela pronta de um capítulo do memorial (textos já formatados por quem monta o capítulo).</summary>
/// <param name="Title">Título da tabela; vazio sem título.</param>
/// <param name="Header">Cabeçalho das colunas.</param>
/// <param name="Rows">Linhas, cada uma com uma célula por coluna.</param>
public sealed record MemorialTable(string Title, IReadOnlyList<string> Header, IReadOnlyList<IReadOnlyList<string>> Rows)
{
    /// <summary>Índices das linhas que não atendem (destacadas em vermelho).</summary>
    public IReadOnlySet<int> Failing { get; init; } = new HashSet<int>();

    /// <summary>Índices das linhas que atendem com pendência (destacadas em laranja).</summary>
    public IReadOnlySet<int> Pending { get; init; } = new HashSet<int>();
}

/// <summary>
/// Capítulo do memorial montado fora do Codes (vento, sismo, lajes e punção), com parágrafos e tabelas já calculados
/// por quem tem os dados; o documento só o põe na ordem e formata.
/// </summary>
public sealed record MemorialChapter(string Title, IReadOnlyList<string> Paragraphs, IReadOnlyList<MemorialTable> Tables)
{
    /// <summary>Itens de norma citados no capítulo, que vão para as referências.</summary>
    public IReadOnlyList<NormReference> Norms { get; init; } = [];

    /// <summary>Figuras do capítulo em SVG inline, geradas pelo programa (croqui do vento), depois dos parágrafos.</summary>
    public IReadOnlyList<string> Figures { get; init; } = [];
}

/// <summary>
/// Documento do cálculo em um dos três níveis da ADR 0019: escolhe, dos dados do memorial e das trilhas que o
/// dimensionamento já gravou, o que cada leitor vê. Nenhum número é calculado de novo aqui. <see cref="ToHtml"/> dá o
/// documento navegável (passos que abrem e fecham); a tela gera o PDF imprimindo esse HTML.
/// </summary>
/// <param name="Level">Nível.</param>
/// <param name="Data">Dados do memorial (modelo, critérios, casos e combinações; <see cref="MemorialBuilder"/>).</param>
/// <param name="Elements">Elementos verificados.</param>
public sealed partial record ApostilaDocument(ApostilaLevel Level, MemorialData Data, IReadOnlyList<ApostilaElement> Elements)
{
    private static readonly CultureInfo PtBr = CultureInfo.GetCultureInfo("pt-BR");

    /// <summary>Documento a partir do modelo e do resultado do dimensionamento das barras (nome com a seção).</summary>
    public static ApostilaDocument Build(StructuralModel model, IEnumerable<MemberCheckResult> results, ApostilaLevel level) =>
        new(level, MemorialBuilder.Build(model), results.Select(r => Named(model, r)).ToList());

    /// <summary>Elemento de uma barra com o nome "Barra 12 (W 310 x 32,7)".</summary>
    public static ApostilaElement Named(StructuralModel model, MemberCheckResult result)
    {
        var e = ApostilaElement.From(result);
        return model.Members.FirstOrDefault(m => m.Id == result.MemberId) is { } member
            ? e with { Name = $"{e.Name} ({member.Section.Name})" }
            : e;
    }

    /// <summary>Capítulos de abertura (resumo dos resultados), antes das pendências.</summary>
    public IReadOnlyList<MemorialChapter> Opening { get; init; } = [];

    /// <summary>Dados gerais da obra (capa e assinatura); em branco, a capa diz o que falta preencher.</summary>
    public ProjectInfo Project { get; init; } = ProjectInfo.Empty;

    /// <summary>No resumido: o memorial técnico completo vai depois da assinatura, como anexo (escolha do usuário).</summary>
    public bool Annex { get; init; }

    /// <summary>Linhas que uma tabela de capítulo mostra no resumido; acima disso ela fica só no memorial técnico.</summary>
    public const int SummaryTableRows = 20;

    /// <summary>Elementos de cada grupo que o quadro do resumido mostra além dos que não atendem ou têm pendência.</summary>
    public const int SummaryTopElements = 5;

    /// <summary>Capítulos de fora do Codes (vento, sismo, lajes, punção), depois das ações e antes do quadro.</summary>
    public IReadOnlyList<MemorialChapter> Chapters { get; init; } = [];

    /// <summary>
    /// O que o projeto ainda não tem verificado fora dos elementos (lajes, paredes, apoios sem fundação, nós sem ligação,
    /// avisos do cálculo); vai na abertura, em "Pendências do projeto", junto dos elementos não verificados ou com pendência.
    /// </summary>
    public IReadOnlyList<string> Outside { get; init; } = [];

    /// <summary>Linhas de "Pendências do projeto": por grupo, os elementos não verificados e os com pendência; depois <see cref="Outside"/>.</summary>
    public IReadOnlyList<string> PendingSummary() =>
    [
        .. Elements.GroupBy(e => e.Group).SelectMany(g => new[]
        {
            g.Where(e => e.Status == CheckStatus.NotChecked).Select(e => e.Name).ToList() is { Count: > 0 } n
                ? $"{g.Key}: {n.Count} não {(n.Count == 1 ? "verificado" : "verificados")} ({string.Join(", ", n)})." : null,
            g.Where(e => e.Pending).ToList() is { Count: > 0 } p ? PendingLine(g.Key, p) : null,
        }).OfType<string>(),
        .. Outside,
    ];

    // Com centenas de elementos a lista de nomes não se lê: conta por motivo (a nota de pendência) e cita os primeiros.
    private static string PendingLine(string group, IReadOnlyList<ApostilaElement> pending)
    {
        var verb = pending.Count == 1 ? "atende" : "atendem";
        var names = string.Join(", ", pending.Take(10).Select(e => e.Name)) + (pending.Count > 10 ? $" e mais {pending.Count - 10}" : string.Empty);
        var reasons = pending.SelectMany(e => e.Notes.Where(PendingChecks.IsPending).DistinctBy(n => n.Id).Select(n => (e, n)))
            .GroupBy(t => t.n.Id).OrderByDescending(r => r.Count())
            .Select(r => $"{r.Count()} × {r.First().n.Message.TrimEnd('.')}").ToList();
        return $"{group}: {pending.Count} {verb} com pendência ({names}). Por motivo: {string.Join("; ", reasons)}.";
    }

    /// <summary>
    /// Barra de exemplo da análise (ADR 0019, item 4.3), com os números do motor
    /// (<c>Reacao.Solver.MemberWalkthroughBuilder.Explain</c>); só aparece no nível apostila. Nula: sem a seção.
    /// </summary>
    public MemberWalkthrough? Analysis { get; init; }

    /// <summary>Trilha da análise explicada, quando há barra de exemplo e o nível é apostila.</summary>
    public CalcStep? AnalysisTrail => Level == ApostilaLevel.Tutorial && Analysis is { } w ? AnalysisExplanation.Trail(w) : null;

    /// <summary>Casos e combinações com a origem dos coeficientes (no resumido, só as combinações que governam).</summary>
    public bool ShowActions => true;

    /// <summary>Comentários didáticos dos passos só entram na apostila.</summary>
    public bool ShowComments => Level == ApostilaLevel.Tutorial;

    /// <summary>
    /// Verificações por extenso de um elemento: nenhuma no resumido, a que governa no técnico e todas na apostila.
    /// </summary>
    public IReadOnlyList<MemberCheck> Detailed(ApostilaElement element) => Level switch
    {
        ApostilaLevel.Summary => Array.Empty<MemberCheck>(),
        ApostilaLevel.Technical => element.Governing is { } g ? new[] { g } : Array.Empty<MemberCheck>(),
        _ => element.Checks,
    };

    /// <summary>Passos que aparecem por extenso, em profundidade.</summary>
    public IEnumerable<CalcStep> ShownSteps =>
        Elements.SelectMany(Detailed).SelectMany(c => c.Trail.All()).Concat(AnalysisTrail?.All() ?? []);

    /// <summary>Itens de norma citados no que o documento mostra, sem repetição.</summary>
    public IReadOnlyList<NormReference> Norms
    {
        get
        {
            var refs = Elements.SelectMany(e => e.Checks).Select(c => c.Reference)
                .Concat(ShownSteps.Select(s => s.Norm).OfType<NormReference>())
                .Concat(Chapters.SelectMany(c => c.Norms));
            if (ShowActions)
            {
                refs = refs
                    .Concat(Data.Combinations.Select(c => c.Rule).OfType<NormReference>())
                    .Concat(Data.Cases.SelectMany(c => c.Coefficients).Select(c => c.Source).OfType<NormReference>());
            }

            return refs.Distinct().OrderBy(r => r.ToString(), StringComparer.Ordinal).ToList();
        }
    }

    /// <summary>Bibliografia: só as obras citadas nos passos mostrados (ADR 0019, item 4.6).</summary>
    public IReadOnlyList<BibliographyEntry> Bibliography =>
        ShownSteps.SelectMany(s => s.Books).Select(b => b.Entry).OfType<BibliographyEntry>()
            .Distinct().OrderBy(e => e.Authors, StringComparer.Ordinal).ToList();

    /// <summary>Documento em HTML autossuficiente (PT-BR), com os passos em blocos que abrem e fecham.</summary>
    public string ToHtml()
    {
        var h = new StringBuilder();
        var title = Level switch
        {
            ApostilaLevel.Summary => "Memorial resumido",
            ApostilaLevel.Technical => "Memorial técnico",
            _ => "Apostila do cálculo",
        };
        h.Append("<!DOCTYPE html><html lang=\"pt-BR\"><head><meta charset=\"utf-8\"><title>").Append(E(title)).Append("</title>")
            .Append("<style>body{font-family:sans-serif;max-width:60em;margin:auto}table{border-collapse:collapse;margin:.4em 0;max-width:100%}td,th{border:1px solid #999;padding:2px 6px;overflow-wrap:anywhere}")
            .Append("th{background:#eee}caption{text-align:left;font-weight:bold;padding:.3em 0}.num{text-align:right;white-space:nowrap}")
            .Append(".falha{color:#b00}.pendente{color:#a65f00}details{margin-left:1em}.formula{font-family:serif;font-style:italic}.comentario{color:#555}")
            // Na impressão: tabela sem linha partida, cabeçalho repetido em cada página e título preso ao que vem depois.
            .Append("figure.fig{margin:6px 0;break-inside:avoid}.capa{margin:2em 0;break-after:page}.assinatura{break-inside:avoid;margin-top:2em}figure.fig svg{max-width:100%;height:auto}@media print{body{max-width:none;font-size:10pt}tr,summary,.formula{break-inside:avoid}thead{display:table-header-group}h2,h3{break-after:avoid}}</style>")
            // Os passos fechados somem no papel: abre todos antes de imprimir.
            .Append("<script>addEventListener('beforeprint',()=>document.querySelectorAll('details').forEach(d=>d.open=true))</script></head><body>");
        h.Append("<h1>").Append(E(title)).Append("</h1>");
        // Capa (memorial para entregar ao cliente): obra, cliente, local, responsável, revisão e data, como o usuário digitou.
        var p = Project;
        string Or(string v) => string.IsNullOrWhiteSpace(v) ? "(não informado em Configuração > Dados do projeto)" : v;
        h.Append("<section class=\"capa\">");
        foreach (var (label, value) in new[] { ("Obra", p.Work), ("Cliente", p.Client), ("Local", p.Location), ("Responsável técnico", p.Engineer),
                     ("Registro profissional", p.Registration), ("Revisão", p.Revision), ("Data", p.Date) })
            h.Append("<p><b>").Append(E(label)).Append(":</b> ").Append(E(Or(value))).Append("</p>");
        // Uma quebra de linha da descrição vira parágrafo (lista de premissas legível na capa).
        foreach (var line in (p.Description ?? "").Split('\n', StringSplitOptions.RemoveEmptyEntries | StringSplitOptions.TrimEntries))
            h.Append("<p>").Append(E(line)).Append("</p>");
        h.Append("<p class=\"comentario\">Calculado com o Reação (software aberto de análise estrutural). Os números são do programa; a responsabilidade pelo projeto é do responsável técnico.</p></section>");
        var section = 0;
        string Heading(string text) => $"<h2>{++section}. {E(text)}</h2>";

        // Resumo dos resultados, como a primeira página de um memorial assinado.
        foreach (var chapter in Opening)
        {
            Chapter(h, Heading(chapter.Title), Level == ApostilaLevel.Summary ? Cut(chapter) : chapter);
        }

        // Abertura: o que ainda não foi verificado, antes de tudo (o memorial é assinado).
        if (PendingSummary() is { Count: > 0 } pending)
        {
            h.Append(Heading("Pendências do projeto")).Append("<p class=\"pendente\">Itens sem verificação completa neste memorial:</p><ul>");
            foreach (var line in pending)
            {
                h.Append("<li>").Append(E(line)).Append("</li>");
            }

            h.Append("</ul>");
        }

        // 1. Dados, hipóteses e critérios.
        var m = Data.Model;
        h.Append(Heading("Dados e critérios")).Append("<p>")
            .Append(E($"{m.Nodes} nós, {m.Members} barras, {m.Plates} {(m.Plates == 1 ? "laje ou parede" : "lajes e paredes")}, {m.Panels} {(m.Panels == 1 ? "pano" : "panos")} de carga, {m.Shells} cascas, {m.Solids} sólidos, {m.Supports} apoios.")).Append("</p>");
        h.Append("<p>").Append(E(Data.Analysis.Description)).Append("</p>");
        if (m.Materials.Count > 0)
        {
            Table(h, new MemorialTable("Materiais", ["Material", "E (MPa)", "G (MPa)", "Peso (kN/m³)", "Barras", "Cascas", "Sólidos"],
                m.Materials.Select(x => (IReadOnlyList<string>)[x.Name, N(x.ElasticModulus / 1e3), N(x.ShearModulus / 1e3), N(x.UnitWeight),
                    x.Members.ToString(PtBr), x.Shells.ToString(PtBr), x.Solids.ToString(PtBr)]).ToList()));
        }

        if (m.Sections.Count > 0)
        {
            Table(h, new MemorialTable("Seções", ["Seção", "A (cm²)", "Iy (cm⁴)", "Iz (cm⁴)", "J (cm⁴)", "Barras"],
                m.Sections.Select(x => (IReadOnlyList<string>)[x.Name, N(x.Area * 1e4), N(x.InertiaY * 1e8), N(x.InertiaZ * 1e8), N(x.TorsionConstant * 1e8),
                    x.Members.ToString(PtBr)]).ToList()));
        }

        var c = Data.Criteria;
        if (c.Code is { } code)
        {
            h.Append("<p>Norma de ações: ").Append(E($"{code.Designation}:{code.Edition}, {code.Title}")).Append("</p>");
        }

        if (c.Options.Count > 0)
        {
            h.Append("<table><tr><th>Opção</th><th>Valor</th></tr>");
            foreach (var o in c.Options)
            {
                h.Append("<tr><td>").Append(E(o.Description)).Append("</td><td>").Append(E(o.Value + (o.IsDefault ? string.Empty : " (alterado)"))).Append("</td></tr>");
            }

            h.Append("</table>");
        }

        foreach (var o in c.Overrides)
        {
            h.Append("<p>").Append(E($"{o.Symbol} = {N(o.Value)} (norma: {N(o.CodeValue ?? double.NaN)}). Justificativa: {o.Justification}")).Append("</p>");
        }

        Notes(h, c.Issues);

        // 2. Ações e combinações, com a origem de cada coeficiente.
        if (ShowActions)
        {
            h.Append(Heading("Ações e combinações"))
                .Append("<table><caption>Casos de carga</caption><thead><tr><th>Caso</th><th>Natureza</th><th>Cargas</th><th>Coeficientes</th></tr></thead><tbody>");
            foreach (var lc in Data.Cases)
            {
                var name = lc.Description.Length > 0 ? $"{lc.Name} ({lc.Description})" : lc.Name;
                h.Append("<tr><td>").Append(E(name)).Append("</td><td>").Append(Nature(lc.Nature)).Append("</td><td class=\"num\">")
                    .Append(lc.LoadCount.ToString(PtBr)).Append(lc.SelfWeightFactor is { } sw ? E($" + peso próprio × {N(sw)}") : string.Empty)
                    .Append("</td><td>").Append(Level == ApostilaLevel.Summary
                        ? E(string.Join("; ", lc.Coefficients.Select(k => $"{k.Symbol} = {N(k.Value)}").Distinct()) is { Length: > 0 } ks ? ks : "—") // a origem de cada um fica no técnico
                        : string.Join("<br>", lc.Coefficients.Select(Coef))).Append("</td></tr>");
            }

            // No resumido, só as combinações que governam alguma verificação (o galpão com ponte tem mais de mil).
            var governing = Elements.Select(e => e.Governing?.Combination).OfType<string>().ToHashSet();
            var shown = Level == ApostilaLevel.Summary ? Data.Combinations.Where(cb => governing.Contains(cb.Name)).ToList() : Data.Combinations;
            h.Append("</tbody></table>");
            if (shown.Count < Data.Combinations.Count)
                h.Append("<p>").Append(E($"{Data.Combinations.Count} combinações no cálculo; abaixo só as {shown.Count} que governam alguma verificação (todas no memorial técnico).")).Append("</p>");
            h.Append("<table><caption>Combinações</caption><thead><tr><th>Combinação</th><th>Expressão</th><th>Origem</th></tr></thead><tbody>");
            foreach (var cb in shown)
            {
                h.Append("<tr><td>").Append(E(cb.Name)).Append("</td><td>").Append(E(Level == ApostilaLevel.Summary ? JoinImperfections(cb.Description) : cb.Description)).Append("</td><td>")
                    .Append(E(cb.Rule?.ToString() ?? (cb.Kind == CombinationKind.User ? "do usuário" : "gerada"))).Append("</td></tr>");
            }

            h.Append("</tbody></table>");
        }

        // Análise explicada uma vez, com a barra de exemplo (ADR 0019, item 4.3), só na apostila.
        if (AnalysisTrail is { } analysis)
        {
            var w = Analysis!;
            h.Append(Heading("Análise explicada"))
                .Append("<p>").Append(E($"Como o motor chegou aos esforços, mostrado uma vez com a barra {w.MemberId} no caso \"{w.LoadCase}\". As demais barras seguem o mesmo caminho.")).Append("</p>");
            foreach (var step in analysis.Steps)
            {
                Step(h, step, open: true);
                if (step.Id == "analise.rigidez")
                    Matrix(h, "k (kN, m)", w.LocalStiffness);
                else if (step.Id == "analise.deslocamentos")
                    Matrix(h, "B", w.Transformation);
            }
        }

        // Capítulos de fora do Codes: vento, sismo, lajes e punção.
        foreach (var chapter in Chapters)
        {
            Chapter(h, Heading(chapter.Title), Level == ApostilaLevel.Summary ? Brief(chapter) : chapter);
        }

        // Resumido: tudo o que as verificações anotaram, já que ele não traz as verificações por extenso.
        if (Level == ApostilaLevel.Summary)
        {
            // Um código com mais de 3 textos diferentes (um por peça, como o espaçamento livre de cada viga) vira uma linha só,
            // com o texto mais comum de exemplo; senão ele enchia a lista e as outras ressalvas caíam no técnico.
            var all = Elements.SelectMany(e => e.Notes.Distinct().Select(n => (e, n))).ToList();
            var perPiece = all.GroupBy(x => x.n.Id).Where(g => g.Select(x => x.n.Message).Distinct().Count() > 3).Select(g => g.Key).ToHashSet();
            var notes = all.GroupBy(x => perPiece.Contains(x.n.Id) ? x.n with { Message = string.Empty, Reference = null } : x.n)
                .Select(g => (Note: g.Key, Example: g.GroupBy(x => x.n).OrderByDescending(m => m.Count()).First().Key, Names: g.Select(x => x.e.Name).Distinct().ToList()))
                .OrderByDescending(g => g.Note.Kind != CriteriaIssueKind.Note).ThenByDescending(g => g.Names.Count).ToList();
            if (notes.Count > 0)
            {
                h.Append(Heading("Ressalvas das verificações")).Append("<p>Tudo o que as verificações anotaram, como no memorial técnico (a contagem diz em quantos elementos):</p><ul>");
                // As 15 primeiras (avisos antes das notas); o resto está no técnico, que pode ir como anexo.
                foreach (var (note, example, names) in notes.Take(15))
                    h.Append(note.Kind == CriteriaIssueKind.Note ? "<li>" : "<li class=\"falha\">")
                        .Append(E((note.Message.Length == 0 ? "Uma ressalva diferente em cada elemento. Por exemplo: " : string.Empty)
                                  + $"{example.Message}{(example.Reference is null ? string.Empty : $" ({example.Reference})")} — {names.Count} {(names.Count == 1 ? "elemento" : "elementos")}" +
                                  (names.Count <= 5 ? $": {string.Join(", ", names)}." : ".")))
                        .Append("</li>");
                h.Append("</ul>");
                if (notes.Count > 15)
                    h.Append("<p>").Append(E($"Mais {notes.Count - 15} ressalva(s) no memorial técnico.")).Append("</p>");
            }
        }

        // Quadro de aproveitamentos, uma tabela por grupo (aço, concreto, madeira, ligações, fundações).
        var groups = Elements.GroupBy(e => e.Group).ToList();
        h.Append(Heading("Quadro de aproveitamentos"));
        foreach (var group in groups)
        {
            var rows = group.ToList();
            // Resumido: os que não atendem, os com pendência e os mais solicitados do grupo; os demais numa linha.
            if (Level == ApostilaLevel.Summary)
            {
                var top = rows.Where(e => e.Governing is not null && e.Status == CheckStatus.Ok).OrderByDescending(e => e.Governing!.Utilization).Take(SummaryTopElements).ToHashSet();
                // O que não atende ou não foi verificado sai sempre, item por item; das pendências e dos mais solicitados, os 20 piores.
                var kept = rows.Where(e => e.Status != CheckStatus.Ok)
                    .Concat(rows.Where(e => e.Status == CheckStatus.Ok && (e.Pending || top.Contains(e))).OrderByDescending(e => e.Governing!.Utilization).Take(SummaryTableRows))
                    .OrderByDescending(e => e.Governing?.Utilization ?? double.MaxValue).ToList();
                if (kept.Count < rows.Count)
                {
                    var rest = rows.Except(kept).ToList();
                    var max = rest.Select(e => e.Governing?.Utilization).OfType<double>().DefaultIfEmpty(0).Max();
                    var failing = rest.Count(e => e.Status == CheckStatus.Fails);
                    // Com pendência atende só em parte: a frase não pode dizer "todos atendem" (o técnico mostra a pendência).
                    var withPending = rest.Count(e => e.Status == CheckStatus.Ok && e.Pending);
                    var detail = (failing, withPending) switch
                    {
                        (> 0, > 0) => $", {failing} deles sem atender e {withPending} com pendência",
                        (> 0, _) => $", {failing} deles sem atender",
                        (_, > 0) when withPending == rest.Count => "; todos atendem com pendência",
                        (_, > 0) => $"; atendem, {withPending} deles com pendência",
                        _ => "; todos atendem",
                    };
                    h.Append("<p>").Append(E($"{(groups.Count > 1 ? group.Key + ": " : "")}{rest.Count} de {rows.Count} elementos ficam só no quadro do memorial técnico" +
                        $"{detail}, com aproveitamento até {max.ToString("0.00", PtBr)}.")).Append("</p>");
                }

                rows = kept;
            }
            Table(h, new MemorialTable(groups.Count > 1 ? group.Key : string.Empty,
                ["Elemento", "Norma", "Verificação que governa", "Combinação", "x (m)", "Aproveitamento", "Situação"],
                rows.Select(e => e.Governing is { } g
                    ? (IReadOnlyList<string>)[e.Name, e.Code ?? "—", string.IsNullOrEmpty(g.Reference.Item) ? g.Title : $"{g.Title} — {(char.IsDigit(g.Reference.Item[0]) ? "item " : "")}{g.Reference.Item}", g.Combination, N(g.X), g.Utilization.ToString("0.00", PtBr), Status(e)]
                    : [e.Name, e.Code ?? "—", e.Notes.FirstOrDefault()?.Message ?? "—", "—", "—", "—", Status(e)]).ToList())
            {
                Failing = rows.Select((e, i) => (e, i)).Where(t => t.e.Status == CheckStatus.Fails).Select(t => t.i).ToHashSet(),
                Pending = rows.Select((e, i) => (e, i)).Where(t => t.e.Pending).Select(t => t.i).ToHashSet(),
            });
        }

        // Resumido: a conta por extenso só do elemento que governa cada grupo (a dos demais está no técnico).
        if (Level == ApostilaLevel.Summary && groups.Select(g => g.Where(e => e.Governing is not null).MaxBy(e => e.Governing!.Utilization)).OfType<ApostilaElement>().ToList() is { Count: > 0 } governingElements)
        {
            h.Append(Heading("Verificação do elemento que governa cada grupo"))
                .Append("<p>A conta por extenso do elemento mais solicitado de cada grupo; a de todos os elementos está no memorial técnico.</p>");
            var technical = this with { Level = ApostilaLevel.Technical };
            foreach (var e in governingElements)
                technical.Element(h, e, groups.Count > 1 ? $"{e.Group}: {e.Name}" : e.Name, e.Notes);
        }

        // 4. Verificações por extenso.
        if (Level != ApostilaLevel.Summary)
        {
            h.Append(Heading("Verificações"));
            // A mesma nota em centenas de barras ("esforços como vieram da análise", "fadiga não verificada") se lia mil
            // vezes: as notas iguais em 3 ou mais elementos saem uma vez aqui, com a contagem; os erros ficam em cada um.
            var common = Elements.SelectMany(e => e.Notes.Where(n => n.Kind == CriteriaIssueKind.Note).Distinct())
                .GroupBy(n => n).Where(g => g.Count() >= 3).ToDictionary(g => g.Key, g => g.Count());
            if (common.Count > 0)
            {
                h.Append("<p>Notas que valem para vários elementos (a contagem diz quantos):</p><ul>");
                // A mesma nota com outro nome entre aspas (uma por laje do prédio) vira um item só, com os nomes no fim.
                foreach (var g in common.GroupBy(kv => (Text: Quoted().Count(kv.Key.Message) == 1 ? Quoted().Replace(kv.Key.Message, "\"…\"") : kv.Key.Message, kv.Key.Reference)).OrderByDescending(g => g.Sum(kv => kv.Value)))
                {
                    var names = g.Select(kv => Quoted().Match(kv.Key.Message)).Where(m => m.Success).Select(m => m.Value).Distinct().ToList();
                    var text = g.Count() > 1 && names.Count == g.Count() ? $"{g.Key.Text}{(g.Key.Reference is null ? string.Empty : $" ({g.Key.Reference})")} — {g.Sum(kv => kv.Value)} elementos; \"…\" = {string.Join(", ", names)}."
                        : string.Join(" ", g.Select(kv => $"{kv.Key.Message}{(kv.Key.Reference is null ? string.Empty : $" ({kv.Key.Reference})")} — {kv.Value} elementos."));
                    h.Append("<li>").Append(E(text)).Append("</li>");
                }
                h.Append("</ul>");
            }

            foreach (var e in Elements.Where(e => !e.Covered))
                Element(h, e, groups.Count > 1 ? $"{e.Group}: {e.Name}" : e.Name, e.Notes.Where(n => !common.ContainsKey(n)).ToList());

            // 5. Referências: só o que foi citado.
            h.Append(Heading("Referências")).Append("<ul>");
            foreach (var r in Norms)
            {
                h.Append("<li>").Append(E(r.ToString())).Append("</li>");
            }

            foreach (var b in Bibliography)
            {
                h.Append("<li>").Append(E(b.ToString())).Append("</li>");
            }

            h.Append("</ul>");
        }

        // Assinatura no fim, como nos memoriais entregues.
        h.Append(Heading("Responsável técnico")).Append("<section class=\"assinatura\"><p>").Append(E(string.IsNullOrWhiteSpace(p.Location) ? "" : p.Location + ", "))
            .Append(E(string.IsNullOrWhiteSpace(p.Date) ? "____ de ____________ de ______" : p.Date)).Append(".</p><p>&nbsp;</p><p>______________________________________</p><p>")
            .Append(E(Or(p.Engineer))).Append("</p><p>").Append(E(string.IsNullOrWhiteSpace(p.Registration) ? "Registro profissional:" : p.Registration)).Append("</p></section>");
        if (Level == ApostilaLevel.Summary && Annex)
            h.Append(AnnexHtml());
        return h.Append("</body></html>").ToString();
    }

    /// <summary>Um elemento como nas verificações por extenso (figura, notas e a verificação que governa no técnico), para a folha da barra.</summary>
    public string ElementHtml(ApostilaElement e)
    {
        var h = new StringBuilder();
        Element(h, e, $"{e.Group}: {e.Name}", e.Notes);
        return h.ToString();
    }

    private void Element(StringBuilder h, ApostilaElement e, string title, IReadOnlyList<CriteriaIssue> notes)
    {
        h.Append("<h3>").Append(E(title)).Append("</h3>");
        if (e.Figure is { } figure)
            h.Append("<figure class=\"fig\">").Append(figure).Append("</figure>");
        if (e.Alike is { } alike)
            h.Append("<p>").Append(E(alike)).Append("</p>");
        Notes(h, notes);
        foreach (var check in Detailed(e))
        {
            h.Append("<p><b>").Append(E(check.Title)).Append("</b> — ").Append(E(check.Reference.ToString()))
                .Append(E($"; combinação {check.Combination}, x = {N(check.X)} m; aproveitamento {check.Utilization.ToString("0.000", PtBr)}")).Append("</p>");
            Step(h, check.Trail, open: true);
        }
    }

    private void Step(StringBuilder h, CalcStep s, bool open)
    {
        h.Append(open ? "<details open><summary>" : "<details><summary>").Append(E(s.Title));
        if (!double.IsNaN(s.Value))
        {
            h.Append(E($" = {N(s.Value)} {s.Unit}".TrimEnd()));
        }

        if (s.Verdict is { } v)
        {
            h.Append(v.Ok ? " — atende" : " — <span class=\"falha\">NÃO ATENDE</span>").Append(E($" ({v.Utilization.ToString("0.000", PtBr)})"));
        }

        h.Append("</summary>");
        if (s.Formula.Length > 0)
        {
            h.Append("<p class=\"formula\">").Append(E(s.Formula)).Append("</p>");
        }

        if (s.Symbols.Count > 0)
        {
            h.Append("<table>");
            foreach (var y in s.Symbols)
            {
                h.Append("<tr><td>").Append(E(y.Name)).Append("</td><td>").Append(E($"{N(y.Value)} {y.Unit}".TrimEnd())).Append("</td><td>")
                    .Append(E(y.Meaning + (y.Source is null ? string.Empty : $" ({y.Source})"))).Append("</td></tr>");
            }

            h.Append("</table>");
        }

        var refs = new[] { s.Norm?.ToString() }.Concat(s.Books.Select(b => b.ToString())).Where(r => !string.IsNullOrEmpty(r)).ToList();
        if (refs.Count > 0)
        {
            h.Append("<p>Fonte: ").Append(E(string.Join("; ", refs))).Append("</p>");
        }

        if (ShowComments && !string.IsNullOrWhiteSpace(s.Comment))
        {
            h.Append("<p class=\"comentario\">").Append(E(s.Comment!)).Append("</p>");
        }

        foreach (var sub in s.Steps)
        {
            Step(h, sub, open: false);
        }

        h.Append("</details>");
    }

    // Resumido: os casos de imperfeição de uma direção, cada um com o γ do caso de origem, viram um termo só (no técnico,
    // a expressão inteira).
    internal static string JoinImperfections(string expression) =>
        System.Text.RegularExpressions.Regex.Replace(expression, @"(?:\s([+−])\s[\d,]+·Imperfeição ([XY]) \([^)]*\))(?:\s\1\s[\d,]+·Imperfeição \2 \([^)]*\))+",
            m => $" {m.Groups[1].Value} Imperfeição {m.Groups[2].Value} (de cada caso, com o γ dele)");

    // Capítulo no resumido: tabela longa vira uma linha que aponta para o técnico; no máximo duas figuras.
    private static MemorialChapter Brief(MemorialChapter chapter) => chapter with
    {
        Paragraphs = [.. chapter.Paragraphs, .. chapter.Tables.Where(t => t.Rows.Count > SummaryTableRows)
            .Select(t => $"{(t.Title.Length > 0 ? t.Title : "Tabela")}: {t.Rows.Count} linhas, no memorial técnico.")],
        Tables = chapter.Tables.Where(t => t.Rows.Count <= SummaryTableRows).ToList(),
        Figures = chapter.Figures.Take(2).ToList(),
    };

    // Abertura no resumido: tabela longa (os que não atendem, num prédio com centenas) mostra as primeiras linhas, que vêm
    // da pior para a melhor, e diz quantas ficaram no técnico.
    private static MemorialChapter Cut(MemorialChapter chapter) => chapter with
    {
        Tables = chapter.Tables.Select(Cut).ToList(),
    };

    // Linha que não atende ou tem pendência nunca some do resumido: ficam todas elas e as primeiras das outras.
    private static MemorialTable Cut(MemorialTable t)
    {
        var keep = Enumerable.Range(0, t.Rows.Count).Where(i => i < SummaryTableRows || t.Failing.Contains(i) || t.Pending.Contains(i)).ToList();
        if (keep.Count == t.Rows.Count)
            return t;
        var at = keep.Select((old, i) => (old, i)).ToDictionary(x => x.old, x => x.i);
        return t with
        {
            Title = $"{t.Title} — {keep.Count} de {t.Rows.Count}, todas as que não atendem{(t.Pending.Count > 0 ? " ou têm pendência" : "")} (as demais no memorial técnico)",
            Rows = keep.Select(i => t.Rows[i]).ToList(),
            Failing = t.Failing.Where(at.ContainsKey).Select(i => at[i]).ToHashSet(),
            Pending = t.Pending.Where(at.ContainsKey).Select(i => at[i]).ToHashSet(),
        };
    }

    // Anexo: o corpo do memorial técnico (sem capa nem assinatura), com os capítulos numerados A.1, A.2...
    private string AnnexHtml()
    {
        var full = (this with { Level = ApostilaLevel.Technical, Annex = false }).ToHtml();
        var start = full.IndexOf("</section>", full.IndexOf("class=\"capa\"", StringComparison.Ordinal), StringComparison.Ordinal) + "</section>".Length;
        var end = full.LastIndexOf("<h2>", full.IndexOf("class=\"assinatura\"", StringComparison.Ordinal), StringComparison.Ordinal);
        var body = System.Text.RegularExpressions.Regex.Replace(full[start..end], "<h2>(\\d+)\\. ", "<h2>A.$1. ");
        return "<h2>Anexo A — Memorial técnico completo</h2><p>O memorial técnico do mesmo cálculo, com as verificações por extenso.</p>" + body;
    }

    private static void Chapter(StringBuilder h, string heading, MemorialChapter chapter)
    {
        h.Append(heading);
        foreach (var p in chapter.Paragraphs)
        {
            h.Append("<p>").Append(E(p)).Append("</p>");
        }

        foreach (var f in chapter.Figures)
            h.Append("<figure class=\"fig\">").Append(f).Append("</figure>");

        foreach (var t in chapter.Tables)
        {
            Table(h, t);
        }
    }

    /// <summary>Tabela com cabeçalho em <c>thead</c> (repetido em cada página impressa) e números alinhados à direita.</summary>
    private static void Table(StringBuilder h, MemorialTable t)
    {
        h.Append("<table>");
        if (t.Title.Length > 0)
        {
            h.Append("<caption>").Append(E(t.Title)).Append("</caption>");
        }

        h.Append("<thead><tr>");
        foreach (var head in t.Header)
        {
            h.Append("<th>").Append(E(head)).Append("</th>");
        }

        h.Append("</tr></thead><tbody>");
        for (var i = 0; i < t.Rows.Count; i++)
        {
            h.Append(t.Failing.Contains(i) ? "<tr class=\"falha\">" : t.Pending.Contains(i) ? "<tr class=\"pendente\">" : "<tr>");
            foreach (var cell in t.Rows[i])
            {
                h.Append(IsNumber(cell) ? "<td class=\"num\">" : "<td>").Append(E(cell)).Append("</td>");
            }

            h.Append("</tr>");
        }

        h.Append("</tbody></table>");
    }

    private static bool IsNumber(string s) => s.Length > 0 && double.TryParse(s, NumberStyles.Float, PtBr, out _);

    private static void Matrix(StringBuilder h, string name, double[,] m)
    {
        h.Append("<details><summary>Matriz ").Append(E(name)).Append("</summary><table>");
        for (var i = 0; i < m.GetLength(0); i++)
        {
            h.Append("<tr>");
            for (var j = 0; j < m.GetLength(1); j++)
            {
                h.Append("<td>").Append(Math.Abs(m[i, j]) < 1e-12 ? "0" : m[i, j].ToString("G4", PtBr)).Append("</td>");
            }

            h.Append("</tr>");
        }

        h.Append("</table></details>");
    }

    private static void Notes(StringBuilder h, IReadOnlyList<CriteriaIssue> notes)
    {
        if (notes.Count == 0)
        {
            return;
        }

        h.Append("<ul>");
        foreach (var n in notes)
        {
            h.Append(n.Kind == CriteriaIssueKind.Error ? "<li class=\"falha\">" : "<li>").Append(E(n.Message + (n.Reference is null ? string.Empty : $" ({n.Reference})"))).Append("</li>");
        }

        h.Append("</ul>");
    }

    private static string Coef(Coefficient c) => E($"{c.Symbol} = {N(c.Value)}" + (c.Source is null ? string.Empty : $" ({c.Source})"));

    private static string Nature(LoadNature n) => n switch
    {
        LoadNature.Permanent => "permanente",
        LoadNature.Variable => "variável",
        LoadNature.Wind => "vento",
        LoadNature.Temperature => "temperatura",
        LoadNature.Exceptional => "excepcional",
        LoadNature.Seismic => "sismo",
        _ => "sem natureza",
    };

    private static string Status(ApostilaElement e) => e.Pending ? "atende com pendência" : Status(e.Status);

    private static string Status(CheckStatus s) => s switch
    {
        CheckStatus.Ok => "atende",
        CheckStatus.Fails => "NÃO ATENDE",
        _ => "não verificado",
    };

    // Até 5 algarismos significativos, com separador de milhar e sem notação científica entre 10⁻⁴ e 10¹⁰ (quem assina lê kN e m).
    internal static string N(double v)
    {
        if (double.IsNaN(v))
            return "—";
        var a = Math.Abs(v);
        if (a == 0)
            return "0";
        // Abaixo de 1e-8 é resto de arredondamento do cálculo (excentricidade de 1e-16 m, momento de 1e-10 kN·m): sai 0.
        // Até 1e-4, três algarismos significativos sem notação científica, que o revisor estranhava ("9,9962E-5 m").
        if (a < 1e-8)
            return "0";
        if (a < 1e-4)
            return v.ToString("0." + new string('#', 2 - (int)Math.Floor(Math.Log10(a))), PtBr);
        if (a >= 1e10)
            return v.ToString("0.####E+0", PtBr);
        var decimals = Math.Clamp(4 - (int)Math.Floor(Math.Log10(a)), 0, 8);
        return v.ToString("#,##0." + new string('#', decimals), PtBr);
    }

    [System.Text.RegularExpressions.GeneratedRegex("\"[^\"]*\"")]
    private static partial System.Text.RegularExpressions.Regex Quoted();

    // Só os caracteres de marcação: acentos e símbolos (γ, ψ, ²) ficam legíveis no UTF-8.
    private static string E(string s) => s.Replace("&", "&amp;").Replace("<", "&lt;").Replace(">", "&gt;").Replace("\"", "&quot;");
}
