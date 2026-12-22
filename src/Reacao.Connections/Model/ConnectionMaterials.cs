using Reacao.Catalogs.Materials;
using Reacao.Codes.Nbr;

namespace Reacao.Connections.Model;

/// <summary>Os materiais da ligação pelos nomes que o modelo guarda (ADR 0160).</summary>
public static class ConnectionMaterials
{
    /// <summary>Materiais de parafuso de 6.3 (Tabela A.3 da NBR 8800:2024).</summary>
    public static IReadOnlyList<BoltMaterial> Bolts { get; } = new[]
    {
        BoltMaterial.A307, BoltMaterial.Iso46, BoltMaterial.A325, BoltMaterial.Iso88, BoltMaterial.A490, BoltMaterial.Iso109,
    };

    /// <summary>
    /// Material de parafuso pelo nome, ignorando maiúsculas. Aceita também os nomes antigos "ASTM A325" e "ASTM A490",
    /// que a ASTM F3125 substituiu e que arquivos anteriores (como o exemplo completo) ainda gravam.
    /// </summary>
    public static BoltMaterial Bolt(string name) =>
        Bolts.FirstOrDefault(b => string.Equals(b.Name, name.Trim(), StringComparison.OrdinalIgnoreCase))
        ?? Bolts.FirstOrDefault(b => string.Equals(b.Name.Replace("F3125 ", "", StringComparison.Ordinal), name.Trim(), StringComparison.OrdinalIgnoreCase))
        ?? throw new ArgumentException($"Parafuso \"{name}\" fora da lista ({string.Join(", ", Bolts.Select(b => b.Name))}).");

    /// <summary>Aço do catálogo pelo nome, já nas tensões que as verificações de 6.x usam.</summary>
    public static Codes.Nbr.SteelGrade Steel(string name)
    {
        var g = SteelGrades.Find(name) ?? throw new ArgumentException($"Aço \"{name}\" fora do catálogo.");
        return new Codes.Nbr.SteelGrade(g.Fy, g.Fu, g.ElasticModulus, g.ShearModulus);
    }
}
