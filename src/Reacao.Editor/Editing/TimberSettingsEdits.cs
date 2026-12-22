using Reacao.Core.Model;
using Reacao.Editor.Document;

namespace Reacao.Editor.Editing;

/// <summary>
/// Opções da madeira do projeto (página Madeira da Configuração): uma chave <c>timber.*</c> gravada em todos os critérios
/// de madeira de uma vez, como o <see cref="ConcreteSettingsEdits"/> faz no concreto. Cada mudança é um passo do desfazer.
/// </summary>
public static class TimberSettingsEdits
{
    public static bool IsTimber(DesignCriterion c) => c.Material == MaterialKind.Timber;

    /// <summary>Critérios de madeira do documento.</summary>
    public static IReadOnlyList<DesignCriterion> Criteria(ModelDocument d) => d.DesignCriteria.Where(IsTimber).ToList();

    /// <summary>Valor da chave no primeiro critério de madeira que a define; nulo quando nenhum define.</summary>
    public static string? Value(ModelDocument d, string key) =>
        Criteria(d).Select(c => c.Options is { } o && o.TryGetValue(key, out var v) ? v : null).FirstOrDefault(v => v is not null);

    /// <summary>Grava (ou apaga, com valor vazio) as chaves em todos os critérios de madeira, num passo só.</summary>
    public static EditCommand SetOptions(IReadOnlyDictionary<string, string?> values) =>
        new("edit.timberOptions", d =>
        {
            var list = d.DesignCriteria;
            foreach (var c in d.DesignCriteria.Where(IsTimber))
            {
                var options = new Dictionary<string, string>(c.Options ?? new Dictionary<string, string>(), StringComparer.Ordinal);
                foreach (var (key, value) in values)
                {
                    if (string.IsNullOrWhiteSpace(value))
                        options.Remove(key);
                    else
                        options[key] = value.Trim();
                }

                var next = c with { Options = options.Count == 0 ? null : options };
                if (!next.Equals(c))
                    list = list.Replace(c, next);
            }

            return list == d.DesignCriteria ? d : d with { DesignCriteria = list };
        }, values.Count);
}
