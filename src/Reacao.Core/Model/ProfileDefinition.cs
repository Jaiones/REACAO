namespace Reacao.Core.Model;

/// <summary>
/// Perfil cadastrado pelo usuário e levado no arquivo (formato 37, ADR 0261), para que o modelo verifique e troque os
/// perfis em outro computador. Mesmos dados do catálogo JSON do usuário; o Editor converte de e para o cadastro.
/// </summary>
/// <param name="Designation">Designação, a mesma das seções que usam o perfil.</param>
/// <param name="Shape">Chave do formato no catálogo (família).</param>
/// <param name="Dimensions">Cotas em milímetros, com os nomes do catálogo (d, bf, tw, tf, b, t...).</param>
/// <param name="Material">"aco", "aluminio", "madeira" ou "concreto", como no catálogo.</param>
/// <param name="TimberClass">Classe da madeira (D20 a D60); só na madeira.</param>
public sealed record ProfileDefinition(string Designation, string Shape, IReadOnlyDictionary<string, double> Dimensions,
    string Material = "aco", string? TimberClass = null)
{
    public static readonly IReadOnlyList<string> Materials = ["aco", "aluminio", "madeira", "concreto"];

    // Igualdade pelo conteúdo das cotas (o record compararia o dicionário por referência).
    public bool Equals(ProfileDefinition? other) =>
        other is not null && Designation == other.Designation && Shape == other.Shape && Material == other.Material
        && TimberClass == other.TimberClass && Dimensions.Count == other.Dimensions.Count
        && Dimensions.All(kv => other.Dimensions.TryGetValue(kv.Key, out var v) && v.Equals(kv.Value));

    public override int GetHashCode() => HashCode.Combine(Designation, Shape, Material, TimberClass, Dimensions.Count);

    /// <summary>Problemas nos valores (vazio quando estão certos).</summary>
    public IReadOnlyList<string> Validate()
    {
        var errors = new List<string>();
        var name = $"Perfil do usuário \"{Designation}\"";
        if (string.IsNullOrWhiteSpace(Designation))
            errors.Add("Perfil do usuário sem designação.");
        if (string.IsNullOrWhiteSpace(Shape))
            errors.Add($"{name}: falta o formato.");
        if (Dimensions is null || Dimensions.Count == 0)
            errors.Add($"{name}: faltam as cotas.");
        else if (Dimensions.FirstOrDefault(kv => !(kv.Value > 0 && double.IsFinite(kv.Value))) is { Key: not null } bad)
            errors.Add($"{name}: a cota {bad.Key} precisa ser maior que zero.");
        if (!Materials.Contains(Material))
            errors.Add($"{name}: material \"{Material}\" desconhecido (aco, aluminio, madeira ou concreto).");
        if (TimberClass is not null && Material != "madeira")
            errors.Add($"{name}: a classe da madeira só vale para perfil de madeira.");
        return errors;
    }
}
