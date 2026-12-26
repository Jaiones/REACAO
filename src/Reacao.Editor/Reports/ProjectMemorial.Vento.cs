using Reacao.Codes.Memorial;
using Reacao.Codes.Wind;
using Reacao.Core.Model;

namespace Reacao.Editor.Reports;

// Memorial rastreável do vento (WindGeneration.Memorial da frente Vento): perfil de S2, Vk e q pela cota e, por direção
// e pano, a tabela de origem, a zona, o Ce médio e o q médio, para conferir um caso inteiro à mão.
public static partial class ProjectMemorial
{
    private static WindMemorial? WindMemorialOf(StructuralModel model)
    {
        if (model.Wind is not { } w || w.Validate().Count > 0)
            return null;
        try
        {
            return WindCaseGenerator.Generate(model).Memorial;
        }
        catch (Exception e) when (e is ArgumentException or InvalidOperationException)
        {
            return null; // geometria que o gerador não trata: o capítulo fica com os dados e os casos gravados
        }
    }

    /// <summary>
    /// Prancha do vento: uma planta por direção com cada pano (cobertura como polígono, parede como traço no contorno),
    /// o Ce médio e a pressão externa Ce·q, para conferir à mão; vermelho empurra para dentro, azul é sucção.
    /// </summary>
    internal static IReadOnlyList<string> WindFigures(StructuralModel model)
    {
        if (WindMemorialOf(model) is not { } memorial || memorial.Panels.Count == 0)
            return [];
        var panels = memorial.Panels.Select(t => t.Panel).Distinct().Select(model.FindLoadPanel).OfType<LoadPanel>().ToList();
        var pts = panels.SelectMany(p => p.Outline).ToList();
        var (x0, x1, y0, y1) = (pts.Min(p => p.X), pts.Max(p => p.X), pts.Min(p => p.Y), pts.Max(p => p.Y));
        const double Size = 420, Margin = 110;
        var scale = Size / Math.Max(Math.Max(x1 - x0, y1 - y0), 1e-6);
        var (w, hgt) = ((x1 - x0) * scale + 2 * Margin, (y1 - y0) * scale + 2 * Margin);
        // Coordenadas do SVG sempre com ponto: com vírgula ("372,5") o polígono vira outro e o texto sai do lugar.
        string X(double x) => ((x - x0) * scale + Margin).ToString("0.#", System.Globalization.CultureInfo.InvariantCulture);
        string Y(double y) => ((y1 - y) * scale + Margin).ToString("0.#", System.Globalization.CultureInfo.InvariantCulture); // y para cima na planta
        string Color(double ce) => ce >= 0 ? "#c0392b" : "#2471a3";
        string Fill(double ce) => ce >= 0 ? "#f4d6d3" : "#d6e4ef"; // cores claras, sem transparência (o PDF desenha só cor cheia)
        var figures = new List<string>();
        foreach (var d in memorial.Panels.GroupBy(t => t.Direction))
        {
            var sb = new System.Text.StringBuilder();
            sb.Append(System.FormattableString.Invariant($"<svg xmlns=\"http://www.w3.org/2000/svg\" viewBox=\"0 0 {w:0.#} {hgt + 30:0.#}\" width=\"{w:0.#}\" font-size=\"10\">"));
            sb.Append("<text x=\"8\" y=\"16\" font-size=\"13\">").Append(E($"Vento a {N(d.Key, "0")}° — Ce médio e pressão externa Ce·q (kN/m²)")).Append("</text>");
            // seta do vento na legenda, no canto de cima à direita
            var rad = d.Key * Math.PI / 180;
            var (ux, uy) = (Math.Cos(rad), -Math.Sin(rad));
            var (cx, cy) = (w - 40, 34.0);
            sb.Append(System.FormattableString.Invariant($"<line x1=\"{cx - ux * 16:0.#}\" y1=\"{cy - uy * 16:0.#}\" x2=\"{cx + ux * 16:0.#}\" y2=\"{cy + uy * 16:0.#}\" stroke=\"black\" stroke-width=\"2\"/>"));
            var (hx, hy) = (cx + ux * 16, cy + uy * 16); // ponta da seta: triângulo
            sb.Append(System.FormattableString.Invariant($"<polygon points=\"{hx + ux * 6:0.#},{hy + uy * 6:0.#} {hx - uy * 4:0.#},{hy + ux * 4:0.#} {hx + uy * 4:0.#},{hy - ux * 4:0.#}\" fill=\"black\"/><text x=\"{cx:0.#}\" y=\"{cy + 30:0.#}\" text-anchor=\"middle\">vento</text>"));
            foreach (var t in d.GroupBy(t => t.Panel).Select(g => g.First()))
            {
                if (model.FindLoadPanel(t.Panel) is not { } panel) continue;
                var o = panel.Outline;
                var label = E($"P{t.Panel}: {N(t.Ce, "0.00")} · {N(t.Ce * t.Q, "0.00")}");
                if (Math.Abs(PlaneGeometry.Normal(o).Z) > 0.05)
                {
                    var poly = string.Join(" ", o.Select(p => $"{X(p.X)},{Y(p.Y)}"));
                    sb.Append($"<polygon points=\"{poly}\" fill=\"{Fill(t.Ce)}\" stroke=\"#555\" stroke-width=\"0.6\"/>");
                    sb.Append($"<text x=\"{X(o.Average(p => p.X))}\" y=\"{Y(o.Average(p => p.Y))}\" text-anchor=\"middle\" fill=\"{Color(t.Ce)}\">{label}</text>");
                }
                else
                {
                    var a = o.MinBy(p => p.X + p.Y * 1e-3)!; var b = o.MaxBy(p => p.X + p.Y * 1e-3)!;
                    if (Math.Abs(b.X - a.X) < 1e-6) { a = o.MinBy(p => p.Y)!; b = o.MaxBy(p => p.Y)!; }
                    sb.Append($"<line x1=\"{X(a.X)}\" y1=\"{Y(a.Y)}\" x2=\"{X(b.X)}\" y2=\"{Y(b.Y)}\" stroke=\"{Color(t.Ce)}\" stroke-width=\"4\"/>");
                    var n = PlaneGeometry.Normal(o);
                    var (mx, my) = ((a.X + b.X) / 2, (a.Y + b.Y) / 2);
                    var away = (mx - (x0 + x1) / 2) * n.X + (my - (y0 + y1) / 2) * n.Y >= 0 ? 1 : -1; // rótulo do lado de fora
                    var side = Math.Abs(n.X) > 0.5;
                    var (lx, ly) = ((mx - x0) * scale + Margin + away * n.X * 8, (y1 - my) * scale + Margin - away * n.Y * 14 + (side ? 3 : 4));
                    var anchor = !side ? "middle" : away * n.X > 0 ? "start" : "end";
                    sb.Append(System.FormattableString.Invariant($"<text x=\"{lx:0.#}\" y=\"{ly:0.#}\" text-anchor=\"{anchor}\" fill=\"{Color(t.Ce)}\">")).Append(label).Append("</text>");
                }
            }
            sb.Append(System.FormattableString.Invariant($"<text x=\"8\" y=\"{hgt + 6:0.#}\">")).Append(E("Pano: Ce médio · Ce·q. Cobertura em polígonos, paredes em traços no contorno.")).Append("</text>");
            sb.Append(System.FormattableString.Invariant($"<text x=\"8\" y=\"{hgt + 20:0.#}\">")).Append(E("Vermelho empurra para dentro, azul é sucção; a interna Cpi·q soma-se em cada caso.")).Append("</text>");
            sb.Append("</svg>");
            figures.Add(sb.ToString());
        }
        return figures;
    }

    private static string E(string s) => s.Replace("&", "&amp;").Replace("<", "&lt;").Replace(">", "&gt;");

    internal static IEnumerable<MemorialTable> WindTrace(StructuralModel model)
    {
        if (WindMemorialOf(model) is not { } memorial)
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
