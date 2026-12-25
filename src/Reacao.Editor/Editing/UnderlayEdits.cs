using Reacao.Core.Model;

namespace Reacao.Editor.Editing;

/// <summary>Máscaras DWG no documento (formato 10, ADR 0038): acrescentar, trocar e tirar, cada uma com desfazer.</summary>
public static class UnderlayEdits
{
    public static EditCommand Add(ModelUnderlay u) =>
        new("edit.underlay.add", d => d with { Underlays = d.Underlays.Add(u) }, System.IO.Path.GetFileName(u.Path));

    /// <summary>Várias máscaras num passo só do desfazer (um IFC de arquitetura dá uma por pavimento).</summary>
    public static EditCommand AddMany(IReadOnlyList<ModelUnderlay> list) =>
        new("edit.underlay.add", d => d with { Underlays = d.Underlays.AddRange(list) }, System.IO.Path.GetFileName(list[0].Path));

    /// <summary>Troca a máscara da posição dada (escala, origem, nível, ligada, camadas).</summary>
    public static EditCommand Replace(int index, ModelUnderlay u) =>
        new("edit.underlay", d => index >= 0 && index < d.Underlays.Count && d.Underlays[index] != u
            ? d with { Underlays = d.Underlays.SetItem(index, u) } : d, System.IO.Path.GetFileName(u.Path));

    public static EditCommand Remove(int index) =>
        new("edit.underlay.remove", d => index >= 0 && index < d.Underlays.Count ? d with { Underlays = d.Underlays.RemoveAt(index) } : d);
}
