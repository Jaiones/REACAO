using Autodesk.Revit.DB;
using Autodesk.Revit.DB.Structure;
using Reacao.Interop.Revit;
using static Reacao.Revit.RebarSheet;

namespace Reacao.Revit;

/// <summary>
/// Último passo de toda folha: mede o que o Revit desenhou e tira de cima do carimbo e uns dos outros as vistas, os títulos, a tabela e
/// as etiquetas. Só move elementos do Revit; não desenha nada.
/// </summary>
internal static class SheetArrange
{
    /// <summary>Folga (mm) entre um desenho e outro na folha.</summary>
    private const double Gap = 4;

    /// <summary>Monta a folha com <paramref name="make"/> e a arruma. O que não couber é refeito em escala menor.</summary>
    /// <param name="before">Avisos de antes da folha.</param>
    /// <param name="make">Cria a folha usando só a fração pedida do campo livre, e devolve a folha e o campo inteiro.</param>
    internal static (ViewSheet Sheet, IReadOnlyList<string> Warnings) Compose(Document doc, string title, List<string> before, Func<double, List<string>, (ViewSheet Sheet, RevitSheetArea Area)> make)
    {
        double[] parts = [1, 0.8, 0.6];
        foreach (var part in parts)
        {
            var warnings = new List<string>(before);
            using var all = new TransactionGroup(doc, title);
            all.Start();
            var (sheet, area) = make(part, warnings);
            var fits = true;
            Do(doc, "Arranjo da folha", () => fits = Arrange(doc, sheet, area, warnings));
            if (!fits && part > parts[^1])
            {
                all.RollBack();
                continue;
            }

            if (!fits)
                warnings.Add(TooBig);
            all.Assimilate();
            return (sheet, warnings);
        }

        throw new InvalidOperationException(TooBig);
    }

    /// <summary>A parte de cima e à esquerda do campo livre, para o desenho escolher uma escala menor.</summary>
    internal static RevitSheetArea Part(RevitSheetArea area, double part) => new(area.X, area.Y + area.Height * (1 - part), area.Width * part, area.Height * part);

    private static bool Arrange(Document doc, ViewSheet sheet, RevitSheetArea area, List<string> warnings)
    {
        doc.Regenerate();
        var ports = sheet.GetAllViewports().Select(doc.GetElement).Cast<Viewport>().ToList();
        // A planta dos pilares fica por cima da de forma e anda com ela.
        string NameOf(Viewport port) => doc.GetElement(port.ViewId).Name;
        var above = ports.Where(p => ports.Exists(o => NameOf(o) + FormSheet.OnTop == NameOf(p))).ToDictionary(NameOf);
        ports.RemoveAll(above.ContainsValue);
        foreach (var port in ports)
        {
            // A planta de lajes já escolhe o lugar das etiquetas, contando as barras e as aberturas.
            if (doc.GetElement(port.ViewId) is View view and not ViewPlan)
                Try(warnings, $"Lugar das etiquetas em {view.Name}", () => Labels(doc, view));
        }

        doc.Regenerate();
        var (moves, blocks) = (new List<Action<XYZ>>(), new List<IReadOnlyList<RevitSheetArea>>());
        // Os títulos que estavam na mesma linha seguem nela.
        foreach (var row in ports.Select(p => (Port: p, Body: On(p.GetBoxOutline()), Title: On(p.GetLabelOutline()))).GroupBy(p => Math.Round(p.Title.Y)))
        {
            var step = row.Select(p => Outside(p.Body, p.Title)).MaxBy(Math.Abs);
            foreach (var (port, body, title) in row)
            {
                if (step != 0 && title.Width > 0)
                    port.LabelOffset += new XYZ(0, Paper(step), 0);
                blocks.Add(title.Width > 0 ? [body, title with { Y = title.Y + step }] : [body]);
                moves.Add(by =>
                {
                    port.SetBoxCenter(port.GetBoxCenter() + by);
                    if (above.TryGetValue(NameOf(port) + FormSheet.OnTop, out var top))
                        top.SetBoxCenter(top.GetBoxCenter() + by);
                });
            }
        }

        using var collector = new FilteredElementCollector(doc, sheet.Id);
        foreach (var table in collector.OfClass(typeof(ScheduleSheetInstance)).Cast<ScheduleSheetInstance>().Where(t => !t.IsTitleblockRevisionSchedule).ToList())
        {
            using var box = table.get_BoundingBox(sheet);
            if (box is null)
                continue;
            blocks.Add([On(new Outline(box.Min, box.Max))]);
            moves.Add(by => table.Point += by);
        }

        var shifts = RevitSheetLayout.Arrange(new(area.X + Gap, area.Y + Gap, area.Width - 2 * Gap, area.Height - 2 * Gap), blocks, Gap);
        foreach (var (move, shift) in moves.Zip(shifts))
        {
            if (shift is var (x, y) && (x, y) != (0, 0))
                move(new XYZ(Paper(x), Paper(y), 0));
        }

        // Fixadas na folha, para um arrasto não separar as duas.
        foreach (var port in ports.Where(p => above.ContainsKey(NameOf(p) + FormSheet.OnTop)).Concat(above.Values))
            port.Pinned = true;
        return !shifts.Contains(null);
    }

    /// <summary>Quanto subir ou descer o título que está sobre o próprio desenho, para o lado mais perto; zero se não está.</summary>
    private static double Outside(RevitSheetArea body, RevitSheetArea title)
    {
        if (title.Width <= 0 || !RevitSheetLayout.Touches(body, title, 0))
            return 0;
        var (down, up) = (body.Y - Gap - title.Y - title.Height, body.Y + body.Height + Gap - title.Y);
        return -down < up ? down : up;
    }

    /// <summary>Afasta as etiquetas de cima dos textos de cota, das marcas de corte e umas das outras.</summary>
    internal static void Labels(Document doc, View view)
    {
        List<T> In<T>() where T : Element
        {
            using var collector = new FilteredElementCollector(doc, view.Id);
            return collector.OfClass(typeof(T)).Cast<T>().ToList();
        }

        bool Slanted(IndependentTag tag) => tag.GetTaggedLocalElements().OfType<FamilyInstance>().FirstOrDefault() is { } bar && ModelReader.EndsOf(bar) is var (from, to)
            && Math.Min(Math.Abs((to - from).DotProduct(view.RightDirection)), Math.Abs((to - from).DotProduct(view.UpDirection))) > 0.1 * from.DistanceTo(to);

        var (texts, labels, tags) = (new List<RevitSheetArea>(), new List<(RevitSheetArea, bool)>(), new List<IndependentTag>());
        // A etiqueta da faixa de estribos anda com a cota dela: fica onde está.
        var fixedTags = In<MultiReferenceAnnotation>().Select(a => a.TagId).ToHashSet();
        using (var measure = new SubTransaction(doc))
        {
            // Com a linha de chamada, o contorno da etiqueta não é o do texto.
            measure.Start();
            // O detalhe de dobra também vem como etiqueta, mas é desenho: fica no lugar.
            // A de barra inclinada acompanha a barra: a caixa reta dela é bem maior que o texto e afastaria o que não se toca.
            var own = In<IndependentTag>().Where(t => !RebarBendingDetail.IsBendingDetail(t) && !Slanted(t)).ToList();
            foreach (var tag in own.Where(t => t.HasLeader))
                tag.HasLeader = false;
            doc.Regenerate();
            foreach (var tag in own)
            {
                if (Box(tag, view) is not { } box)
                    continue;
                if (fixedTags.Contains(tag.Id))
                {
                    texts.Add(box);
                    continue;
                }

                labels.Add((box, tag.TagOrientation == TagOrientation.Vertical));
                tags.Add(tag);
            }

            measure.RollBack();
        }

        foreach (var dimension in In<Dimension>().Where(d => d is not SpotDimension))
        {
            var parts = TextsOf(dimension);
            var upright = dimension.Curve is Line line && Math.Abs(line.Direction.DotProduct(view.UpDirection)) > 0.7;
            foreach (var (at, text) in parts)
            {
                if (at is null || string.IsNullOrEmpty(text))
                    continue;
                // O ponto do texto fica no meio da base dele. O texto é de 2,5 mm.
                var (x, y, length) = (Along(at, view.RightDirection, view), Along(at, view.UpDirection, view), 2.2 * text.Length);
                texts.Add(upright ? new(x - 3.5, y - length / 2, 4, length) : new(x - length / 2, y - 0.5, length, 4));
            }
        }

        texts.AddRange(In<SpotDimension>().Select(s => Box(s, view)).OfType<RevitSheetArea>());
        using var marks = new FilteredElementCollector(doc, view.Id);
        texts.AddRange(marks.OfCategory(BuiltInCategory.OST_Viewers).ToList().Select(m => Box(m, view)).OfType<RevitSheetArea>());
        using var all = new FilteredElementCollector(doc, view.Id);
        var drawings = all.ToList().Where(RebarBendingDetail.IsBendingDetail).Select(d => Box(d, view)).OfType<RevitSheetArea>().ToList();

        foreach (var (tag, (x, y)) in tags.Zip(RevitSheetLayout.Separate(labels, texts, drawings, 0.5)))
        {
            if ((x, y) != (0, 0))
                tag.TagHeadPosition += (view.RightDirection * Paper(x) + view.UpDirection * Paper(y)) * view.Scale;
        }

        // A inclinada que cai sobre outra etiqueta ou cota, e a reta que cai sobre uma barra inclinada, passam para o outro lado da barra delas.
        doc.Regenerate();
        var boxes = texts.Concat(tags.Select(t => Box(t, view)).OfType<RevitSheetArea>()).ToList();
        var beside = In<IndependentTag>().Where(t => !t.HasLeader && !RebarBendingDetail.IsBendingDetail(t)).Select(t => (Tag: t, Bar: t.GetTaggedLocalElements().OfType<FamilyInstance>().FirstOrDefault()))
            .Where(t => t.Bar is not null && ModelReader.EndsOf(t.Bar) is var (a, z) && InPlane(view, a).DistanceTo(InPlane(view, z)) > 0.1 * a.DistanceTo(z)).Select(t =>
            {
                var (from, to) = ModelReader.EndsOf(t.Bar!)!.Value;
                var (start, end, head) = (InPlane(view, from), InPlane(view, to), InPlane(view, t.Tag.TagHeadPosition));
                var along = (end - start).Normalize();
                return (t.Tag, Start: start, End: end, Along: along, Off: head - start - along * (head - start).DotProduct(along), Slanted: Slanted(t.Tag));
            }).ToList();
        foreach (var t in beside)
        {
            var half = t.Along * (Paper(t.Tag.TagText.Length * 0.9) * view.Scale);
            // O meio do texto fica a uns 2 mm da borda da barra dele.
            bool OnBar(XYZ p) => beside.Exists(b => b.Slanted && b.Tag.Id != t.Tag.Id && (p - b.Start).DotProduct(b.Along) is var s && s > 0 && s < b.Start.DistanceTo(b.End)
                && (p - b.Start - b.Along * s).GetLength() < b.Off.GetLength() - Paper(0.4) * view.Scale);
            bool OnText(XYZ p) => (Along(p, view.RightDirection, view), Along(p, view.UpDirection, view)) is var (x, y)
                && boxes.Exists(o => x > o.X - 1.3 && x < o.X + o.Width + 1.3 && y > o.Y - 1.3 && y < o.Y + o.Height + 1.3);
            bool Clear(XYZ at) => !new[] { -1, -0.5, 0, 0.5, 1 }.Select(k => at + half * k).Any(p => OnBar(p) || (t.Slanted && OnText(p)));
            var head = InPlane(view, t.Tag.TagHeadPosition);
            if (!Clear(head) && Clear(head - t.Off * 2))
                t.Tag.TagHeadPosition -= t.Off * 2;
        }
    }

    /// <summary>Lugar e texto de cada trecho da cota; o Revit não diz o lugar do texto de vãos iguais.</summary>
    private static List<(XYZ? At, string? Text)> TextsOf(Dimension dimension)
    {
        try
        {
            return dimension.NumberOfSegments > 1 ? dimension.Segments.Cast<DimensionSegment>().Select(s => ((XYZ?)s.TextPosition, (string?)s.ValueString)).ToList()
                : [(dimension.TextPosition, dimension.ValueString)];
        }
        catch (Autodesk.Revit.Exceptions.InvalidOperationException)
        {
            return [];
        }
    }

    internal static double Along(XYZ point, XYZ along, View view) => Millimeters(point.DotProduct(along)) / view.Scale;

    /// <summary>Contorno do elemento na vista, em milímetros de papel; nulo se ele não aparece.</summary>
    internal static RevitSheetArea? Box(Element element, View view)
    {
        using var box = element.get_BoundingBox(view);
        if (box is null)
            return null;
        // A caixa é paralela aos eixos do modelo, e a vista pode ser girada: contam os oito cantos.
        var corners = new[] { box.Min.X, box.Max.X }.SelectMany(x => new[] { box.Min.Y, box.Max.Y }.SelectMany(y => new[] { box.Min.Z, box.Max.Z }.Select(z => box.Transform.OfPoint(new XYZ(x, y, z))))).ToList();
        var (across, up) = (corners.ConvertAll(c => Along(c, view.RightDirection, view)), corners.ConvertAll(c => Along(c, view.UpDirection, view)));
        return new(across.Min(), up.Min(), across.Max() - across.Min(), up.Max() - up.Min());
    }

    internal static RevitSheetArea On(Outline outline)
    {
        using (outline)
        {
            if (outline.IsEmpty)
                return default;
            var (min, max) = (outline.MinimumPoint, outline.MaximumPoint);
            return new(Millimeters(min.X), Millimeters(min.Y), Millimeters(max.X - min.X), Millimeters(max.Y - min.Y));
        }
    }
}
