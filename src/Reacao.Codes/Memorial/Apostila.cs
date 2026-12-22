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
    /// <summary>Verificação de maior aproveitamento; nula sem verificações.</summary>
    public MemberCheck? Governing => Checks.MaxBy(c => c.Utilization);

    /// <summary>Situação, com a mesma regra de <see cref="MemberCheckResult.Status"/>.</summary>
    public CheckStatus Status =>
        Checks.Count == 0 || Notes.Any(n => n.Kind == CriteriaIssueKind.Error) ? CheckStatus.NotChecked
        : Governing!.Utilization <= 1.0 ? CheckStatus.Ok
        : CheckStatus.Fails;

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
        result.Notes);
}

/// <summary>
/// Documento do cálculo em um dos três níveis da ADR 0019: escolhe, dos dados do memorial e das trilhas que o
/// dimensionamento já gravou, o que cada leitor vê. Nenhum número é calculado de novo aqui. <see cref="ToHtml"/> dá o
/// documento navegável (passos que abrem e fecham); a tela gera o PDF imprimindo esse HTML.
/// </summary>
/// <param name="Level">Nível.</param>
/// <param name="Data">Dados do memorial (modelo, critérios, casos e combinações; <see cref="MemorialBuilder"/>).</param>
/// <param name="Elements">Elementos verificados.</param>
public sealed record ApostilaDocument(ApostilaLevel Level, MemorialData Data, IReadOnlyList<ApostilaElement> Elements)
{
    private static readonly CultureInfo PtBr = CultureInfo.GetCultureInfo("pt-BR");

    /// <summary>Documento a partir do modelo e do resultado do dimensionamento das barras.</summary>
    public static ApostilaDocument Build(StructuralModel model, IEnumerable<MemberCheckResult> results, ApostilaLevel level) =>
        new(level, MemorialBuilder.Build(model), results.Select(ApostilaElement.From).ToList());

    /// <summary>
    /// Barra de exemplo da análise (ADR 0019, item 4.3), com os números do motor
    /// (<c>Reacao.Solver.MemberWalkthroughBuilder.Explain</c>); só aparece no nível apostila. Nula: sem a seção.
    /// </summary>
    public MemberWalkthrough? Analysis { get; init; }

    /// <summary>Trilha da análise explicada, quando há barra de exemplo e o nível é apostila.</summary>
    public CalcStep? AnalysisTrail => Level == ApostilaLevel.Tutorial && Analysis is { } w ? AnalysisExplanation.Trail(w) : null;

    /// <summary>Casos e combinações com a origem dos coeficientes entram nos níveis técnico e apostila.</summary>
    public bool ShowActions => Level != ApostilaLevel.Summary;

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
                .Concat(ShownSteps.Select(s => s.Norm).OfType<NormReference>());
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
            .Append("<style>body{font-family:sans-serif;max-width:60em;margin:auto}table{border-collapse:collapse}td,th{border:1px solid #999;padding:2px 6px}")
            .Append(".falha{color:#b00}details{margin-left:1em}.formula{font-family:serif;font-style:italic}.comentario{color:#555}</style></head><body>");
        h.Append("<h1>").Append(E(title)).Append("</h1>");
        var section = 0;
        string Heading(string text) => $"<h2>{++section}. {E(text)}</h2>";

        // 1. Dados, hipóteses e critérios.
        var m = Data.Model;
        h.Append(Heading("Dados e critérios")).Append("<p>")
            .Append(E($"{m.Nodes} nós, {m.Members} barras, {m.Shells} cascas, {m.Solids} sólidos, {m.Supports} apoios.")).Append("</p>");
        h.Append("<p>").Append(E(Data.Analysis.Description)).Append("</p>");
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
            h.Append(Heading("Ações e combinações")).Append("<table><tr><th>Caso</th><th>Natureza</th><th>Coeficientes</th></tr>");
            foreach (var lc in Data.Cases)
            {
                h.Append("<tr><td>").Append(E(lc.Name)).Append("</td><td>").Append(Nature(lc.Nature)).Append("</td><td>")
                    .Append(string.Join("<br>", lc.Coefficients.Select(Coef))).Append("</td></tr>");
            }

            h.Append("</table><table><tr><th>Combinação</th><th>Expressão</th><th>Origem</th></tr>");
            foreach (var cb in Data.Combinations)
            {
                h.Append("<tr><td>").Append(E(cb.Name)).Append("</td><td>").Append(E(cb.Description)).Append("</td><td>")
                    .Append(E(cb.Rule?.ToString() ?? "do usuário")).Append("</td></tr>");
            }

            h.Append("</table>");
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

        // Quadro de aproveitamentos, uma linha por elemento.
        h.Append(Heading("Quadro de aproveitamentos"))
            .Append("<table><tr><th>Elemento</th><th>Norma</th><th>Verificação que governa</th><th>Combinação</th><th>x (m)</th><th>Aproveitamento</th><th>Situação</th></tr>");
        foreach (var e in Elements)
        {
            var g = e.Governing;
            h.Append(e.Status == CheckStatus.Fails ? "<tr class=\"falha\"><td>" : "<tr><td>").Append(E(e.Name)).Append("</td><td>").Append(E(e.Code ?? "—"))
                .Append("</td><td>").Append(E(g is null ? "—" : $"{g.Title} ({g.Reference.Item})")).Append("</td><td>").Append(E(g?.Combination ?? "—"))
                .Append("</td><td>").Append(g is null ? "—" : N(g.X)).Append("</td><td>").Append(g is null ? "—" : g.Utilization.ToString("0.00", PtBr))
                .Append("</td><td>").Append(Status(e.Status)).Append("</td></tr>");
        }

        h.Append("</table>");

        // 4. Verificações por extenso.
        if (Level != ApostilaLevel.Summary)
        {
            h.Append(Heading("Verificações"));
            foreach (var e in Elements)
            {
                h.Append("<h3>").Append(E(e.Name)).Append("</h3>");
                Notes(h, e.Notes);
                foreach (var check in Detailed(e))
                {
                    h.Append("<p><b>").Append(E(check.Title)).Append("</b> — ").Append(E(check.Reference.ToString()))
                        .Append(E($"; combinação {check.Combination}, x = {N(check.X)} m; aproveitamento {check.Utilization.ToString("0.000", PtBr)}")).Append("</p>");
                    Step(h, check.Trail, open: true);
                }
            }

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

        return h.Append("</body></html>").ToString();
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

    private static string Status(CheckStatus s) => s switch
    {
        CheckStatus.Ok => "atende",
        CheckStatus.Fails => "NÃO ATENDE",
        _ => "não verificado",
    };

    private static string N(double v) => double.IsNaN(v) ? "—" : v.ToString("G5", PtBr);

    // Só os caracteres de marcação: acentos e símbolos (γ, ψ, ²) ficam legíveis no UTF-8.
    private static string E(string s) => s.Replace("&", "&amp;").Replace("<", "&lt;").Replace(">", "&gt;").Replace("\"", "&quot;");
}
