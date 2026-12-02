namespace Reacao.Core.Model;

/// <summary>Nível do perfil de critérios: quanto o usuário pode mexer no que a norma define.</summary>
public enum CriteriaLevel
{
    /// <summary>Básico: escolhe a norma e poucas opções gerais (tipo de edificação, uso, material da estrutura). O resto é o padrão da norma.</summary>
    Basic,

    /// <summary>Avançado: além do básico, classifica cada caso e escolhe as opções de geração das combinações. Os coeficientes continuam os da norma.</summary>
    Advanced,

    /// <summary>Especialista: pode trocar o valor de qualquer coeficiente. Cada troca é registrada como desvio da norma.</summary>
    Expert,
}

/// <summary>
/// Valor de coeficiente trocado pelo usuário no nível especialista.
/// </summary>
/// <param name="Key">Chave do coeficiente, definida pela norma (por exemplo <c>gamma:pp-metalica:normal:desfavoravel</c> ou <c>psi0:vento</c>).</param>
/// <param name="Value">Valor adotado.</param>
/// <param name="Justification">Justificativa do desvio; vai para o memorial.</param>
public sealed record CoefficientOverride(string Key, double Value, string Justification = "");

/// <summary>
/// Critérios de projeto guardados no modelo e no arquivo <c>.reacao</c>: a norma de ações, o nível do perfil, as
/// opções e os coeficientes trocados. O núcleo só guarda; quem interpreta é a norma em <c>Reacao.Codes</c>.
/// </summary>
public sealed class ProjectCriteria
{
    /// <summary>Identificador da norma de ações e combinações (por exemplo <c>NBR8681:2025</c>).</summary>
    public string Code { get; set; } = string.Empty;

    /// <summary>Nível do perfil.</summary>
    public CriteriaLevel Level { get; set; } = CriteriaLevel.Basic;

    /// <summary>Opções da norma, por chave. As chaves e os valores aceitos são documentados por cada norma.</summary>
    public IDictionary<string, string> Options { get; } = new SortedDictionary<string, string>(StringComparer.Ordinal);

    /// <summary>Coeficientes trocados (nível especialista).</summary>
    public IList<CoefficientOverride> Overrides { get; } = new List<CoefficientOverride>();

    /// <summary>Valor de uma opção, ou <paramref name="fallback"/> quando não foi informada.</summary>
    public string Option(string key, string fallback) => Options.TryGetValue(key, out var v) && v.Length > 0 ? v : fallback;
}
