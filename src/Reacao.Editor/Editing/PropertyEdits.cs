using System.Collections.Immutable;
using System.Globalization;
using System.Text.RegularExpressions;
using Reacao.Core.Model;
using Reacao.Editor.Document;

namespace Reacao.Editor.Editing;

/// <summary>Mudanças numa ou em várias barras; nulo deixa como está (edição em lote).</summary>
public sealed record MemberChanges
{
    public Section? Section { get; init; }

    public Material? Material { get; init; }

    /// <summary>Giro do perfil em torno do eixo, em radianos.</summary>
    public double? RollAngle { get; init; }

    public EndConnection? ConnectionAtStart { get; init; }

    public EndConnection? ConnectionAtEnd { get; init; }

    public MemberBehavior? Behavior { get; init; }

    /// <summary>Tração e compressão, só tração ou só compressão (contraventamento, tirante, escora).</summary>
    public AxialLimit? AxialLimit { get; init; }
}

/// <summary>
/// Edições do inspetor e das tabelas (roteiro v0.2, item 6): propriedades de nós e barras em lote, cargas uma a uma,
/// casos de carga e combinações. Cada uma é um passo do desfazer.
/// </summary>
public static partial class PropertyEdits
{
    /// <summary>Muda coordenadas dos nós; nulo mantém a coordenada (em lote, alinha todos no valor dado).</summary>
    public static EditCommand SetNodes(IReadOnlyCollection<int> ids, double? x, double? y, double? z) =>
        new("edit.setNodes", d =>
        {
            var nodes = d.Nodes;
            foreach (var id in ids.Where(d.Nodes.ContainsKey))
            {
                var n = d.Nodes[id];
                var m = new Node(id, x ?? n.X, y ?? n.Y, z ?? n.Z);
                if (m.X != n.X || m.Y != n.Y || m.Z != n.Z)
                    nodes = nodes.SetItem(id, m);
            }

            return nodes == d.Nodes ? d : DrawEdits.SurfacesFollowNodes(d, d with { Nodes = nodes });
        }, ids.Count);

    /// <summary>Muda propriedades das barras (só as informadas).</summary>
    public static EditCommand SetMembers(IReadOnlyCollection<int> ids, MemberChanges c) =>
        new("edit.setMembers", d =>
        {
            var members = d.Members;
            foreach (var id in ids.Where(d.Members.ContainsKey))
            {
                var m = d.Members[id];
                if ((c.Section is null || c.Section == m.Section) && (c.Material is null || c.Material == m.Material)
                    && (c.RollAngle is null || c.RollAngle == m.RollAngle) && (c.ConnectionAtStart is null || c.ConnectionAtStart == m.ConnectionAtStart)
                    && (c.ConnectionAtEnd is null || c.ConnectionAtEnd == m.ConnectionAtEnd) && (c.Behavior is null || c.Behavior == m.Behavior)
                    && (c.AxialLimit is null || c.AxialLimit == m.AxialLimit))
                    continue;
                members = members.SetItem(id, m.With(section: c.Section, material: c.Material, behavior: c.Behavior, rollAngle: c.RollAngle,
                    connectionAtStart: c.ConnectionAtStart, connectionAtEnd: c.ConnectionAtEnd, axialLimit: c.AxialLimit));
            }

            return members == d.Members ? d : FoundationsFollowColumns(d, d with { Members = members });
        }, ids.Count);

    /// <summary>
    /// Lados do pilar sobre a sapata (m) nas direções a e b da sapata (a no X global girado de <paramref name="rotation"/>),
    /// pela seção e pelos eixos locais do pilar (giro incluído). Antes saía sempre (maior, menor), com o maior em a: pilar
    /// com o lado maior em Y recebia a sapata a 90° (tensão no solo até 7 % menor numa casa, contra a segurança).
    /// </summary>
    public static (double Ap, double Bp)? ColumnSides(Member column, double rotation = 0)
    {
        if (column.Section.Bounds is not { } r)
            return null;
        if (Codes.Concrete.ConcreteMemberDesigner.CircleOf(column) is { } diameter)
            return (diameter, diameter);
        var axes = column.LocalAxes();
        var (ey, ez) = (new Vector3(axes[1, 0], axes[1, 1], axes[1, 2]), new Vector3(axes[2, 0], axes[2, 1], axes[2, 2]));
        var (ua, ub) = (new Vector3(Math.Cos(rotation), Math.Sin(rotation), 0), new Vector3(-Math.Sin(rotation), Math.Cos(rotation), 0));
        double Along(Vector3 u) => Math.Round(Math.Abs(Vector3.Dot(u, ey)) * (r.YMax - r.YMin) + Math.Abs(Vector3.Dot(u, ez)) * (r.ZMax - r.ZMin), 6);
        return (Along(ua), Along(ub));
    }

    /// <summary>
    /// Pilar que muda de seção leva junto as medidas dele na sapata, quando elas eram as da seção antiga (as digitadas à
    /// mão ficam). Sem isso, trocar o pilar por um maior deixava a sapata conferindo as bielas com o pilar antigo
    /// (revisão do galpão, 25/12).
    /// </summary>
    private static ModelDocument FoundationsFollowColumns(ModelDocument before, ModelDocument after)
    {
        if (after.Foundations.IsEmpty)
            return after;
        var foundations = after.Foundations;
        for (var i = 0; i < foundations.Count; i++)
        {
            var f = foundations[i];
            var columns = f.Columns.Select(c =>
            {
                var changed = after.Members.Values.FirstOrDefault(m => (m.Start.Id == c.Node || m.End.Id == c.Node)
                    && before.Members.TryGetValue(m.Id, out var old) && old.Section != m.Section);
                if (changed is null || ColumnSides(before.Members[changed.Id], f.Rotation) is not { } was || ColumnSides(changed, f.Rotation) is not { } now
                    || Math.Abs(was.Ap - c.Ap) > 1e-6 || Math.Abs(was.Bp - c.Bp) > 1e-6)
                    return c;
                return c with { Ap = now.Ap, Bp = now.Bp };
            }).ToList();
            if (!columns.SequenceEqual(f.Columns))
                foundations = foundations.SetItem(i, f with { Columns = columns });
        }

        return foundations == after.Foundations ? after : after with { Foundations = foundations };
    }

    /// <summary>Troca a carga de posição <paramref name="index"/> no caso (mesma referência de elemento).</summary>
    public static EditCommand SetLoad(int caseKey, int index, object load) =>
        new("edit.setLoad", d => UpdateCase(d, caseKey, c => index >= 0 && index < c.Loads.Count && !Equals(c.Loads[index], load)
            ? c with { Loads = c.Loads.SetItem(index, load) }
            : c));

    /// <summary>Apaga cargas do caso pelas posições.</summary>
    public static EditCommand DeleteLoads(int caseKey, IReadOnlyCollection<int> indices) =>
        new("edit.deleteLoads", d => UpdateCase(d, caseKey, c =>
        {
            var keep = c.Loads.Where((_, i) => !indices.Contains(i)).ToImmutableList();
            return keep.Count == c.Loads.Count ? c : c with { Loads = keep };
        }), indices.Count);

    // Casos de carga

    /// <summary>Caso novo, vazio, com a natureza dada.</summary>
    public static EditCommand AddLoadCase(string name, LoadNature nature = LoadNature.Unspecified) =>
        new("edit.addLoadCase", d => d with
        {
            LoadCases = d.LoadCases.Add(new LoadCaseEntry(d.NextLoadCaseKey, name, false, 1.0, ImmutableList<object>.Empty) { Nature = nature }),
            NextLoadCaseKey = d.NextLoadCaseKey + 1,
        }, name);

    /// <summary>Muda um caso (nome, natureza, classes, peso próprio); as cargas ficam.</summary>
    public static EditCommand UpdateLoadCase(int key, Func<LoadCaseEntry, LoadCaseEntry> change) =>
        new("edit.setLoadCase", d => UpdateCase(d, key, c => change(c) with { Key = c.Key, Loads = c.Loads }));

    /// <summary>
    /// Apaga o caso e as referências a ele: termos das combinações (as que ficarem sem termo somem), grupos e
    /// imperfeições que tinham o caso como origem.
    /// </summary>
    public static EditCommand DeleteLoadCase(int key) =>
        new("edit.deleteLoadCase", d =>
        {
            if (d.LoadCases.All(c => c.Key != key))
                return d;
            return d with
            {
                LoadCases = d.LoadCases.Where(c => c.Key != key)
                    .Select(c => c.Imperfection?.SourceKey == key ? c with { Imperfection = null } : c).ToImmutableList(),
                Combinations = d.Combinations.Select(c => c with { Terms = c.Terms.Where(t => t.CaseKey != key).ToImmutableArray() })
                    .Where(c => c.Terms.Length > 0).ToImmutableList(),
                LoadGroups = d.LoadGroups.Select(g => g with { CaseKeys = g.CaseKeys.Where(k => k != key).ToImmutableArray() })
                    .Where(g => g.CaseKeys.Length > 0).ToImmutableList(),
            };
        });

    // Combinações

    public static EditCommand AddCombination(string name, ImmutableArray<CombinationTerm> terms) =>
        new("edit.addCombination", d => d with { Combinations = d.Combinations.Add(new CombinationEntry(name, terms)) }, name);

    /// <summary>Troca a combinação de posição <paramref name="index"/>. Editada, passa a ser do usuário.</summary>
    public static EditCommand SetCombination(int index, string name, ImmutableArray<CombinationTerm> terms) =>
        new("edit.setCombination", d =>
        {
            if (index < 0 || index >= d.Combinations.Count)
                return d;
            var c = d.Combinations[index];
            if (c.Name == name && c.Terms.SequenceEqual(terms))
                return d;
            return d with { Combinations = d.Combinations.SetItem(index, new CombinationEntry(name, terms)) };
        }, name);

    public static EditCommand DeleteCombinations(IReadOnlyCollection<int> indices) =>
        new("edit.deleteCombinations", d =>
        {
            var keep = d.Combinations.Where((_, i) => !indices.Contains(i)).ToImmutableList();
            return keep.Count == d.Combinations.Count ? d : d with { Combinations = keep };
        }, indices.Count);

    /// <summary>Troca as combinações geradas pela norma pelas novas; as do usuário ficam.</summary>
    public static EditCommand ReplaceGenerated(IReadOnlyList<CombinationEntry> generated) =>
        new("edit.generateCombinations", d => d with
        {
            Combinations = d.Combinations.Where(c => c.Kind == CombinationKind.User).Concat(generated).ToImmutableList(),
        }, generated.Count);

    private static ModelDocument UpdateCase(ModelDocument d, int key, Func<LoadCaseEntry, LoadCaseEntry> change)
    {
        var i = d.LoadCases.FindIndex(c => c.Key == key);
        if (i < 0)
            return d;
        var c = d.LoadCases[i];
        var n = change(c);
        return Equals(n, c) ? d : d with { LoadCases = d.LoadCases.SetItem(i, n) };
    }

    // Texto das combinações

    /// <summary>Nome curto do caso, para escrever combinações: o texto antes do primeiro espaço ou travessão.</summary>
    public static string ShortName(string name)
    {
        var t = name.Trim();
        var cut = t.IndexOfAny([' ', '—', '–']);
        return cut > 0 ? t[..cut] : t;
    }

    /// <summary>
    /// Combinação em texto, como "1,25 G + 1,5 Q" (vírgula decimal no português). Quando dois casos têm o mesmo nome curto
    /// (os oito "Vento"), vai o nome inteiro: o texto volta a ser lido na edição e não pode cair em outro caso.
    /// </summary>
    public static string FormatTerms(IEnumerable<CombinationTerm> terms, IReadOnlyList<LoadCaseEntry> cases, CultureInfo culture)
    {
        var shared = cases.GroupBy(c => ShortName(c.Name), StringComparer.OrdinalIgnoreCase).Where(g => g.Count() > 1).Select(g => g.Key)
            .ToHashSet(StringComparer.OrdinalIgnoreCase);
        var parts = terms.Select(t =>
        {
            var name = cases.FirstOrDefault(c => c.Key == t.CaseKey) is not { } c ? "?" : shared.Contains(ShortName(c.Name)) ? c.Name.Trim() : ShortName(c.Name);
            return $"{t.Factor.ToString("0.###", culture)} {name}";
        });
        return string.Join(" + ", parts);
    }

    [GeneratedRegex(@"^\s*([+-]?\s*\d+(?:[.,]\d+)?)?\s*[·*×x]?\s*(.+?)\s*$", RegexOptions.IgnoreCase)]
    private static partial Regex TermPattern();

    /// <summary>
    /// Lê "1,25 G + 1,5 Q" (fator opcional, padrão 1; aceita ·, * e ×; termos separados por +). O caso é achado pelo
    /// nome inteiro ou pelo nome curto, se só um caso o tem, sem diferenciar maiúsculas. O nome inteiro pode ter um +
    /// ("Vento 0° Cpi +0.2"). Devolve o erro (o termo não entendido) se houver.
    /// </summary>
    public static (ImmutableArray<CombinationTerm> Terms, string? Error) ParseTerms(string text, IReadOnlyList<LoadCaseEntry> cases)
    {
        var list = ImmutableArray.CreateBuilder<CombinationTerm>();
        var pieces = (text ?? "").Split('+', StringSplitOptions.RemoveEmptyEntries);
        for (var i = 0; i < pieces.Length; i++)
        {
            // O trecho mais comprido que dá um caso: o + que faz parte do nome não separa termos.
            CombinationTerm? found = null;
            for (var end = pieces.Length; found is null && end > i; end--)
            {
                found = ParseTerm(string.Join('+', pieces[i..end]), cases);
                if (found is not null)
                    i = end - 1;
            }

            if (found is not { } term)
            {
                if (string.IsNullOrWhiteSpace(pieces[i]))
                    continue;
                return ([], pieces[i].Trim());
            }

            list.Add(term);
        }

        return list.Count == 0 ? ([], text) : (list.ToImmutable(), null);
    }

    private static CombinationTerm? ParseTerm(string text, IReadOnlyList<LoadCaseEntry> cases)
    {
        var m = TermPattern().Match(text);
        var factor = 1.0;
        if (!m.Success || (m.Groups[1].Success
            && !double.TryParse(m.Groups[1].Value.Replace(" ", "").Replace(',', '.'), NumberStyles.Float, CultureInfo.InvariantCulture, out factor)))
            return null;
        var reference = m.Groups[2].Value;
        var c = cases.FirstOrDefault(x => string.Equals(x.Name.Trim(), reference, StringComparison.OrdinalIgnoreCase));
        if (c is null)
        {
            var named = cases.Where(x => string.Equals(ShortName(x.Name), reference, StringComparison.OrdinalIgnoreCase)).Take(2).ToList();
            c = named.Count == 1 ? named[0] : null;
        }

        return c is null ? null : new CombinationTerm(c.Key, factor);
    }
}
