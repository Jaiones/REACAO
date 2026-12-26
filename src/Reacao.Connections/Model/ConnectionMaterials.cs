using Reacao.Catalogs.Materials;
using Reacao.Codes.Nbr;
using Reacao.Core.Model;

namespace Reacao.Connections.Model;

/// <summary>
/// Aço de uma peça da ligação: o material da barra (com o f_y e o f_u que o usuário digitou) ou, nas chapas e
/// chumbadores, só o nome do catálogo que a ligação grava.
/// </summary>
public readonly record struct ConnectionSteel(string Name, Material? Material = null)
{
    public static implicit operator ConnectionSteel(string name) => new(name);

    public static implicit operator ConnectionSteel(Material material) => new(material.Name, material);
}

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
        // "A325", "a490", "8.8": o fim do nome, quando só um parafuso da lista termina assim
        ?? (Bolts.Where(b => b.Name.EndsWith(" " + name.Trim(), StringComparison.OrdinalIgnoreCase)).ToList() is [var only] ? only : null)
        ?? throw new ArgumentException($"Parafuso \"{name}\" fora da lista ({string.Join(", ", Bolts.Select(b => b.Name))}).");

    /// <summary>O aço, já nas tensões que as verificações de 6.x usam: o da barra pelo material dela, o da chapa pelo catálogo.</summary>
    public static Codes.Nbr.SteelGrade Steel(ConnectionSteel steel)
    {
        if (steel.Material is { Kind: not (MaterialKind.Steel or MaterialKind.Unspecified) })
        {
            throw new ArgumentException($"O material \"{steel.Name}\" não é aço.");
        }

        var g = (steel.Material is { } m ? SteelGrades.Of(m) : SteelGrades.Find(steel.Name))
            ?? throw new ArgumentException($"Aço \"{steel.Name}\" fora do catálogo{(steel.Material is null ? "" : " e sem f_y e f_u no material")}.");
        return new Codes.Nbr.SteelGrade(g.Fy, g.Fu, g.ElasticModulus, g.ShearModulus);
    }
}
