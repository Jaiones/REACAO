using System.Net;
using System.Text;
using System.Text.RegularExpressions;
using SkiaSharp;

namespace Reacao.App.Services;

/// <summary>
/// PDF direto do memorial (destaque "memorial rastreável", 25/12), sem passar pelo navegador. Lê o HTML que a apostila já
/// gera (<c>ApostilaDocument.ToHtml</c>), para o PDF dizer exatamente o mesmo que o HTML, e o diagrama em páginas A4 pelo
/// Skia: títulos, parágrafos, listas, tabelas com o cabeçalho repetido em cada página e as linhas em vermelho ou laranja.
/// </summary>
/// <remarks>shortcut: as figuras (SVG das ligações) ficam só no HTML e o PDF põe uma linha no lugar; desenhar o SVG quando
/// houver leitor de SVG para o Skia no projeto.</remarks>
public static partial class MemorialPdf
{
    private const float PageWidth = 595, PageHeight = 842, Margin = 48, Bottom = PageHeight - Margin;

    private abstract record Block;

    private sealed record Heading(int Level, string Text) : Block;

    private sealed record Para(string Text, bool Bold, bool Bullet, bool Red) : Block;

    private sealed record Table(string? Caption, List<string[]> Head, List<(string[] Cells, string? Class)> Rows) : Block;

    /// <summary>Grava o PDF do HTML do memorial.</summary>
    public static void Write(string html, Stream output)
    {
        var blocks = Parse(html);
        using var stream = new SKManagedWStream(output);
        using var document = SKDocument.CreatePdf(stream, new SKDocumentPdfMetadata { Title = "Memorial técnico", Creator = "Reação", Producer = "Reação" });
        new Writer(document).Run(blocks);
        document.Close();
    }

    [GeneratedRegex(@"<!--.*?-->|<![^>]*>|<(/?)([a-zA-Z0-9]+)([^>]*)>|([^<]+)", RegexOptions.Singleline)]
    private static partial Regex Tokens();

    [GeneratedRegex(@"class=""([^""]*)""")]
    private static partial Regex ClassOf();

    private static List<Block> Parse(string html)
    {
        var blocks = new List<Block>();
        var text = new StringBuilder();
        bool bold = false, bullet = false, red = false, skip = false;
        int heading = 0;
        Table? table = null;
        List<string>? row = null;
        string? rowClass = null;
        var headRow = false;

        void Flush()
        {
            var t = Regex.Replace(text.ToString(), @"[ \t\r\f]+", " ").Replace(" \n", "\n").Replace("\n ", "\n").Trim();
            text.Clear();
            if (t.Length == 0)
                return;
            blocks.Add(heading > 0 ? new Heading(heading, t) : new Para(t, bold, bullet, red));
        }

        foreach (Match m in Tokens().Matches(html))
        {
            if (m.Groups[4].Success)
            {
                if (!skip)
                    text.Append(WebUtility.HtmlDecode(m.Groups[4].Value));
                continue;
            }

            var closing = m.Groups[1].Value == "/";
            var tag = m.Groups[2].Value.ToLowerInvariant();
            var cls = ClassOf().Match(m.Groups[3].Value) is { Success: true } c ? c.Groups[1].Value : null;
            switch (tag)
            {
                case "style" or "script" or "title" or "head":
                    skip = !closing;
                    break;
                case "svg":
                    if (!closing)
                    {
                        Flush();
                        blocks.Add(new Para("[figura: veja o memorial em HTML]", false, false, false));
                    }

                    skip = !closing;
                    break;
                case "h1" or "h2" or "h3":
                    Flush();
                    heading = closing ? 0 : tag[1] - '0';
                    break;
                case "p" or "summary" or "div" or "caption" when table is null || tag == "caption":
                    if (tag == "caption" && closing && table is not null)
                    {
                        table = table with { Caption = Regex.Replace(text.ToString(), @"\s+", " ").Trim() };
                        text.Clear();
                        break;
                    }

                    if (tag != "caption")
                    {
                        Flush();
                        bold = !closing && tag == "summary";
                    }

                    break;
                case "li":
                    Flush();
                    bullet = !closing;
                    break;
                case "br":
                    text.Append('\n');
                    break;
                case "span" when cls == "falha":
                    red = !closing;
                    break;
                case "table":
                    Flush();
                    if (!closing)
                        table = new Table(null, [], []);
                    else if (table is not null)
                    {
                        blocks.Add(table);
                        table = null;
                    }

                    break;
                case "tr" when table is not null:
                    if (!closing)
                    {
                        row = [];
                        rowClass = cls;
                        headRow = false;
                        text.Clear();
                    }
                    else if (row is not null)
                    {
                        if (headRow)
                            table.Head.Add([.. row]);
                        else
                            table.Rows.Add(([.. row], rowClass));
                        row = null;
                    }

                    break;
                case "td" or "th" when row is not null:
                    if (closing)
                    {
                        row.Add(Regex.Replace(text.ToString(), @"\s+", " ").Trim());
                        headRow |= tag == "th" && row.Count == 1;
                    }

                    text.Clear();
                    break;
            }
        }

        Flush();
        return blocks;
    }

    private sealed class Writer(SKDocument document)
    {
        private readonly SKTypeface _regular = Face(SKFontStyle.Normal);
        private readonly SKTypeface _boldFace = Face(SKFontStyle.Bold);
        private SKCanvas? _canvas;
        private float _y;
        private int _page;

        // Fonte com acentos, gregas (γ, α, φ) e ≤: Arial no Windows, DejaVu no Linux, a padrão no resto.
        private static SKTypeface Face(SKFontStyle style) =>
            new[] { "Arial", "DejaVu Sans", "Liberation Sans", "Helvetica" }.Select(n => SKTypeface.FromFamilyName(n, style))
                .FirstOrDefault(t => t is not null && t.ContainsGlyph('γ')) ?? SKTypeface.FromFamilyName(null, style);

        public void Run(IEnumerable<Block> blocks)
        {
            NewPage();
            foreach (var b in blocks)
            {
                switch (b)
                {
                    case Heading h:
                        var size = h.Level switch { 1 => 17f, 2 => 13.5f, _ => 11f };
                        Space(h.Level == 3 ? 6 : 12, size * 2.6f); // título não fica sozinho no pé da página
                        Text(h.Text, Margin, PageWidth - Margin, new SKFont(_boldFace, size), SKColors.Black);
                        _y += 3;
                        break;
                    case Para p:
                        var indent = p.Bullet ? 12f : 0f;
                        var font = new SKFont(p.Bold ? _boldFace : _regular, 9f);
                        Space(2, 12);
                        if (p.Bullet)
                            _canvas!.DrawText("•", Margin + 2, _y + 9, SKTextAlign.Left, font, Paint(SKColors.Black));
                        Text(p.Text, Margin + indent, PageWidth - Margin, font, p.Red ? new SKColor(0xC6, 0x28, 0x28) : SKColors.Black);
                        break;
                    case Table t:
                        DrawTable(t);
                        break;
                }
            }

            Footer();
            document.EndPage();
        }

        private static SKPaint Paint(SKColor color) => new() { Color = color, IsAntialias = true };

        private void NewPage()
        {
            if (_canvas is not null)
            {
                Footer();
                document.EndPage();
            }

            _canvas = document.BeginPage(PageWidth, PageHeight);
            _page++;
            _y = Margin;
        }

        private void Footer() =>
            _canvas!.DrawText($"Página {_page}", PageWidth - Margin, PageHeight - Margin / 2, SKTextAlign.Right, new SKFont(_regular, 8), Paint(SKColors.Gray));

        private void Space(float before, float need)
        {
            _y += before;
            if (_y + need > Bottom)
                NewPage();
        }

        // Quebra em palavras (e nas quebras de linha do texto) para caber entre left e right.
        private static List<string> Wrap(string text, SKFont font, float width)
        {
            var lines = new List<string>();
            foreach (var paragraph in text.Split('\n'))
            {
                var line = "";
                foreach (var word in paragraph.Split(' ', StringSplitOptions.RemoveEmptyEntries))
                {
                    var candidate = line.Length == 0 ? word : line + " " + word;
                    if (font.MeasureText(candidate) <= width || line.Length == 0)
                    {
                        line = candidate;
                        // Palavra maior que a coluna (número longo, nome de perfil): corta por caractere.
                        while (font.MeasureText(line) > width && line.Length > 1)
                        {
                            var fit = Enumerable.Range(1, line.Length).LastOrDefault(n => font.MeasureText(line[..n]) <= width, 1);
                            lines.Add(line[..fit]);
                            line = line[fit..];
                        }
                    }
                    else
                    {
                        lines.Add(line);
                        line = word;
                    }
                }

                lines.Add(line);
            }

            return lines;
        }

        private void Text(string text, float left, float right, SKFont font, SKColor color)
        {
            var height = font.Size * 1.3f;
            using var paint = Paint(color);
            foreach (var line in Wrap(text, font, right - left))
            {
                if (_y + height > Bottom)
                    NewPage();
                _canvas!.DrawText(line, left, _y + font.Size, SKTextAlign.Left, font, paint);
                _y += height;
            }
        }

        private void DrawTable(Table t)
        {
            var font = new SKFont(_regular, 7.5f);
            var headFont = new SKFont(_boldFace, 7.5f);
            var columns = t.Head.Concat(t.Rows.Select(r => r.Cells)).Select(r => r.Length).DefaultIfEmpty(0).Max();
            if (columns == 0)
                return;
            // Largura de cada coluna pelo texto mais largo dela (até 40 % da página), repartida pela página.
            var width = PageWidth - 2 * Margin;
            // Nem o título da coluna nem uma palavra dela se partem no meio ("Combinaçã o").
            float Words(string s, SKFont f) => s.Split(' ').Select(w => f.MeasureText(w)).DefaultIfEmpty(0).Max();
            var natural = Enumerable.Range(0, columns).Select(c => Math.Min(width * 0.4f, 8 + t.Head.Concat(t.Rows.Select(r => r.Cells))
                .Where(r => c < r.Length).Select(r => font.MeasureText(r[c])).DefaultIfEmpty(10).Max())).ToArray();
            var least = Enumerable.Range(0, columns).Select(c => 8 + Math.Max(
                t.Head.Where(r => c < r.Length).Select(r => Words(r[c], headFont)).DefaultIfEmpty(0).Max(),
                t.Rows.Where(r => c < r.Cells.Length).Select(r => Words(r.Cells[c], font)).DefaultIfEmpty(0).Max())).ToArray();
            natural = natural.Select((w, c) => Math.Max(w, Math.Min(least[c], width * 0.4f))).ToArray();
            var scale = width / natural.Sum();
            var widths = natural.Select(w => w * scale).ToArray();
            const float pad = 2.5f;
            var line = font.Size * 1.25f;

            Space(6, 30);
            if (t.Caption is { Length: > 0 } caption)
                Text(caption, Margin, PageWidth - Margin, new SKFont(_boldFace, 9), SKColors.Black);

            float RowHeight(string[] cells, SKFont f) =>
                2 * pad + line * Enumerable.Range(0, cells.Length).Select(c => Wrap(cells[c], f, widths[Math.Min(c, columns - 1)] - 2 * pad).Count).DefaultIfEmpty(1).Max();

            void Row(string[] cells, SKFont f, SKColor? fill)
            {
                var h = RowHeight(cells, f);
                if (_y + h > Bottom)
                {
                    NewPage();
                    foreach (var head in t.Head) // cabeçalho repetido, como na impressão do HTML
                        Row(head, headFont, new SKColor(0xEE, 0xEE, 0xEE));
                }

                var x = Margin;
                using var border = new SKPaint { Color = new SKColor(0x99, 0x99, 0x99), IsStroke = true, StrokeWidth = 0.4f };
                using var text = Paint(SKColors.Black);
                for (var c = 0; c < columns; c++)
                {
                    var w = widths[c];
                    var rect = new SKRect(x, _y, x + w, _y + h);
                    if (fill is { } color)
                    {
                        using var back = new SKPaint { Color = color };
                        _canvas!.DrawRect(rect, back);
                    }

                    _canvas!.DrawRect(rect, border);
                    if (c < cells.Length)
                    {
                        var ty = _y + pad + f.Size;
                        foreach (var l in Wrap(cells[c], f, w - 2 * pad))
                        {
                            _canvas.DrawText(l, x + pad, ty, SKTextAlign.Left, f, text);
                            ty += line;
                        }
                    }

                    x += w;
                }

                _y += h;
            }

            foreach (var head in t.Head)
                Row(head, headFont, new SKColor(0xEE, 0xEE, 0xEE));
            foreach (var (cells, cls) in t.Rows)
                Row(cells, font, cls switch { "falha" => new SKColor(0xFB, 0xDA, 0xDA), "pendente" => new SKColor(0xFD, 0xEB, 0xD0), _ => null });
            _y += 4;
        }
    }
}
