using System.Collections.Immutable;
using Reacao.Codes;
using Reacao.Codes.Nbr;
using Reacao.Core.Model;
using Reacao.Editor.Document;

namespace Reacao.Editor.Editing;

/// <summary>Combinações da NBR 8681:2025 a partir dos casos e critérios do documento (os padrões da norma se não houver).</summary>
public static class CombinationEdits
{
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
