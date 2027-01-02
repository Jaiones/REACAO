using Reacao.Codes.Design;
using Reacao.Codes.Memorial;
using Reacao.Core.Model;
using Reacao.Editor.Results;

namespace Reacao.Editor.Reports;

// Resumo dos resultados na abertura e reações de apoio por apoio: o que os memoriais assinados por outros programas trazem
// na primeira página e o nosso deixava espalhado no quadro (comparação com os memoriais do galpão 10 x 20 m e da árvore).
public static partial class ProjectMemorial
{
    /// <summary>Maior e menor reação de cálculo (ELU) de cada apoio, por componente, com a combinação.</summary>
    internal sealed record SupportEnvelope(Support Support, double[] Max, string[] MaxCase, double[] Min, string[] MinCase);

    internal static IReadOnlyList<SupportEnvelope> SupportEnvelopes(StructuralModel document, ResultSet set, IReadOnlySet<string> ultimate)
    {
        var states = set.States.Where(s => s.Kind == ResultKind.Combination && s.State is not null && ultimate.Contains(s.Name)).ToList();
        var list = new List<SupportEnvelope>();
        foreach (var support in document.Supports.OrderBy(s => s.Node.Id))
        {
            var e = new SupportEnvelope(support, [.. Enumerable.Repeat(double.NegativeInfinity, 6)], new string[6], [.. Enumerable.Repeat(double.PositiveInfinity, 6)], new string[6]);
            foreach (var s in states)
            {
                if (SupportReactionValues(s.State!, support.Node.Id) is { } r)
                    Fill(e, r, s.Name);
            }

            if (e.MaxCase[0] is not null)
                list.Add(e);
        }

        return list;

        static double[]? SupportReactionValues(Reacao.Solver.IResultState state, int node)
        {
            try
            {
                var r = state.Reaction(node);
                return [r.Fx, r.Fy, r.Fz, r.Mx, r.My, r.Mz];
            }
            catch (KeyNotFoundException)
            {
                return null;
            }
        }

        static void Fill(SupportEnvelope e, double[] r, string name)
        {
            for (var i = 0; i < 6; i++)
            {
                if (r[i] > e.Max[i])
                    (e.Max[i], e.MaxCase[i]) = (r[i], name);
                if (r[i] < e.Min[i])
                    (e.Min[i], e.MinCase[i]) = (r[i], name);
            }
        }
    }

    /// <summary>Tabela "Reações de apoio (ELU)": por apoio, máximo e mínimo de cada componente presa, com a combinação.</summary>
    internal static MemorialTable? SupportTable(IReadOnlyList<SupportEnvelope> envelopes)
    {
        if (envelopes.Count == 0)
            return null;
        var rows = envelopes.Select(e =>
        {
            var n = e.Support.Node;
            var cells = new List<string> { n.Id.ToString(PtBr), $"{N(n.X)}; {N(n.Y)}; {N(n.Z)}", Restraint(e.Support) };
            for (var i = 0; i < 6; i++)
                cells.Add(e.Support.Fixes[i] || e.Support.Springs.ElementAtOrDefault(i) > 0
                    ? $"{R(e.Max[i])} ({e.MaxCase[i]}) / {R(e.Min[i])} ({e.MinCase[i]})"
                    : "livre");
            return (IReadOnlyList<string>)cells;
        }).ToList();
        return new MemorialTable("Reações de apoio (ELU): máximo / mínimo, com a combinação",
            ["Apoio (nó)", "x; y; z (m)", "Vínculo", "Fx (kN)", "Fy (kN)", "Fz (kN)", "Mx (kN·m)", "My (kN·m)", "Mz (kN·m)"], rows);
    }

    // Sem "-0,00" nas componentes nulas.
    private static string R(double v) => N(Math.Abs(v) < 0.005 ? 0 : v, "0.00");

    private static string Restraint(Support s)
    {
        bool T(int i) => s.Fixes[i];
        return (T(0) && T(1) && T(2), T(3) && T(4) && T(5)) switch
        {
            (true, true) => "engaste",
            (true, false) when !T(3) && !T(4) && !T(5) => "rótula",
            _ => string.Join(" ", Enumerable.Range(0, 6).Where(T).Select(i => new[] { "ux", "uy", "uz", "rx", "ry", "rz" }[i])) + " presos",
        };
    }

    /// <summary>
    /// "Resumo dos resultados": a estrutura em números, o maior e o médio aproveitamento de cada grupo, as faixas de
    /// aproveitamento, o mais solicitado de cada perfil, o pior de cada verificação de serviço, as reações extremas e a
    /// conclusão. Nada é calculado de novo: sai dos elementos já verificados e das reações das combinações últimas.
    /// </summary>
    internal static MemorialChapter Summary(StructuralModel document, IReadOnlyList<ApostilaElement> elements, IReadOnlySet<string> ultimate,
        IReadOnlyList<SupportEnvelope> supports, int pendingLines, string? incomplete = null, IReadOnlyList<MemorialChapter>? chapters = null,
        IReadOnlyList<string>? loadIssues = null)
    {
        var text = new List<string>();
        var tables = new List<MemorialTable>();
        if (document.Nodes.Count > 0)
        {
            double Span(Func<Node, double> f) => document.Nodes.Max(f) - document.Nodes.Min(f);
            text.Add($"Estrutura com {document.Nodes.Count} nós e {document.Members.Count} barras; extensão de {N(Span(n => n.X))} m em x, {N(Span(n => n.Y))} m em y e {N(Span(n => n.Z))} m em z.");
        }

        var checkedOnes = elements.Where(e => e.Governing is not null).ToList();
        foreach (var g in elements.GroupBy(e => e.Group))
        {
            var done = g.Where(e => e.Governing is not null).ToList();
            if (done.Count == 0)
            {
                text.Add($"{g.Key}: {g.Count()} sem verificação (ver as pendências).");
                continue;
            }

            var worst = done.MaxBy(e => e.Governing!.Utilization)!;
            var fails = g.Count(e => e.Status == CheckStatus.Fails);
            var pending = g.Count(e => e.Pending);
            var codes = string.Join(" e ", done.Select(e => e.Code).OfType<string>().Distinct());
            text.Add($"{g.Key}: {done.Count} elemento(s) verificado(s){(codes.Length > 0 ? $" pela {codes}" : string.Empty)}; aproveitamento máximo {U(worst.Governing!.Utilization)} " +
                $"({worst.Name}, {CheckName(worst.Governing!)}{(worst.Governing!.Combination.Length > 0 ? ", " + worst.Governing!.Combination : "")}) e médio {U(done.Average(e => e.Governing!.Utilization))}; " +
                // Com pendência atende só em parte: "todos atendem" ficava ao lado de "N com pendência".
                (fails == 0 ? (pending > 0 ? $"atendem, {pending} deles com pendência" : "todos atendem") : $"{fails} não atendem" + (pending > 0 ? $", {pending} com pendência" : string.Empty)) +
                (g.Count() > done.Count ? $", {g.Count() - done.Count} não verificados" : string.Empty) + ".");
        }

        // O que depende de um dado do critério não some do resumo quando o dado falta.
        var (optional, fireEdition) = DesignCoverage.ConcreteOptional(document);
        text.AddRange(optional.Select(o => "Não verificado: " + o));
        if (fireEdition is not null)
            text.Add(fireEdition);

        // Quadro curto da situação, antes de tudo: atende, atende com pendência, não atende e não verificado, por grupo.
        if (elements.Count > 0)
        {
            var byGroup = elements.GroupBy(e => e.Group).ToList();
            string Count(IEnumerable<ApostilaElement> es, Func<ApostilaElement, bool> f) => es.Count(f).ToString(PtBr);
            IReadOnlyList<string> Line(string name, IReadOnlyList<ApostilaElement> es) =>
                [name, Count(es, e => e.Status == CheckStatus.Ok && !e.Pending), Count(es, e => e.Pending), Count(es, e => e.Status == CheckStatus.Fails),
                    Count(es, e => e.Status == CheckStatus.NotChecked), es.Count.ToString(PtBr)];
            var rows = byGroup.Select(g => Line(g.Key, g.ToList())).ToList();
            if (byGroup.Count > 1)
                rows.Add(Line("Total", elements));
            tables.Add(new MemorialTable("Situação dos elementos", ["Grupo", "Atende", "Atende com pendência", "Não atende", "Não verificado", "Total"], rows)
            {
                Failing = rows.Select((r, i) => (r, i)).Where(x => x.r[3] != "0").Select(x => x.i).ToHashSet(),
                Pending = rows.Select((r, i) => (r, i)).Where(x => x.r[3] == "0" && (x.r[2] != "0" || x.r[4] != "0")).Select(x => x.i).ToHashSet(),
            });
        }

        // Quem não atende vem primeiro, um por linha: quem recebe o memorial não precisa caçar no quadro.
        var failing = elements.Where(e => e.Status == CheckStatus.Fails && e.Governing is not null)
            .OrderByDescending(e => e.Governing!.Utilization).ToList();
        if (failing.Count > 0)
        {
            tables.Add(new MemorialTable($"Elementos que não atendem ({failing.Count})", ["Elemento", "Grupo", "Verificação que governa", "Combinação", "Aproveitamento"],
                failing.Select(e => (IReadOnlyList<string>)[e.Name, e.Group, CheckName(e.Governing!), e.Governing!.Combination, U(e.Governing!.Utilization)]).ToList())
            {
                Failing = Enumerable.Range(0, failing.Count).ToHashSet(),
            });
        }

        // Pendências iguais juntas: quantas peças, se pode ser contra a segurança e o que fazer; contra a segurança primeiro.
        if (PendingGroups.Of(elements) is { Count: > 0 } pendingGroups)
        {
            tables.Add(new MemorialTable($"Pendências por motivo ({pendingGroups.Sum(g => g.Elements.Count)} ocorrências)", ["Motivo", "Peças", "Natureza", "O que fazer", "Peças (as primeiras)"],
                pendingGroups.Select(g => (IReadOnlyList<string>)[g.Message.TrimEnd('.'), g.Elements.Count.ToString(PtBr),
                    g.Reason.Unsafe ? "pode ser contra a segurança" : "falta um dado ou detalhe", g.Reason.Action,
                    string.Join(", ", g.Elements.Take(5).Select(e => e.Name)) + (g.Elements.Count > 5 ? $" e mais {g.Elements.Count - 5}" : "")]).ToList())
            {
                Pending = pendingGroups.Select((g, i) => (g, i)).Where(x => x.g.Reason.Unsafe).Select(x => x.i).ToHashSet(),
            });
        }

        if (checkedOnes.Count > 0)
        {
            (string Label, double Hi)[] bands = [("até 25 %", 0.25), ("25 a 50 %", 0.5), ("50 a 75 %", 0.75), ("75 a 90 %", 0.9), ("90 a 100 %", 1.0), ("acima de 100 %", double.PositiveInfinity)];
            // O não verificado fica fora das faixas: com 1,58 numa conta parcial, a faixa "acima de 100 %" contava 24 peças e o
            // quadro "não atendem" 23 (Beachlife, 01/01/2027); ele já está na situação dos elementos.
            var banded = checkedOnes.Where(e => e.Status != CheckStatus.NotChecked).ToList();
            var groups = banded.GroupBy(e => e.Group).ToList();
            tables.Add(new MemorialTable("Elementos por faixa de aproveitamento", ["Faixa", .. groups.Select(g => g.Key)],
                bands.Select((b, i) => (IReadOnlyList<string>)[b.Label, .. groups.Select(g => g.Count(e =>
                    e.Governing!.Utilization <= b.Hi && (i == 0 || e.Governing!.Utilization > bands[i - 1].Hi)).ToString(PtBr))]).ToList())
            {
                // Em vermelho só com peça acima de 100 %.
                Failing = banded.Any(e => e.Governing!.Utilization > 1.0) ? new HashSet<int> { bands.Length - 1 } : new HashSet<int>(),
            });

            // O mais solicitado de cada perfil (barras) e de cada grupo sem perfil (ligações, fundações, lajes).
            var section = document.Members.ToDictionary(m => m.Id, m => m.Section.Name);
            var byKind = checkedOnes.GroupBy(e => e.Member is { } id && section.TryGetValue(id, out var s) ? $"{e.Group}: {s}" : e.Group)
                .Select(g => (Key: g.Key, Count: g.Count(), Worst: g.MaxBy(e => e.Governing!.Utilization)!))
                .OrderByDescending(t => t.Worst.Governing!.Utilization).ToList();
            tables.Add(new MemorialTable("O mais solicitado de cada perfil", ["Perfil ou grupo", "Elementos", "Mais solicitado", "Verificação que governa", "Combinação", "Aproveitamento"],
                byKind.Select(t => (IReadOnlyList<string>)[t.Key, t.Count.ToString(PtBr), t.Worst.Member is { } id ? $"Barra {id}" : t.Worst.Name, CheckName(t.Worst.Governing!), t.Worst.Governing!.Combination,
                    U(t.Worst.Governing!.Utilization)]).ToList())
            {
                Failing = byKind.Select((t, i) => (t, i)).Where(x => x.t.Worst.Governing!.Utilization > 1).Select(x => x.i).ToHashSet(),
            });

            // Serviço: as verificações feitas numa combinação que não é última (flechas, deslocamentos, fissuras).
            var service = checkedOnes.SelectMany(e => e.Checks.Where(c => !ultimate.Contains(c.Combination) && c.Combination.Length > 0).Select(c => (e, c)))
                .GroupBy(t => t.c.Title).Select(g => g.MaxBy(t => t.c.Utilization)).OrderByDescending(t => t.c.Utilization).ToList();
            if (service.Count > 0)
            {
                tables.Add(new MemorialTable("Serviço: o pior de cada verificação", ["Verificação", "Elemento", "Combinação", "Aproveitamento"],
                    service.Select(t => (IReadOnlyList<string>)[CheckName(t.c), t.e.Name, t.c.Combination, U(t.c.Utilization)]).ToList())
                {
                    Failing = service.Select((t, i) => (t, i)).Where(x => x.t.c.Utilization > 1).Select(x => x.i).ToHashSet(),
                });
            }
        }

        if (supports.Count > 0)
        {
            var push = supports.MaxBy(s => s.Max[2])!;
            var pull = supports.MinBy(s => s.Min[2])!;
            text.Add($"Maior compressão na fundação: Fz = {R(push.Max[2])} kN no apoio do nó {push.Support.Node.Id} ({push.MaxCase[2]})" +
                (pull.Min[2] < 0 ? $"; arrancamento de {R(-pull.Min[2])} kN no nó {pull.Support.Node.Id} ({pull.MinCase[2]}), que a fundação e os chumbadores precisam resistir." : "; nenhum apoio é arrancado."));
        }

        // Lajes, punção, protendidas e o equilíbrio das cargas ficam em tabelas de capítulo, fora dos elementos: uma linha em
        // vermelho ali também impede a conclusão "atende".
        var chapterFails = (chapters ?? []).Select(c => (c.Title, Tables: c.Tables.Where(t => t.Failing.Count > 0).ToList()))
            .Where(c => c.Tables.Count > 0).ToList();
        foreach (var (title, failingTables) in chapterFails)
            text.Add($"{title}: {failingTables.Sum(t => t.Failing.Count)} linha(s) em vermelho ({string.Join("; ", failingTables.Select(t => t.Title.Split(" (")[0]))}).");
        // Carga de pano que não chegou às barras: a soma das reações confere mesmo com a carga na barra errada, então o resumo
        // avisa e a conclusão não diz "atende" sem a ressalva.
        var loads = loadIssues?.Count ?? 0;
        if (loads > 0)
            text.Add($"Cargas: {loads} aviso(s) de carga que não chegou às barras como devia (lista nas pendências). A soma das reações confere mesmo assim, porque a carga foi para outra barra: os esforços dessas barras podem estar errados.");
        var anyFail = elements.Any(e => e.Status == CheckStatus.Fails) || chapterFails.Count > 0;
        var chapterPending = (chapters ?? []).Where(c => c.Paragraphs.Any(p => p.StartsWith("Pendência", StringComparison.Ordinal)) || c.Tables.Any(t => t.Pending.Count > 0)).Select(c => $"\"{c.Title}\"").ToList();
        var notChecked = elements.Count(e => e.Status == CheckStatus.NotChecked);
        // Verificação incompleta não esconde o que já reprova: quem lê só "gere as combinações de novo" acha que basta isso.
        text.Add("Conclusão: " + (incomplete is not null ? (incomplete.StartsWith("Nada foi verificado", StringComparison.Ordinal) ? incomplete : "a verificação não está completa. " + incomplete
                + (anyFail ? " E, com as combinações de agora, já há itens que não atendem (em vermelho no quadro de aproveitamentos ou nos capítulos citados acima)." : ""))
            : checkedOnes.Count == 0 ? "nenhum elemento foi verificado."
            : anyFail ? "há itens que não atendem (em vermelho no quadro de aproveitamentos ou nos capítulos citados acima); o projeto precisa ser revisto."
            : notChecked > 0 ? $"os elementos verificados atendem; {notChecked} elemento(s) ficaram sem verificação."
            : loads > 0 ? "os elementos verificados atendem, mas há carga que não chegou às barras (ver Cargas acima): confira antes de assinar."
            : "todos os elementos verificados atendem.") +
            (pendingLines > 0 ? " Os itens das pendências do projeto, no capítulo seguinte, precisam ser resolvidos ou justificados antes da assinatura." : string.Empty) +
            // Pendência escrita num capítulo (γz sem P-Delta, espaçamento das barras) também impede o "atende" sem ressalva.
            (chapterPending.Count > 0 ? $" Também há pendência em {string.Join(", ", chapterPending)}: resolva ou justifique antes da assinatura." : string.Empty));
        return new MemorialChapter("Resumo dos resultados", text, tables);
    }

    private static string U(double u) => N(u, "0.00");

    private static string CheckName(MemberCheck c) => string.IsNullOrEmpty(c.Reference.Item) ? c.Title : $"{c.Title} ({c.Reference.Item})";

    /// <summary>Tabela "Perfis utilizados": barras, comprimento e massa de cada perfil, com a parte de cada um no total.</summary>
    internal static MemorialTable? Profiles(StructuralModel document)
    {
        var lines = Reacao.Catalogs.Quantities.Quantities.Of(document.Members).Where(l => l.ConcreteVolume == 0).OrderByDescending(l => l.Mass).ToList();
        if (lines.Count == 0)
            return null;
        var total = lines.Sum(l => l.Mass);
        var rows = lines.Select(l => (IReadOnlyList<string>)[l.Section, l.Material, l.Count.ToString(PtBr), N(l.Length, "#,##0.0"), N(l.Mass, "#,##0"),
            total > 0 ? N(100 * l.Mass / total, "0.0") : "—"]).ToList();
        rows.Add(["Total das barras", "", lines.Sum(l => l.Count).ToString(PtBr), N(lines.Sum(l => l.Length), "#,##0.0"), N(total, "#,##0"), "100"]);
        return new MemorialTable("Perfis utilizados (sem as ligações)", ["Perfil", "Material", "Barras", "Comprimento (m)", "Massa (kg)", "% do total"], rows);
    }
}
