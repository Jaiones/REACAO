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
/// <remarks>As figuras (ligações, fundações) são SVG feitos pelo próprio Reação, só com rect, polygon, line, circle e text:
/// o PDF desenha esse subconjunto e ignora o resto.</remarks>
public static partial class MemorialPdf
{
    private const float PageWidth = 595, PageHeight = 842, Margin = 48, Bottom = PageHeight - Margin;

    private abstract record Block;

    private sealed record Heading(int Level, string Text) : Block;

    private sealed record Para(string Text, bool Bold, bool Bullet, bool Red) : Block;

    private sealed record Table(string? Caption, List<string[]> Head, List<(string[] Cells, string? Class)> Rows) : Block;

    private sealed record Figure(string Svg) : Block;

    /// <summary>Fim da capa: o que vem depois começa em outra página, depois do sumário.</summary>
    private sealed record CoverEnd : Block;

    /// <summary>Bloco que não se parte (assinatura): começa noutra página se não couber a altura dada.</summary>
    private sealed record Keep(float Height) : Block;

    /// <summary>Grava o PDF do HTML do memorial.</summary>
    public static void Write(string html, Stream output)
    {
        var blocks = Parse(html);
        var title = blocks.OfType<Heading>().FirstOrDefault(h => h.Level == 1)?.Text ?? "Memorial";
        var work = blocks.OfType<Para>().Select(p => p.Text).FirstOrDefault(t => t.StartsWith("Obra:", StringComparison.Ordinal))?["Obra:".Length..].Trim();
        var revision = blocks.OfType<Para>().Select(p => p.Text).FirstOrDefault(t => t.StartsWith("Revisão:", StringComparison.Ordinal))?["Revisão:".Length..].Trim();
        var header = work is null || work.StartsWith('(') ? title : $"{work} — {title}";
        var rev = revision is null || revision.StartsWith('(') ? "" : "Rev. " + revision;
        var chapters = blocks.OfType<Heading>().Where(h => h.Level == 2).Select(h => h.Text).ToList();
        // Duas passadas: a primeira só conta em que página cai cada capítulo e o total, para o sumário e o "Página n de N".
        Writer dry;
        using (var counting = SKDocument.CreatePdf(Stream.Null))
        {
            dry = new Writer(counting, header, rev, chapters, null, 0);
            dry.Run(blocks);
            counting.Close();
        }

        using var stream = new SKManagedWStream(output);
        using var document = SKDocument.CreatePdf(stream, new SKDocumentPdfMetadata { Title = header, Creator = "Reação", Producer = "Reação" });
        new Writer(document, header, rev, chapters, dry.ChapterPages, dry.Pages).Run(blocks);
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
        var svgStart = -1;
        string? section = null;
        var redItem = false;

        void Flush()
        {
            var t = Regex.Replace(text.ToString(), @"[ \t\r\f]+", " ").Replace(" \n", "\n").Replace("\n ", "\n").Trim();
            text.Clear();
            if (t.Length == 0)
                return;
            blocks.Add(heading > 0 ? new Heading(heading, t) : new Para(t, bold, bullet, red));
            red = redItem;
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
                        svgStart = m.Index;
                        if (m.Groups[3].Value.TrimEnd().EndsWith('/'))
                            break; // figura vazia
                        skip = true;
                    }
                    else if (svgStart >= 0)
                    {
                        blocks.Add(new Figure(html[svgStart..(m.Index + m.Length)]));
                        svgStart = -1;
                        skip = false;
                    }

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
                case "section":
                    Flush();
                    if (!closing)
                    {
                        section = cls;
                        if (cls == "assinatura")
                            blocks.Add(new Keep(130));
                    }
                    else
                    {
                        if (section == "capa")
                            blocks.Add(new CoverEnd());
                        section = null;
                    }

                    break;
                case "li":
                    Flush();
                    bullet = !closing;
                    redItem = !closing && cls == "falha";
                    red = redItem;
                    break;
                case "br":
                    text.Append('\n');
                    break;
                case "span" when !closing && cls == "falha":
                    red = true; // vale para o parágrafo; Flush desliga (a tag de fechamento não traz a classe)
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

    /// <summary>Atributos de uma forma do SVG como a figura do PDF os lê (para os testes).</summary>
    internal static IReadOnlyDictionary<string, string> SvgAttributes(string tag) =>
        Writer.Attributes().Matches(tag).ToDictionary(x => x.Groups[1].Value, x => x.Groups[2].Value);

    private sealed partial class Writer(SKDocument document, string header, string revision, IReadOnlyList<string> chapters,
        IReadOnlyList<int>? chapterPages, int totalPages)
    {
        private readonly SKTypeface _regular = Face(SKFontStyle.Normal);
        private readonly SKTypeface _boldFace = Face(SKFontStyle.Bold);
        private SKCanvas? _canvas;
        private float _y;
        private int _page;
        private readonly List<int> _chapterPages = [];
        private int _chapterIndex;

        // Títulos dos elementos (h3 das verificações por extenso): a linha da tabela com o mesmo elemento leva até ele.
        private Dictionary<string, string> _elements = [];
        private readonly HashSet<string> _placed = [];
        private bool _hasContents;

        /// <summary>Página de cada capítulo (h2), na ordem.</summary>
        public IReadOnlyList<int> ChapterPages => _chapterPages;

        /// <summary>Total de páginas.</summary>
        public int Pages => _page;

        // Sumário: 40 capítulos por página.
        private int TocPages => chapters.Count == 0 ? 0 : (chapters.Count + 39) / 40;

        // Fonte com acentos, gregas (γ, α, φ) e ≤: Arial no Windows, DejaVu no Linux, a padrão no resto.
        private static SKTypeface Face(SKFontStyle style) =>
            new[] { "Arial", "DejaVu Sans", "Liberation Sans", "Helvetica" }.Select(n => SKTypeface.FromFamilyName(n, style))
                .FirstOrDefault(t => t is not null && t.ContainsGlyph('γ')) ?? SKTypeface.FromFamilyName(null, style);

        public void Run(IReadOnlyList<Block> blocks)
        {
            NewPage();
            var cover = blocks.Any(x => x is CoverEnd); // HTML sem capa começa direto no texto
            _hasContents = cover && TocPages > 0;
            _elements = ElementTargets(blocks);
            for (var i = 0; i < blocks.Count; i++)
            {
                var b = blocks[i];
                switch (b)
                {
                    case Heading h:
                        if (h.Level == 1 && cover)
                        {
                            // Título da capa, mais abaixo e maior; sobe o que for preciso para a capa caber numa página (premissas
                            // longas do galpão IBLab jogavam duas linhas numa página 2 quase vazia, 01/01/2027).
                            var coverFont = new SKFont(_regular, 11f);
                            var rest = blocks.Skip(i + 1).TakeWhile(x => x is not CoverEnd).OfType<Para>()
                                .Sum(x => 6 + Wrap(x.Text, coverFont, PageWidth - 2 * Margin - (x.Bullet ? 12 : 0)).Count * 11f * 1.3f);
                            _y = Math.Clamp(Bottom - 24 * 1.3f - 24 - rest, Margin, 220); // título de 24 pt e o espaço abaixo dele
                            Text(h.Text, Margin, PageWidth - Margin, new SKFont(_boldFace, 24), SKColors.Black);
                            _y += 24;
                            break;
                        }

                        var size = h.Level switch { 1 => 17f, 2 => 13.5f, _ => 11f };
                        // Título não fica sozinho no pé da página, nem separado da figura que vem logo depois.
                        // Sem figura, o título do elemento leva junto o começo do que vem (linha de texto e as primeiras da tabela).
                        // O título da assinatura vai junto com ela.
                        var after = i + 1 < blocks.Count ? blocks[i + 1] : null;
                        Space(h.Level == 3 ? 6 : 12, size * 2.6f + after switch { Figure next => FigureHeight(next.Svg), Keep k => k.Height, _ => h.Level == 3 ? 90 : 0 });
                        if (h.Level == 2)
                        {
                            _chapterPages.Add(_page);
                            _canvas!.DrawNamedDestinationAnnotation(new SKPoint(Margin, _y), "c" + _chapterIndex++);
                        }

                        var top = _y;
                        // Elemento das verificações: destino das linhas das tabelas, com a volta ao sumário à direita.
                        var element = h.Level == 3 && _placed.Add(h.Text);
                        Text(h.Text, Margin, PageWidth - Margin - (element && _hasContents ? 60 : 0), new SKFont(_boldFace, size), SKColors.Black);
                        if (element)
                        {
                            _canvas!.DrawNamedDestinationAnnotation(new SKPoint(Margin, top), Target(h.Text));
                            if (_hasContents)
                            {
                                var back = new SKFont(_regular, 7.5f);
                                using var blue = Paint(Link);
                                _canvas.DrawText("↑ Sumário", PageWidth - Margin, top + size, SKTextAlign.Right, back, blue);
                                _canvas.DrawLinkDestinationAnnotation(new SKRect(PageWidth - Margin - 50, top, PageWidth - Margin, top + size * 1.3f), "sumario");
                            }
                        }

                        _y += 3;
                        break;
                    case Para p:
                        var indent = p.Bullet ? 12f : 0f;
                        var font = new SKFont(p.Bold ? _boldFace : _regular, cover ? 11f : 9f);
                        // Título de verificação em negrito não fica no pé da página longe da tabela dos valores (até a fórmula).
                        var tableNext = p.Bold && !cover && blocks.Skip(i + 1).Take(2).Any(x => x is Table);
                        Space(cover ? 6 : 2, tableNext ? 60 : 12);
                        if (p.Bullet)
                            _canvas!.DrawText("•", Margin + 2, _y + 9, SKTextAlign.Left, font, Paint(SKColors.Black));
                        Text(p.Text, Margin + indent, PageWidth - Margin, font, p.Red ? new SKColor(0xC6, 0x28, 0x28) : SKColors.Black);
                        break;
                    case CoverEnd:
                        cover = false;
                        Contents();
                        NewPage();
                        break;
                    case Keep k:
                        Space(0, k.Height);
                        break;
                    case Table t:
                        DrawTable(t);
                        break;
                    case Figure f:
                        DrawFigure(f.Svg);
                        break;
                }
            }

            Footer();
            document.EndPage();
        }

        // Sumário com o número da página de cada capítulo (da primeira passada; nela os números ficam em branco).
        private void Contents()
        {
            for (var page = 0; page < TocPages; page++)
            {
                NewPage();
                if (page == 0)
                {
                    _canvas!.DrawNamedDestinationAnnotation(new SKPoint(Margin, _y), "sumario");
                    Text("Sumário", Margin, PageWidth - Margin, new SKFont(_boldFace, 15), SKColors.Black);
                    _y += 6;
                }

                var font = new SKFont(_regular, 10);
                using var ink = Paint(SKColors.Black);
                using var dots = Paint(SKColors.Gray);
                foreach (var (title, i) in chapters.Select((t, i) => (t, i)).Skip(page * 40).Take(40))
                {
                    var number = chapterPages is { } pages && i < pages.Count ? pages[i].ToString(System.Globalization.CultureInfo.InvariantCulture) : "";
                    var shown = title;
                    while (font.MeasureText(shown) > PageWidth - 2 * Margin - 60 && shown.Length > 4)
                        shown = shown[..^4] + "…";
                    _canvas!.DrawText(shown, Margin, _y + 10, SKTextAlign.Left, font, ink);
                    var from = Margin + font.MeasureText(shown) + 4;
                    var to = PageWidth - Margin - 24;
                    for (var x = from; x < to; x += 4)
                        _canvas.DrawText(".", x, _y + 10, SKTextAlign.Left, font, dots);
                    _canvas.DrawText(number, PageWidth - Margin, _y + 10, SKTextAlign.Right, font, ink);
                    _canvas.DrawLinkDestinationAnnotation(new SKRect(Margin, _y, PageWidth - Margin, _y + 14), "c" + i); // clique leva ao capítulo
                    _y += 15;
                }
            }
        }

        private static readonly SKColor Link = new(0x15, 0x55, 0xB0);

        private static string Target(string heading) => "e:" + heading;

        // Nome do elemento -> título do h3. O título é "Grupo: Nome" com mais de um grupo, senão só o nome; nome repetido em
        // dois grupos só liga pela legenda da tabela (o grupo).
        private static Dictionary<string, string> ElementTargets(IReadOnlyList<Block> blocks)
        {
            var map = new Dictionary<string, string>(StringComparer.Ordinal);
            var byName = new Dictionary<string, string?>(StringComparer.Ordinal);
            foreach (var h in blocks.OfType<Heading>().Where(h => h.Level == 3))
            {
                map.TryAdd(h.Text, h.Text);
                var name = h.Text.LastIndexOf(": ", StringComparison.Ordinal) is var k and >= 0 ? h.Text[(k + 2)..] : h.Text;
                byName[name] = byName.TryGetValue(name, out var seen) && seen != h.Text ? null : h.Text;
            }

            foreach (var (name, heading) in byName)
                if (heading is not null)
                    map.TryAdd(name, heading);
            return map;
        }

        private string? TargetOf(string? caption, string[] cells)
        {
            if (cells.Length == 0 || cells[0].Length == 0)
                return null;
            return (caption is { Length: > 0 } && _elements.TryGetValue(caption + ": " + cells[0], out var h)) || _elements.TryGetValue(cells[0], out h) ? Target(h) : null;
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
            if (_page == 1)
                return; // capa sem cabeçalho
            // Cabeçalho: obra e título à esquerda, revisão à direita, com um traço embaixo.
            var font = new SKFont(_regular, 8);
            using var gray = Paint(SKColors.Gray);
            var shown = header;
            while (font.MeasureText(shown) > PageWidth - 2 * Margin - 80 && shown.Length > 4)
                shown = shown[..^4] + "…";
            _canvas.DrawText(shown, Margin, Margin - 18, SKTextAlign.Left, font, gray);
            _canvas.DrawText(revision, PageWidth - Margin, Margin - 18, SKTextAlign.Right, font, gray);
            using var rule = new SKPaint { Color = SKColors.LightGray, StrokeWidth = 0.5f };
            _canvas.DrawLine(Margin, Margin - 12, PageWidth - Margin, Margin - 12, rule);
        }

        private void Footer()
        {
            using var gray = Paint(SKColors.Gray);
            var font = new SKFont(_regular, 8);
            _canvas!.DrawText(totalPages > 0 ? $"Página {_page} de {totalPages}" : $"Página {_page}", PageWidth - Margin, PageHeight - Margin / 2, SKTextAlign.Right, font, gray);
            if (_page > 1)
                _canvas.DrawText("Reação — memorial gerado pelo programa", Margin, PageHeight - Margin / 2, SKTextAlign.Left, font, gray);
        }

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

        [GeneratedRegex(@"<(rect|polygon|line|circle|text)\b([^>]*?)(?:/>|>(.*?)</text>)", RegexOptions.Singleline)]
        private static partial Regex Shapes();

        // Nome com dígito (x1, y2 da linha): sem ele as linhas saíam todas no canto, de comprimento zero.
        [GeneratedRegex(@"([a-zA-Z][a-zA-Z0-9-]*)=""([^""]*)""")]
        internal static partial Regex Attributes();

        // Figura inteira na página (nunca cortada): reduz para caber na largura e em meia página, e passa de página se preciso.
        private static double D(string? v) =>
            double.TryParse(v, System.Globalization.NumberStyles.Float, System.Globalization.CultureInfo.InvariantCulture, out var d) ? d : 0;

        // Caixa da figura e a escala para caber na largura e em meia página.
        private static (double[] Box, float Scale)? Fit(string svg)
        {
            var root = Attributes().Matches(svg[..svg.IndexOf('>')]).ToDictionary(a => a.Groups[1].Value, a => a.Groups[2].Value);
            var box = root.TryGetValue("viewBox", out var vb) ? vb.Split(' ', StringSplitOptions.RemoveEmptyEntries).Select(D).ToArray() : [0, 0, D(root.GetValueOrDefault("width")), D(root.GetValueOrDefault("height"))];
            if (box.Length < 4 || box[2] <= 0 || box[3] <= 0)
                return null;
            return (box, (float)Math.Min(1, Math.Min((PageWidth - 2 * Margin) / box[2], (PageHeight - 2 * Margin) / 2 / box[3])));
        }

        // Nomes de cor que as figuras usam (o Skia só lê #rrggbb).
        private static SKColor? Named(string c) => c switch
        {
            "black" => SKColors.Black, "white" => SKColors.White, "red" => SKColors.Red, "blue" => SKColors.Blue,
            "gray" or "grey" => SKColors.Gray, "green" => SKColors.Green, "orange" => SKColors.Orange,
            _ => null,
        };

        /// <summary>Altura que a figura ocupa na página (o título antes dela não fica sozinho no pé).</summary>
        public static float FigureHeight(string svg) => Fit(svg) is { } fit ? (float)fit.Box[3] * fit.Scale + 6 : 0;

        private void DrawFigure(string svg)
        {
            if (Fit(svg) is not { } fit)
                return;
            var (box, scale) = fit;
            var h = (float)box[3] * scale;
            Space(6, h);
            if (chapterPages is null)
            {
                _y += h + 4; // primeira passada: só conta as páginas
                return;
            }

            var canvas = _canvas!;
            canvas.Save();
            canvas.Translate(Margin, _y);
            canvas.Scale(scale);
            canvas.Translate((float)-box[0], (float)-box[1]);
            foreach (Match shape in Shapes().Matches(svg))
            {
                var a = Attributes().Matches(shape.Groups[2].Value).ToDictionary(x => x.Groups[1].Value, x => x.Groups[2].Value);
                float V(string key) => (float)D(a.GetValueOrDefault(key));
                SKColor? Color(string key) => a.TryGetValue(key, out var c) && c != "none" ? Named(c) ?? (SKColor.TryParse(c, out var color) ? color : null) : null;
                using var fill = Color("fill") is { } fc ? new SKPaint { Color = fc, IsAntialias = true } : null;
                using var stroke = Color("stroke") is { } sc ? new SKPaint { Color = sc, IsStroke = true, StrokeWidth = Math.Max(0.3f, a.ContainsKey("stroke-width") ? V("stroke-width") : 1), IsAntialias = true } : null;
                switch (shape.Groups[1].Value)
                {
                    case "rect":
                        var r = SKRect.Create(V("x"), V("y"), V("width"), V("height"));
                        if (fill is not null) canvas.DrawRect(r, fill);
                        if (stroke is not null) canvas.DrawRect(r, stroke);
                        break;
                    case "polygon":
                        var pts = a.GetValueOrDefault("points", "").Split([' ', ','], StringSplitOptions.RemoveEmptyEntries).Select(p => (float)D(p)).ToArray();
                        if (pts.Length < 6)
                            break;
                        using (var path = new SKPath())
                        {
                            path.MoveTo(pts[0], pts[1]);
                            for (var i = 2; i + 1 < pts.Length; i += 2)
                                path.LineTo(pts[i], pts[i + 1]);
                            path.Close();
                            if (fill is not null) canvas.DrawPath(path, fill);
                            if (stroke is not null) canvas.DrawPath(path, stroke);
                        }

                        break;
                    case "line":
                        if (stroke is not null) canvas.DrawLine(V("x1"), V("y1"), V("x2"), V("y2"), stroke);
                        break;
                    case "circle":
                        if (fill is not null) canvas.DrawCircle(V("cx"), V("cy"), V("r"), fill);
                        if (stroke is not null) canvas.DrawCircle(V("cx"), V("cy"), V("r"), stroke);
                        break;
                    case "text":
                        var size = a.ContainsKey("font-size") ? V("font-size") : 10;
                        var align = a.GetValueOrDefault("text-anchor") switch { "middle" => SKTextAlign.Center, "end" => SKTextAlign.Right, _ => SKTextAlign.Left };
                        using (var ink = Paint(Color("fill") ?? SKColors.Black))
                            canvas.DrawText(WebUtility.HtmlDecode(shape.Groups[3].Value), V("x"), V("y"), align, new SKFont(_regular, size), ink);
                        break;
                }
            }

            canvas.Restore();
            _y += h + 4;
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
            least = least.Select(w => Math.Min(w, width * 0.4f)).ToArray();
            natural = natural.Select((w, c) => Math.Max(w, least[c])).ToArray();
            // A palavra mais longa de cada coluna primeiro; o que sobra da página vai pelo excesso do texto natural. Escalar
            // tudo junto partia "rótula" e "Apoio" nas colunas estreitas das tabelas largas (reações de apoio).
            var extra = natural.Sum() - least.Sum();
            var widths = least.Sum() >= width || extra <= 0
                ? natural.Select(w => w * width / natural.Sum()).ToArray()
                : natural.Select((w, c) => least[c] + (w - least[c]) * Math.Min(1, (width - least.Sum()) / extra)).ToArray();
            if (widths.Sum() < width)
                widths = widths.Select(w => w * width / widths.Sum()).ToArray();
            const float pad = 2.5f;
            var line = font.Size * 1.25f;

            // Título, cabeçalho e a primeira linha juntos: o cabeçalho sozinho no pé da página saía sem nenhuma linha.
            Space(6, (t.Caption is { Length: > 0 } ? 14 : 0) + t.Head.Sum(h => RowHeight(h, headFont)) + (t.Rows.Count > 0 ? RowHeight(t.Rows[0].Cells, font) : 0));
            if (t.Caption is { Length: > 0 } caption)
                Text(caption, Margin, PageWidth - Margin, new SKFont(_boldFace, 9), SKColors.Black);

            float RowHeight(string[] cells, SKFont f) =>
                2 * pad + line * Enumerable.Range(0, cells.Length).Select(c => Wrap(cells[c], f, widths[Math.Min(c, columns - 1)] - 2 * pad).Count).DefaultIfEmpty(1).Max();

            void Row(string[] cells, SKFont f, SKColor? fill, string? target = null)
            {
                var h = RowHeight(cells, f);
                if (_y + h > Bottom)
                {
                    NewPage();
                    if (t.Caption is { Length: > 0 } title) // título e cabeçalho repetidos na página seguinte
                        Text(title + " (continuação)", Margin, PageWidth - Margin, new SKFont(_boldFace, 9), SKColors.Black);
                    foreach (var head in t.Head)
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
                        if (c == 0 && target is not null)
                            _canvas.DrawLinkDestinationAnnotation(rect, target);
                        using var ink = c == 0 && target is not null ? Paint(Link) : null;
                        foreach (var l in Wrap(cells[c], f, w - 2 * pad))
                        {
                            _canvas.DrawText(l, x + pad, ty, SKTextAlign.Left, f, ink ?? text);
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
                Row(cells, font, cls switch { "falha" => new SKColor(0xFB, 0xDA, 0xDA), "pendente" => new SKColor(0xFD, 0xEB, 0xD0), _ => null }, TargetOf(t.Caption, cells));
            _y += 4;
        }
    }
}
