using Reacao.Core.Model;
using Reacao.Editor.Document;

namespace Reacao.Editor.Editing;

/// <summary>
/// Materiais do modelo (item 2 da avaliação de 03/12, ADR 0027): o tipo do material (formato 6, ADR 0049) decide a
/// linha do γg do peso próprio. Trocar o tipo troca o material em todas as barras, cascas e sólidos que o usam.
/// </summary>
public static class MaterialEdits
{
    /// <summary>Quantos elementos usam o material (barras, cascas, sólidos).</summary>
    public static (int Members, int Shells, int Solids) Usage(ModelDocument d, Material material) =>
        (d.Members.Values.Count(m => m.Material == material),
         d.Shells.Values.Count(s => s.Material == material),
         d.Solids.Values.Count(s => s.Material == material));

    /// <summary>Tipo provável pelo nome e pelo peso, para sugerir quando o material está sem tipo.</summary>
    public static MaterialKind Suggest(Material m)
    {
        var n = m.Name.ToUpperInvariant();
        if (n.StartsWith('C') && n.Length <= 4 && n.Skip(1).All(char.IsDigit))
            return MaterialKind.CastInPlaceConcrete;
        if (n.Contains("ASTM") || n.Contains("AÇO") || n.Contains("ACO") || n.StartsWith("MR") || n.StartsWith("AR") || n.StartsWith("BR") || n.StartsWith("ZAR")
            || n.Contains("A36") || n.Contains("A572") || n.Contains("STEEL"))
            return MaterialKind.Steel;
        return MaterialKind.Unspecified;
    }

    /// <summary>Troca o tipo do material em todo o modelo (um passo do desfazer).</summary>
    public static EditCommand SetKind(Material material, MaterialKind kind) =>
        new("edit.materialKind", d => material.Kind == kind ? d : Replace(d, material, material with { Kind = kind }), material.Name);

    /// <summary>
    /// Resistências do material em todo o modelo (formatos 37 e 48, um passo do desfazer): f_y e f_u do aço ou alumínio,
    /// f_ck do concreto (f_c0,k da madeira) em kN/m² e a classe ("C30"); nulo = a norma acha pelo nome.
    /// </summary>
    public static EditCommand SetStrength(Material material, double? fy, double? fu, double? fck, string? grade) =>
        new("edit.materialStrength", d =>
        {
            var replacement = material with { Fy = fy, Fu = fu, Fck = fck, Grade = string.IsNullOrWhiteSpace(grade) ? null : grade.Trim() };
            return replacement == material ? d : Replace(d, material, replacement);
        }, material.Name);

    private static ModelDocument Replace(ModelDocument d, Material material, Material replacement)
    {
        var members = d.Members;
        foreach (var m in d.Members.Values.Where(m => m.Material == material))
            members = members.SetItem(m.Id, m.With(material: replacement));
        var shells = d.Shells;
        foreach (var s in d.Shells.Values.Where(s => s.Material == material))
            shells = shells.SetItem(s.Id, s.WithMaterial(replacement));
        var solids = d.Solids;
        foreach (var s in d.Solids.Values.Where(s => s.Material == material))
            solids = solids.SetItem(s.Id, new SolidElement(s.Id, s.Nodes, replacement));
        return members == d.Members && shells == d.Shells && solids == d.Solids
            ? d
            : d with { Members = members, Shells = shells, Solids = solids };
    }
}
