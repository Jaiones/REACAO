using System.Globalization;
using System.Text.Json;
using Reacao.Codes.Memorial;
using Reacao.Core.IO;
using Reacao.Core.Model;

namespace Reacao.Editor.Reports;

/// <summary>Uma diferença entre duas revisões do modelo ("Barra 12: seção", antes, depois).</summary>
public sealed record RevisionChange(string What, string Before, string After);

/// <summary>Aproveitamento de um elemento nas duas revisões; nulo onde o elemento não existe ou não foi verificado.</summary>
public sealed record UtilizationChange(string Element, double? Before, double? After);

/// <summary>
/// Comparação entre duas revisões do projeto: o que mudou no modelo (nós, barras e apoios um a um; o resto do arquivo
/// por item, como casos, combinações, seções e fundações) e no aproveitamento dos elementos verificados no memorial.
/// </summary>
public sealed record RevisionComparison(IReadOnlyList<RevisionChange> Model, IReadOnlyList<UtilizationChange> Utilization)
{
    private static readonly CultureInfo PtBr = CultureInfo.GetCultureInfo("pt-BR");

    /// <summary>Aproveitamento que conta como mudança (abaixo disso é arredondamento da tabela).</summary>
    public const double UtilizationTolerance = 0.005;

    // Itens do arquivo comparados em bloco, com o nome que o leitor reconhece; os demais saem com a chave do arquivo.
    private static readonly Dictionary<string, string> Labels = new()
    {
        ["materials"] = "Material", ["sections"] = "Seção", ["loadCases"] = "Caso de carga", ["combinations"] = "Combinação",
        ["loadGroups"] = "Grupo de casos", ["foundations"] = "Fundação", ["plates"] = "Placa", ["loadPanels"] = "Pano de carga",
        ["shells"] = "Casca", ["solids"] = "Sólido", ["connections"] = "Ligação", ["wind"] = "Vento", ["designCriteria"] = "Critério de dimensionamento",
        ["seismicCases"] = "Caso de sismo", ["diaphragms"] = "Diafragma", ["rigidBodies"] = "Corpo rígido", ["equalConstraints"] = "Vínculo de igualdade",
        ["pileGroups"] = "Grupo de estacas", ["reinforcements"] = "Armadura de barra", ["slabReinforcements"] = "Armadura de laje",
        ["analysis"] = "Análise", ["loadReductionFloors"] = "Piso da redução de cargas", ["walls"] = "Parede", ["tendons"] = "Cabo de protensão",
    };

    // Fora da comparação em bloco: os três que já saem um a um e o que não é do projeto (cabeçalho, vistas, desenho de fundo).
    private static readonly HashSet<string> Skipped = ["program", "format", "space", "nodes", "members", "supports", "views", "underlays", "assistantLog", "project"];

    /// <summary>Compara a revisão anterior com a atual; com os memoriais das duas, compara também os aproveitamentos.</summary>
    public static RevisionComparison Of(StructuralModel before, StructuralModel after, ApostilaDocument? checkedBefore = null, ApostilaDocument? checkedAfter = null)
    {
        ArgumentNullException.ThrowIfNull(before);
        ArgumentNullException.ThrowIfNull(after);
        var changes = new List<RevisionChange>();
        Nodes(before, after, changes);
        Members(before, after, changes);
        Supports(before, after, changes);
        Others(before, after, changes);
        return new(changes, checkedBefore is null || checkedAfter is null ? [] : Utilizations(checkedBefore, checkedAfter));
    }

    private static string N(double v) => v.ToString("0.###", PtBr);

    private static string Point(Node n) => $"({N(n.X)}; {N(n.Y)}; {N(n.Z)})";

    private static void Nodes(StructuralModel before, StructuralModel after, List<RevisionChange> changes)
    {
        var old = before.Nodes.ToDictionary(n => n.Id);
        var now = after.Nodes.ToDictionary(n => n.Id);
        foreach (var id in old.Keys.Union(now.Keys).Order())
        {
            var (a, b) = (old.GetValueOrDefault(id), now.GetValueOrDefault(id));
            if (a is null || b is null || Math.Abs(a.X - b.X) + Math.Abs(a.Y - b.Y) + Math.Abs(a.Z - b.Z) > 1e-4)
                changes.Add(new($"Nó {id}", a is null ? "—" : Point(a), b is null ? "—" : Point(b)));
        }
    }

    private static void Members(StructuralModel before, StructuralModel after, List<RevisionChange> changes)
    {
        var old = before.Members.ToDictionary(m => m.Id);
        var now = after.Members.ToDictionary(m => m.Id);
        static string Describe(Member m) => $"nós {m.Start.Id}–{m.End.Id}, {m.Section.Name}, {m.Material.Name}";
        foreach (var id in old.Keys.Union(now.Keys).Order())
        {
            var (a, b) = (old.GetValueOrDefault(id), now.GetValueOrDefault(id));
            if (a is null || b is null)
            {
                changes.Add(new($"Barra {id}", a is null ? "—" : Describe(a), b is null ? "—" : Describe(b)));
                continue;
            }

            if ((a.Start.Id, a.End.Id) != (b.Start.Id, b.End.Id))
                changes.Add(new($"Barra {id}: nós", $"{a.Start.Id}–{a.End.Id}", $"{b.Start.Id}–{b.End.Id}"));
            if (a.Section.Name != b.Section.Name)
                changes.Add(new($"Barra {id}: seção", a.Section.Name, b.Section.Name));
            if (a.Material.Name != b.Material.Name)
                changes.Add(new($"Barra {id}: material", a.Material.Name, b.Material.Name));
        }
    }

    private static void Supports(StructuralModel before, StructuralModel after, List<RevisionChange> changes)
    {
        static string Describe(Support s)
        {
            string[] dofs = ["Ux", "Uy", "Uz", "Rx", "Ry", "Rz"];
            var fixes = Enumerable.Range(0, 6).Where(i => s.Fixes[i]).Select(i => dofs[i]).ToList();
            var springs = Enumerable.Range(0, 6).Where(i => s.Springs[i] != 0).Select(i => $"{dofs[i]} mola {N(s.Springs[i])}").ToList();
            return fixes.Count + springs.Count == 0 ? "livre" : string.Join(", ", fixes.Concat(springs));
        }

        var old = before.Supports.GroupBy(s => s.Node.Id).ToDictionary(g => g.Key, g => Describe(g.First()));
        var now = after.Supports.GroupBy(s => s.Node.Id).ToDictionary(g => g.Key, g => Describe(g.First()));
        foreach (var id in old.Keys.Union(now.Keys).Order())
        {
            var (a, b) = (old.GetValueOrDefault(id, "—"), now.GetValueOrDefault(id, "—"));
            if (a != b)
                changes.Add(new($"Apoio do nó {id}", a, b));
        }
    }

    // O resto do arquivo, item a item pelo nome ou número que ele grava (o mesmo texto do .reacao, então nada fica de fora).
    // shortcut: uma combinação que aponta casos pela posição sai "alterada" quando um caso entra antes dela; só nomes resolveriam.
    private static void Others(StructuralModel before, StructuralModel after, List<RevisionChange> changes)
    {
        using var a = JsonDocument.Parse(ModelFile.ToJson(before));
        using var b = JsonDocument.Parse(ModelFile.ToJson(after));
        var old = a.RootElement.EnumerateObject().ToDictionary(p => p.Name, p => p.Value);
        var now = b.RootElement.EnumerateObject().ToDictionary(p => p.Name, p => p.Value);
        foreach (var key in old.Keys.Union(now.Keys).Where(k => !Skipped.Contains(k)))
        {
            var label = Labels.GetValueOrDefault(key, key);
            var (x, y) = (old.GetValueOrDefault(key), now.GetValueOrDefault(key));
            if (x.ValueKind == JsonValueKind.Array || y.ValueKind == JsonValueKind.Array)
            {
                var items = Items(x);
                var others = Items(y);
                foreach (var id in items.Keys.Union(others.Keys))
                {
                    var (p, q) = (items.GetValueOrDefault(id), others.GetValueOrDefault(id));
                    if (p != q)
                        changes.Add(new($"{label} {id}", p is null ? "—" : "como antes", q is null ? "removido" : p is null ? "novo" : "alterado"));
                }
            }
            else if (x.ValueKind != y.ValueKind || x.ValueKind != JsonValueKind.Undefined && x.GetRawText() != y.GetRawText())
                changes.Add(new(label, x.ValueKind is JsonValueKind.Undefined or JsonValueKind.Null ? "—" : "como antes",
                    y.ValueKind is JsonValueKind.Undefined or JsonValueKind.Null ? "removido" : "alterado"));
        }

        static Dictionary<string, string> Items(JsonElement array)
        {
            var map = new Dictionary<string, string>();
            if (array.ValueKind != JsonValueKind.Array)
                return map;
            var i = 0;
            foreach (var item in array.EnumerateArray())
            {
                i++;
                var id = item.ValueKind == JsonValueKind.Object && item.TryGetProperty("name", out var n) && n.ValueKind == JsonValueKind.String ? n.GetString()!
                    : item.ValueKind == JsonValueKind.Object && item.TryGetProperty("id", out var d) ? d.GetRawText()
                    : item.ValueKind == JsonValueKind.Object && item.TryGetProperty("node", out var o) ? "do nó " + o.GetRawText()
                    : i.ToString(PtBr);
                map.TryAdd(id, item.GetRawText());
            }

            return map;
        }
    }

    // Elementos pelo grupo e pelo nome sem o parêntese (a seção da barra muda entre revisões; "Barra 12" é a mesma).
    private static IReadOnlyList<UtilizationChange> Utilizations(ApostilaDocument before, ApostilaDocument after)
    {
        static string Name(ApostilaElement e) => e.Name.Split(" (")[0];
        static Dictionary<string, (string Name, double? U)> Of(ApostilaDocument d) => d.Elements
            .GroupBy(e => e.Group + "|" + Name(e))
            .ToDictionary(g => g.Key, g => (Name(g.First()), g.First().Status == Codes.Design.CheckStatus.NotChecked ? null : g.First().Governing?.Utilization));
        var old = Of(before);
        var now = Of(after);
        return old.Keys.Union(now.Keys)
            .Select(k => (Old: old.GetValueOrDefault(k), Now: now.GetValueOrDefault(k), In: old.ContainsKey(k) ? old[k].Name : now[k].Name))
            .Where(t => t.Old.U is not { } u || t.Now.U is not { } v ? t.Old.U is not null || t.Now.U is not null : Math.Abs(u - v) >= UtilizationTolerance)
            .Select(t => new UtilizationChange(t.In, t.Old.U, t.Now.U))
            .OrderBy(c => c.Before is null || c.After is null) // primeiro os que existem nas duas, pela maior variação
            .ThenByDescending(c => Math.Abs((c.After ?? 0) - (c.Before ?? 0)))
            .ToList();
    }

    /// <summary>Capítulo do memorial: as duas tabelas, com a revisão anterior nomeada (o nome do arquivo).</summary>
    public MemorialChapter Chapter(string previous, int maxRows = 300)
    {
        string U(double? u) => u is { } v ? v.ToString("0.00", PtBr) : "—";
        var paragraphs = new List<string>
        {
            $"Comparação com a revisão anterior ({previous}): {Model.Count} mudança(s) no modelo e {Utilization.Count} elemento(s) com aproveitamento diferente "
            + $"(a partir de {UtilizationTolerance.ToString("0.000", PtBr)}). As duas revisões foram calculadas pelo programa com os mesmos critérios.",
        };
        if (Model.Count > maxRows || Utilization.Count > maxRows)
            paragraphs.Add($"As tabelas mostram as primeiras {maxRows} linhas de cada lista.");
        var model = new MemorialTable("O que mudou no modelo", ["Item", "Antes", "Depois"],
            Model.Take(maxRows).Select(c => (IReadOnlyList<string>)[c.What, c.Before, c.After]).ToList());
        var rows = Utilization.Take(maxRows).ToList();
        var utilization = new MemorialTable("O que mudou no aproveitamento", ["Elemento", "Antes", "Depois", "Variação"],
            rows.Select(c => (IReadOnlyList<string>)[c.Element, U(c.Before), U(c.After),
                c is { Before: { } a, After: { } b } ? (b - a).ToString("+0.00;-0.00;0.00", PtBr) : "—"]).ToList())
        {
            Failing = rows.Select((c, i) => (c, i)).Where(t => t.c.After > 1).Select(t => t.i).ToHashSet(),
        };
        return new MemorialChapter("Comparação entre revisões", paragraphs, [model, utilization]);
    }
}
