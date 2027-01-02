using System.Globalization;
using System.Text;
using Reacao.Codes.Concrete;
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

    /// <summary>Corte da sapata corrida, com a parede, o aterro e as duas armaduras.</summary>
    public static string Strip(StripFooting f, double width = 480)
    {
        ArgumentNullException.ThrowIfNull(f);
        const double pad = 30;
        var fill = f.FillHeight ?? 0;
        var above = Math.Max(fill + 0.15, 0.4);
        var scale = Math.Min((width - 2 * pad) / f.B, 240 / (f.H + above));
        var (cx, top, height) = (width / 2, 10 + above * scale, 10 + (above + f.H) * scale + 48 + (f.Tie is null ? 0 : 14));
        var s = new StringBuilder($"<svg xmlns=\"http://www.w3.org/2000/svg\" width=\"{F(width)}\" height=\"{F(height)}\" viewBox=\"0 0 {F(width)} {F(height)}\">");
        void Box(double b, double y, double h, string fillColor, double at = 0) =>
            s.Append($"<rect x=\"{F(cx + at - b * scale / 2)}\" y=\"{F(y)}\" width=\"{F(b * scale)}\" height=\"{F(h * scale)}\" fill=\"{fillColor}\" stroke=\"#333\" stroke-width=\"1\"/>");
        void Text(double y, string text) => s.Append($"<text x=\"{F(cx)}\" y=\"{F(y)}\" font-size=\"10\" text-anchor=\"middle\">{System.Net.WebUtility.HtmlEncode(text)}</text>");
        if (fill > 0)
            Box(f.B, top - fill * scale, fill, "#efe6d4");
        Box(f.WallThickness, 10, above, "#9a9a9a", -f.Offset * scale);
        Box(f.B, top, f.H, "#e6e6e6");
        var base0 = top + (f.H - f.Cover) * scale;
        if (f.Main is { } main)
        {
            var (half, leg) = ((f.B / 2 - f.Cover) * scale, Math.Min(f.H - 2 * f.Cover, 11 * main.Diameter) * scale);
            if (f.Tie is not null)
                leg = (f.H - 2 * f.Cover) * scale;
            s.Append($"<path d=\"M{F(cx - half)} {F(base0 - leg)}V{F(base0)}H{F(cx + half)}V{F(base0 - leg)}{(f.Tie is null ? "" : "Z")}\" fill=\"none\" stroke=\"#b00020\" stroke-width=\"2\"/>");
        }

        if (f.Distribution is { } along)
        {
            var n = (int)Math.Ceiling((f.B - 2 * f.Cover) / along.Spacing - 1e-6);
            for (var i = 0; i <= n; i++)
                foreach (var y in f.Tie is null ? [base0 - 4] : new[] { base0 - 4, top + f.Cover * scale + 4 }) // com travessas, também em cima
                    s.Append($"<circle cx=\"{F(cx + ((f.B - 2 * f.Cover) * i / n - f.B / 2 + f.Cover) * scale)}\" cy=\"{F(y)}\" r=\"2.5\" fill=\"#0b4f9c\"/>");
        }

        var bottom = top + f.H * scale;
        Text(bottom + 14, $"{M(f.B)} m × {M(f.H)} m, parede de {M(f.WallThickness)} m, cobrimento de {(f.Cover * 100).ToString("0.#", PtBr)} cm");
        string Bar(StripBars? b) => b is null ? "sem barras gravadas" : $"φ {(b.Diameter * 1000).ToString("0.#", PtBr)} c/{(b.Spacing * 100).ToString("0.#", PtBr)}";
        Text(bottom + 28, $"Principais (vermelho): {Bar(f.Main)}. Distribuição (azul): {Bar(f.Distribution)}.");
        if (f.Tie is { } tie)
            Text(bottom + 42, $"Travessas de {M(tie.Width)} × {M(tie.Height)} m a cada {M(tie.Spacing)} m, com {M(tie.Span)} m até a fundação interna.");
        return s.Append("</svg>").ToString();
    }

    /// <summary>Planta e corte da fundação; <paramref name="nodeXY"/> dá a posição em planta dos nós dos pilares e <paramref name="lever"/>, a elevação da viga alavanca da divisa ou da associada.</summary>
    public static string Svg(Foundation f, Func<int, (double X, double Y)?> nodeXY, double width = 480, LeverDrawing? lever = null)
    {
        const double pad = 26, gap = 40;
        var half = (width - 2 * pad - gap) / 2;
        // Mesma escala na planta e no corte; o corte tem o pilar acima da fundação (meia altura da base, no mínimo 0,3 m).
        var columnHeight = Math.Max(0.3, f.H / 2) + (f.Socket?.Embedment ?? 0);
        var scale = Math.Min(half / Math.Max(f.A, 1e-3), 220 / Math.Max(f.B, f.H + columnHeight));
        var height = 2 * pad + Math.Max(f.B, f.H + columnHeight) * scale + 14;
        // A viga alavanca leva uma faixa embaixo: elevação da divisa ao pilar interno e a seção ao lado.
        var beamScale = lever is null ? 0 : Math.Min((width - 3 * pad - 100 * Math.Min(lever.Width / lever.Height, 1)) / lever.Length, 100 / lever.Top);
        var beamTop = height;
        if (lever is not null)
            height += 40 + 100;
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
            if (f.Socket is not null && f.Outline(c) is var o)
                s.Append($"<rect x=\"{F(cx + (a - o.Ap / 2) * scale)}\" y=\"{F(cy - (b + o.Bp / 2) * scale)}\" width=\"{F(o.Ap * scale)}\" height=\"{F(o.Bp * scale)}\" {concrete}/>");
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

        // Na divisa e na associada o pilar não fica no centro do corte.
        var ax = ex - (f.IsSloped ? 0 : (cos * f.OffsetX + sin * f.OffsetY) * scale);
        if (f.Socket is { } socket && f.Columns.Count > 0 && f.Outline(f.Columns[0]).Ap is var outer)
            s.Append($"<rect x=\"{F(ax - outer / 2 * scale)}\" y=\"{F(top - socket.Embedment * scale)}\" width=\"{F(outer * scale)}\" height=\"{F(socket.Embedment * scale)}\" {concrete}/>");
        s.Append($"<rect x=\"{F(ax - ap / 2 * scale)}\" y=\"{F(top - columnHeight * scale)}\" width=\"{F(ap * scale)}\" height=\"{F(columnHeight * scale)}\" {column}/>");
        s.Append($"<line x1=\"{F(left - 10)}\" y1=\"{F(ground)}\" x2=\"{F(right + 10)}\" y2=\"{F(ground)}\" stroke=\"#333\" stroke-width=\"0.6\"/>");
        // Alturas na legenda, não ao lado: ao lado do corte batiam na planta.
        Text(ex, ground + 14, $"Corte na direção a: a = {M(f.A)} m, h = {M(f.H)} m" + (f.IsSloped ? $", h0 = {M(f.EdgeHeight!.Value)} m" : ""));
        if (lever is not null)
            Beam(lever);
        return s.Append("</svg>").ToString();

        void Beam(LeverDrawing v)
        {
            var floor = beamTop + 14 + 100;
            void Box(double x, double y, double w, double h, string style) => s.Append($"<rect x=\"{F(x)}\" y=\"{F(y)}\" width=\"{F(w)}\" height=\"{F(h)}\" {style}/>");
            void Line(double x1, double y1, double x2, double y2, double w) => s.Append($"<line x1=\"{F(x1)}\" y1=\"{F(y1)}\" x2=\"{F(x2)}\" y2=\"{F(y2)}\" stroke=\"#b03030\" stroke-width=\"{F(w)}\"/>");
            double X(double x) => pad + x * beamScale;
            double Y(double z) => floor - z * beamScale;
            Box(X(0), Y(v.FootingHeight), v.Footing * beamScale, v.FootingHeight * beamScale, concrete);
            Box(X(0), Y(v.Top), v.Length * beamScale, v.Height * beamScale, concrete);
            Box(X(v.Axis - v.Column / 2), Y(v.Top) - 8, v.Column * beamScale, 8, column);
            Box(X(v.Near), Y(v.Top) - 8, (v.Far - v.Near) * beamScale, 8, column);
            foreach (var h in v.Stirrups)
                Line(X(h.X), Y(h.Bottom), X(h.X), Y(h.Top), 0.5);
            foreach (var (_, points) in v.Bars)
                foreach (var (a, b) in points.Zip(points.Skip(1)))
                    Line(X(a.X), Y(a.Z), X(b.X), Y(b.Z), 1.2);
            Text(X(v.Length / 2), floor + 14, v.Combined ? $"Elevação ao longo dos pilares: {M(v.Length)} m" : $"Viga alavanca: sapata {M(v.Footing)} m, vão livre {M(v.Near - v.Footing)} m");

            var q = 100 / Math.Max(v.Height, v.Width);
            var cut = width - pad - v.Width * q / 2;
            double Z(double z) => floor - (z - v.Top + v.Height) * q;
            Box(cut - v.Width * q / 2, Z(v.Top), v.Width * q, v.Height * q, concrete);
            foreach (var (from, to, bottom, top) in v.Hoops)
                Box(cut + from * q, Z(top), (to - from) * q, (top - bottom) * q, "fill=\"none\" stroke=\"#b03030\" stroke-width=\"0.8\"");
            foreach (var c in v.Cut)
                s.Append($"<circle cx=\"{F(cut + c.T * q)}\" cy=\"{F(Z(c.Z))}\" r=\"{F(Math.Max(1.2, c.Diameter / 2 * q))}\" fill=\"#b03030\"/>");
            Text(width - pad + 6, floor + 14, $"{M(v.Width)} × {M(v.Height)} m", "end");
        }
    }
}
