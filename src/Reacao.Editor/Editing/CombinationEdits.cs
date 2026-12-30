using System.Collections.Immutable;
using Reacao.Codes;
using Reacao.Codes.Concrete;
using Reacao.Codes.Nbr;
using Reacao.Core.Model;
using Reacao.Editor.Document;

namespace Reacao.Editor.Editing;

/// <summary>Combinações da NBR 8681:2025 a partir dos casos e critérios do documento (os padrões da norma se não houver).</summary>
public static class CombinationEdits
{
    /// <summary>
    /// O que o botão Gerar faz, num passo do desfazer: refaz os casos da sobrecarga alternada (<see cref="Arrange"/>) e troca as
    /// combinações geradas; as do usuário ficam. <c>Edit</c> nulo quando a norma acusou erro ou não saiu combinação.
    /// </summary>
    public static (EditCommand? Edit, int Count, int Arrangements, IReadOnlyList<string> Notes, bool Failed) Generate(ModelDocument d)
    {
        var arranged = Arrange(d);
        var (entries, notes, failed) = Nbr8681(arranged);
        return failed || entries.Count == 0 ? (null, 0, 0, notes, failed)
            : (new EditCommand("edit.generateCombinations", x => PropertyEdits.ReplaceGenerated(entries).Apply(ReferenceEquals(x, d) ? arranged : Arrange(x)), entries.Count),
                entries.Count, PartialKeys(arranged).Count, notes, false);
    }

    /// <summary>Casos dos arranjos parciais da sobrecarga (<see cref="LoadGroup.IsArrangement"/>), pela chave.</summary>
    public static IReadOnlySet<int> PartialKeys(ModelDocument d) =>
        d.LoadGroups.Where(g => LoadGroup.IsArrangementName(g.Name, g.Relation)).SelectMany(g => g.CaseKeys.Skip(1)).ToHashSet();

    /// <summary>
    /// Os casos dos arranjos gravados não batem mais com as cargas, a geometria ou o critério de agora. Falso sem arranjos: quem os
    /// cria é a geração das combinações.
    /// </summary>
    public static bool ArrangementsAreStale(ModelDocument d) => PartialKeys(d).Count > 0 && !ReferenceEquals(Arrange(d), d);

    /// <summary>
    /// Casos da sobrecarga alternada entre vãos (<see cref="LiveLoadArrangements"/>): cria, atualiza no lugar (a chave fica) ou apaga
    /// os arranjos parciais de cada sobrecarga, num grupo com ela. O mesmo documento quando nada muda.
    /// </summary>
    public static ModelDocument Arrange(ModelDocument d)
    {
        var old = d.LoadGroups.Where(g => LoadGroup.IsArrangementName(g.Name, g.Relation) && g.CaseKeys.Length > 0).ToDictionary(g => g.CaseKeys[0], g => g.CaseKeys);
        var partials = PartialKeys(d);
        var clean = partials.Count == 0 && old.Count == 0 ? d : d with
        {
            LoadCases = d.LoadCases.RemoveAll(c => partials.Contains(c.Key)),
            LoadGroups = d.LoadGroups.RemoveAll(g => LoadGroup.IsArrangementName(g.Name, g.Relation)),
            Combinations = [],
        };
        var model = ModelBridge.ToModel(clean with { Combinations = [] });
        var mode = (model.Criteria ?? Codes.Nbr.Nbr8681.Edition2025.NewCriteria()).Option(Codes.Nbr.Nbr8681.OptionKeys.Arrangement, "norma");
        var arrangements = mode == "nao" ? [] : LiveLoadArrangements.Of(model, mode == "sempre");
        var next = d;
        var used = new HashSet<int>();
        var groups = new List<LoadGroupEntry>();
        for (var i = 0; i < clean.LoadCases.Count && arrangements.Count > 0; i++)
        {
            var source = clean.LoadCases[i];
            if (!LiveLoadArrangements.CanArrange(model, model.LoadCases[i]))
                continue;
            var loads = arrangements.Select(a => source.Loads.SelectMany(a.Keep).ToImmutableList()).ToList();
            if (loads.All(l => l.SequenceEqual(source.Loads)))
                continue;
            var before = old.GetValueOrDefault(source.Key, []);
            var keys = ImmutableArray.CreateBuilder<int>();
            keys.Add(source.Key);
            for (var k = 0; k < loads.Count; k++)
            {
                var entry = source with
                {
                    Name = $"{source.Name} (arranjo {k + 1})", IncludeSelfWeight = false, Loads = loads[k], Color = null,
                    Description = $"{source.Name}: {arrangements[k].Description} (NBR 6118, 14.6.6.3). Gerado com as combinações.",
                };
                var at = k + 1 < before.Length ? next.LoadCases.FindIndex(c => c.Key == before[k + 1]) : -1;
                if (at < 0)
                {
                    entry = entry with { Key = next.NextLoadCaseKey };
                    next = next with { LoadCases = next.LoadCases.Add(entry), NextLoadCaseKey = next.NextLoadCaseKey + 1 };
                }
                else
                {
                    entry = entry with { Key = before[k + 1] };
                    if (!Same(next.LoadCases[at], entry))
                        next = next with { LoadCases = next.LoadCases.SetItem(at, entry) };
                }

                keys.Add(entry.Key);
                used.Add(entry.Key);
            }

            groups.Add(new LoadGroupEntry(LoadGroup.ArrangementPrefix + source.Name, LoadGroupRelation.Alternative, keys.ToImmutable()));
        }

        foreach (var key in partials.Where(k => !used.Contains(k)))
            next = PropertyEdits.DeleteLoadCase(key).Apply(next);
        var kept = next.LoadGroups.Where(g => LoadGroup.IsArrangementName(g.Name, g.Relation)).ToList();
        return kept.Count == groups.Count && kept.Zip(groups).All(p => p.First.Name == p.Second.Name && p.First.CaseKeys.SequenceEqual(p.Second.CaseKeys)) ? next
            : next with { LoadGroups = next.LoadGroups.RemoveAll(g => LoadGroup.IsArrangementName(g.Name, g.Relation)).AddRange(groups) };
    }

    // Pelos valores e pelos números: a carga guarda o objeto da barra, que muda a cada edição dela, e a ordem muda ao reabrir o arquivo.
    private static bool Same(LoadCaseEntry a, LoadCaseEntry b)
    {
        static string Text(object load) => load switch
        {
            MemberUniformLoad l => FormattableString.Invariant($"U{l.Member.Id}:{l.Direction}:{l.Value:R}:{l.Projected}"),
            MemberDistributedLoad l => FormattableString.Invariant($"D{l.Member.Id}:{l.Direction}:{l.StartValue:R}:{l.EndValue:R}:{l.StartPosition:R}:{l.EndPosition:R}:{l.Projected}"),
            MemberPointLoad l => FormattableString.Invariant($"P{l.Member.Id}:{l.Direction}:{l.Value:R}:{l.Position:R}"),
            MemberPointMoment l => FormattableString.Invariant($"M{l.Member.Id}:{l.Direction}:{l.Value:R}:{l.Position:R}"),
            NodalLoad l => FormattableString.Invariant($"N{l.Node.Id}:{l.Fx:R}:{l.Fy:R}:{l.Fz:R}:{l.Mx:R}:{l.My:R}:{l.Mz:R}"),
            _ => load.ToString() ?? "",
        };
        return a with { Loads = b.Loads } == b && a.Loads.Count == b.Loads.Count
            && a.Loads.Select(Text).Order(StringComparer.Ordinal).SequenceEqual(b.Loads.Select(Text).Order(StringComparer.Ordinal), StringComparer.Ordinal);
    }

    /// <summary>
    /// Combinações geradas e as observações da norma; <c>Failed</c> quando a norma acusou erro (as observações dizem qual).
    /// Casos sem natureza ficam de fora, como no botão Gerar da tabela.
    /// </summary>
    public static (IReadOnlyList<CombinationEntry> Entries, IReadOnlyList<string> Notes, bool Failed) Nbr8681(ModelDocument d)
    {
        var model = ModelBridge.ToModel(d);
        var rules = Codes.Nbr.Nbr8681.Edition2025;
        var set = rules.Generate(model, model.Criteria ?? rules.NewCriteria());
        // O erro primeiro: atrás dos avisos de um caso por vez, o corte de 6 escondia o motivo da falha.
        var notes = set.Issues.OrderByDescending(i => i.Kind == CriteriaIssueKind.Error).Select(i => i.Message).Distinct().Take(6).ToList();
        if (set.HasErrors)
            return ([], notes, true);
        var keys = d.LoadCases.Select(c => c.Key).ToList();
        var index = new Dictionary<LoadCase, int>(ReferenceEqualityComparer.Instance);
        for (var i = 0; i < model.LoadCases.Count; i++)
            index[model.LoadCases[i]] = i;
        return (set.Combinations.Select(g => new CombinationEntry(g.Name,
                g.Terms.Select(t => new CombinationTerm(keys[index[t.Case]], t.Factor)).ToImmutableArray())
            { Kind = g.Kind, Description = g.Description }).ToList(), notes, false);
    }
}
