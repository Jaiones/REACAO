using System.Globalization;
using System.Text;
using Reacao.Core.Model;

namespace Reacao.Editor.Reports;

/// <summary>
/// Figura da fundação no memorial (pedido do coordenador, 25/12): planta com os pilares e as estacas e corte pela direção a,
/// com as medidas. SVG só com rect, polygon, line, circle e text, que o PDF direto também desenha.
/// </summary>
public static class FoundationFigure
{
    private static readonly CultureInfo PtBr = CultureInfo.GetCultureInfo("pt-BR");

    private static string F(double v) => v.ToString("0.#", CultureInfo.InvariantCulture);

    private static string M(double v) => v.ToString("0.00", PtBr);

    /// <summary>Planta e corte da fundação; <paramref name="nodeXY"/> dá a posição em planta dos nós dos pilares.</summary>
    public static string Svg(Foundation f, Func<int, (double X, double Y)?> nodeXY, double width = 480)
    {
        const double pad = 26, gap = 40;
        var half = (width - 2 * pad - gap) / 2;
        // Mesma escala na planta e no corte; o corte tem o pilar acima da fundação (meia altura da base, no mínimo 0,3 m).
        var columnHeight = Math.Max(0.3, f.H / 2);
        var scale = Math.Min(half / Math.Max(f.A, 1e-3), 220 / Math.Max(f.B, f.H + columnHeight));
        var height = 2 * pad + Math.Max(f.B, f.H + columnHeight) * scale + 14;
        var s = new StringBuilder();
        s.Append($"<svg xmlns=\"http://www.w3.org/2000/svg\" width=\"{F(width)}\" height=\"{F(height)}\" viewBox=\"0 0 {F(width)} {F(height)}\">");
        const string concrete = "fill=\"#e6e6e6\" stroke=\"#333\" stroke-width=\"1\"";
        const string column = "fill=\"#9a9a9a\" stroke=\"#333\" stroke-width=\"1\"";
        void Text(double x, double y, string text, string anchor = "middle") =>
            s.Append($"<text x=\"{F(x)}\" y=\"{F(y)}\" font-size=\"10\" text-anchor=\"{anchor}\">{System.Net.WebUtility.HtmlEncode(text)}</text>");

        // Planta: eixo a para a direita, b para cima, centro da fundação no meio do quadro.
        var cx = pad + half / 2;
        var cy = pad + f.B * scale / 2;
        s.Append($"<rect x=\"{F(cx - f.A * scale / 2)}\" y=\"{F(cy - f.B * scale / 2)}\" width=\"{F(f.A * scale)}\" height=\"{F(f.B * scale)}\" {concrete}/>");
        var first = f.Columns.Count > 0 ? nodeXY(f.Columns[0].Node) : null;
        var (cos, sin) = (Math.Cos(f.Rotation), Math.Sin(f.Rotation));
        foreach (var c in f.Columns)
        {
            // Posição do pilar nos eixos a e b, a partir do centro (o centro fica a OffsetX/OffsetY do primeiro pilar).
            var (dx, dy) = first is { } p0 && nodeXY(c.Node) is { } p ? (p.X - p0.X, p.Y - p0.Y) : (0, 0);
            var a = cos * (dx - f.OffsetX) + sin * (dy - f.OffsetY);
            var b = -sin * (dx - f.OffsetX) + cos * (dy - f.OffsetY);
            s.Append($"<rect x=\"{F(cx + (a - c.Ap / 2) * scale)}\" y=\"{F(cy - (b + c.Bp / 2) * scale)}\" width=\"{F(c.Ap * scale)}\" height=\"{F(c.Bp * scale)}\" {column}/>");
        }

        foreach (var pile in f.Piles ?? [])
            s.Append($"<circle cx=\"{F(cx + pile.X * scale)}\" cy=\"{F(cy - pile.Y * scale)}\" r=\"{F(Math.Max(2, 0.15 * scale))}\" fill=\"none\" stroke=\"#333\" stroke-width=\"1\" stroke-dasharray=\"3 2\"/>");
        Text(cx, cy + f.B * scale / 2 + 14, $"Planta: a = {M(f.A)} m × b = {M(f.B)} m");

        // Corte pela direção a: base retangular (ou h0 na borda e rampa até o pilar na piramidal) e o pilar acima.
        var ex = pad + half + gap + half / 2;
        var ground = pad + (columnHeight + f.H) * scale;
        var left = ex - f.A * scale / 2;
        var right = ex + f.A * scale / 2;
        var ap = f.Columns.Count > 0 ? f.Columns[0].Ap : 0.2;
        var top = ground - f.H * scale;
        if (f.IsSloped)
        {
            var edge = ground - f.EdgeHeight!.Value * scale;
            var margin = (f.TopMargin ?? 0.025) * scale;
            var p1 = ex - ap / 2 * scale - margin;
            var p2 = ex + ap / 2 * scale + margin;
            s.Append($"<polygon points=\"{F(left)},{F(ground)} {F(right)},{F(ground)} {F(right)},{F(edge)} {F(p2)},{F(top)} {F(p1)},{F(top)} {F(left)},{F(edge)}\" {concrete}/>");
        }
        else
            s.Append($"<rect x=\"{F(left)}\" y=\"{F(top)}\" width=\"{F(f.A * scale)}\" height=\"{F(f.H * scale)}\" {concrete}/>");

        s.Append($"<rect x=\"{F(ex - ap / 2 * scale)}\" y=\"{F(top - columnHeight * scale)}\" width=\"{F(ap * scale)}\" height=\"{F(columnHeight * scale)}\" {column}/>");
        s.Append($"<line x1=\"{F(left - 10)}\" y1=\"{F(ground)}\" x2=\"{F(right + 10)}\" y2=\"{F(ground)}\" stroke=\"#333\" stroke-width=\"0.6\"/>");
        // Alturas na legenda, não ao lado: ao lado do corte batiam na planta.
        Text(ex, ground + 14, $"Corte na direção a: a = {M(f.A)} m, h = {M(f.H)} m" + (f.IsSloped ? $", h0 = {M(f.EdgeHeight!.Value)} m" : ""));
        return s.Append("</svg>").ToString();
    }
}
