using Reacao.Codes.Memorial;
using Reacao.Codes.Wind;
using Reacao.Core.Model;

namespace Reacao.Editor.Reports;

// Memorial rastreável do vento (WindGeneration.Memorial da frente Vento): perfil de S2, Vk e q pela cota e, por direção
// e pano, a tabela de origem, a zona, o Ce médio e o q médio, para conferir um caso inteiro à mão.
public static partial class ProjectMemorial
{
    internal static IEnumerable<MemorialTable> WindTrace(StructuralModel model)
    {
        if (model.Wind is not { } w || w.Validate().Count > 0)
            return [];
        WindMemorial? memorial;
        try
        {
            memorial = WindCaseGenerator.Generate(model).Memorial;
        }
        catch (Exception e) when (e is ArgumentException or InvalidOperationException)
        {
            return []; // geometria que o gerador não trata: o capítulo fica com os dados e os casos gravados
        }

        if (memorial is null)
            return [];
        return
        [
            new MemorialTable($"Perfil da pressão dinâmica ({memorial.Code}, 5.4)", ["z (m)", "S2", "Vk (m/s)", "q (kN/m²)"],
                memorial.Profile.Select(p => (IReadOnlyList<string>)[N(p.Z), N(p.S2, "0.###"), N(p.Vk, "0.##"), N(p.Q, "0.###")]).ToList()),
            new MemorialTable("Coeficientes por pano e direção", ["Direção", "Pano", "Tipo", "Tabela", "Zona", "Ce médio", "q médio (kN/m²)"],
                memorial.Panels.Select(t => (IReadOnlyList<string>)[N(t.Direction, "0") + "°", t.Panel.ToString(PtBr), t.Kind, t.Source, t.Zones,
                    N(t.Ce, "0.###"), N(t.Q, "0.###")]).ToList()),
        ];
    }
}
