using Reacao.Core.Model;
using Reacao.Editor.Document;

namespace Reacao.Editor.Editing;

/// <summary>
/// Configurações do concreto do projeto (janela do módulo Concreto): uma chave <c>concrete.*</c> gravada em todos os
/// critérios de concreto de uma vez, para o concreto se configurar separado do aço. Cada mudança é um passo do desfazer.
/// </summary>
public static class ConcreteSettingsEdits
{
    /// <summary>Critério de concreto moldado no local ou pré-moldado.</summary>
    public static bool IsConcrete(DesignCriterion c) => c.Material is MaterialKind.CastInPlaceConcrete or MaterialKind.PrecastConcrete;

    /// <summary>Critérios de concreto do documento.</summary>
    public static IReadOnlyList<DesignCriterion> Criteria(ModelDocument d) => d.DesignCriteria.Where(IsConcrete).ToList();

    /// <summary>
    /// Valor comum da chave nos critérios de concreto; nulo quando nenhum a define. Se diferem, vale o do primeiro (a
    /// janela regrava todos ao mudar).
    /// </summary>
    public static string? Value(ModelDocument d, string key) =>
        Criteria(d).Select(c => c.Options is { } o && o.TryGetValue(key, out var v) ? v : null).FirstOrDefault(v => v is not null);

    /// <summary>Grava (ou apaga, com valor vazio) as chaves em todos os critérios de concreto, num passo só.</summary>
    public static EditCommand SetOptions(IReadOnlyDictionary<string, string?> values) =>
        new("edit.concreteOptions", d =>
        {
            var list = d.DesignCriteria;
            foreach (var c in d.DesignCriteria.Where(IsConcrete))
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
