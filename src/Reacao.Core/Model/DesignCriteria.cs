namespace Reacao.Core.Model;

/// <summary>
/// Critério de projeto por material e tipo de barra (formato 14, ADR 0058; proposta
/// <c>docs/interface/criterios-por-tipo.md</c>): os valores que as barras ligadas a ele herdam. O tipo da barra é o
/// <see cref="MemberDesign.Role"/> de <paramref name="Design"/>.
/// </summary>
/// <param name="Name">Nome, único no modelo sem diferenciar maiúsculas (por exemplo "Aço, viga" ou "Viga de cobertura").</param>
/// <param name="Material">Material a que o critério se aplica.</param>
/// <param name="Design">Valores herdados. Não leva posições de travamento, que são da barra.</param>
public sealed record DesignCriterion(string Name, MaterialKind Material, MemberDesign Design)
{
    /// <summary>
    /// Campos da norma do material que não estão em <see cref="MemberDesign"/> (por exemplo agressividade e cobrimento
    /// da NBR 6118), pela chave que a frente de Normas define; nulo quando não há.
    /// </summary>
    public IReadOnlyDictionary<string, string>? Options { get; init; }

    // Igualdade pelo conteúdo das opções (o record compararia o dicionário por referência).
    public bool Equals(DesignCriterion? other) =>
        other is not null && Name == other.Name && Material == other.Material && Design == other.Design
        && CriterionLink.SameOptions(Options, other.Options);

    public override int GetHashCode() => HashCode.Combine(Name, Material, Design, Options?.Count ?? -1);

    /// <summary>Problemas do critério (vazio quando está certo).</summary>
    public IReadOnlyList<string> Validate()
    {
        var errors = new List<string>();
        if (string.IsNullOrWhiteSpace(Name))
            errors.Add("O critério de projeto precisa de nome.");
        if (Design is null)
        {
            errors.Add($"Critério \"{Name}\": faltam os valores.");
            return errors;
        }

        if (Design.LateralBuckling?.Top?.BracePositions is { Count: > 0 } || Design.LateralBuckling?.Bottom?.BracePositions is { Count: > 0 })
            errors.Add($"Critério \"{Name}\": as posições dos travamentos são da barra; no critério, use o Lb.");
        errors.AddRange(Design.Validate(double.PositiveInfinity).Select(e => $"Critério \"{Name}\": {e}"));
        return errors;
    }
}

/// <summary>
/// Ligação da barra a um critério de projeto (formato 14, ADR 0058). A barra herda os valores do critério, menos os
/// campos de <see cref="Own"/>, que vêm do <see cref="Member.Design"/> da própria barra ("só nesta barra").
/// </summary>
/// <param name="Name">Nome do critério.</param>
public sealed record CriterionLink(string Name)
{
    /// <summary>Campos de <see cref="MemberDesign"/> que são da barra (nomes de <see cref="MemberDesign.Fields"/>); nulo = nenhum.</summary>
    public IReadOnlyList<string>? Own { get; init; }

    /// <summary>Opções da norma só desta barra, por cima das do critério; nulo quando não há.</summary>
    public IReadOnlyDictionary<string, string>? Options { get; init; }

    public bool Equals(CriterionLink? other) =>
        other is not null && string.Equals(Name, other.Name, StringComparison.OrdinalIgnoreCase)
        && (Own ?? Array.Empty<string>()).SequenceEqual(other.Own ?? Array.Empty<string>()) && SameOptions(Options, other.Options);

    public override int GetHashCode() => HashCode.Combine(Name.ToUpperInvariant(), Own?.Count ?? 0, Options?.Count ?? -1);

    internal static bool SameOptions(IReadOnlyDictionary<string, string>? a, IReadOnlyDictionary<string, string>? b) =>
        ReferenceEquals(a, b) || ((a?.Count ?? 0) == 0 && (b?.Count ?? 0) == 0)
        || (a is not null && b is not null && a.Count == b.Count && a.All(kv => b.TryGetValue(kv.Key, out var v) && v == kv.Value));
}
