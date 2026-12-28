using Autodesk.Revit.DB;
using Autodesk.Revit.DB.Structure;
using Reacao.Interop.Revit;
using static Reacao.Revit.RebarSheet;

namespace Reacao.Revit;

/// <summary>
/// Planta de forma de um pavimento (ADR 0180, 10.1f), no padrão que o João mandou: vigas, pilares e lajes com nome e seção, cotas em
/// cadeia entre os eixos e as tabelas de vigas, de pilares e de lajes à direita. É planta, etiqueta, cota e tabela do Revit: acompanha o modelo.
/// </summary>
public static class FormSheet
{
    /// <summary>Papel (mm) em volta do desenho, com as cotas e as bolas dos eixos, e coluna das tabelas à direita.</summary>
    private const double Around = 46, Title = 26, Tables = 110;

    /// <summary>Do desenho às linhas de cota (mm de papel): a cadeia entre os eixos e o total.</summary>
    private const double FirstChain = 9, SecondChain = 18;

    /// <summary>Papel (mm) para o título do corte e a folga em volta dele, e do desenho até a marca dele, depois das cotas.</summary>
    private const double CutSpace = 22, CutMark = 30;

    /// <summary>Pavimento da viga, do pilar que chega nele ou da laje; nulo se o elemento não é da estrutura.</summary>
    internal static Level? LevelOf(Element element) => element switch
    {
        FamilyInstance { StructuralType: StructuralType.Beam } => LevelIn(element, BuiltInParameter.INSTANCE_REFERENCE_LEVEL_PARAM),
        FamilyInstance { StructuralType: StructuralType.Column } => LevelIn(element, BuiltInParameter.FAMILY_TOP_LEVEL_PARAM),
        Floor floor when !ModelReader.IsFoundation(floor) => element.Document.GetElement(floor.LevelId) as Level,
        _ => null,
    };

    /// <summary>Níveis com viga ou laje do Reação, de baixo para cima.</summary>
    internal static List<Level> Levels(Document doc)
    {
        var used = ModelReader.Bars(doc).Where(b => b.StructuralType == StructuralType.Beam).Cast<Element>().Concat(ModelReader.Slabs(doc)).Select(LevelOf).OfType<Level>().Select(l => l.Id).ToHashSet();
        return ModelReader.Levels(doc).Where(l => used.Contains(l.Id)).ToList();
    }

    /// <summary>Cria a folha do pavimento; abre as próprias transações e, se algo falhar, desfaz todas.</summary>
    /// <param name="number">Número da folha; vazio = o seguinte ao maior do projeto.</param>
    /// <param name="titleBlock">Nome do tipo ou da família do carimbo; sem ele, o mais usado nas folhas do projeto.</param>
    /// <returns>A folha e o que ficou para conferir.</returns>
    public static (ViewSheet Sheet, IReadOnlyList<string> Warnings) Create(Document doc, Level level, string number = "", string titleBlock = "")
    {
        ArgumentNullException.ThrowIfNull(doc);
        ArgumentNullException.ThrowIfNull(level);
        var before = new List<string>();
        var found = PiecesOf(doc, level, before);
        var (beams, arriving, columns, floors, others, _) = found;
        var name = NameOf(level);
        using (var views = new FilteredElementCollector(doc))
        {
            if (views.OfClass(typeof(ViewPlan)).Any(v => v.Name == name))
                throw new InvalidOperationException($"{name}: a folha já existe e acompanha o modelo. Para refazer, apague a folha, as plantas, o corte e as tabelas dela.");
        }

        var block = TitleBlock(doc, titleBlock) ?? throw new InvalidOperationException("Não há carimbo carregado no projeto.");
        var lines = LinesOf(doc, block, before);
        PieceSheets.Titles(doc, before);
        return SheetArrange.Compose(doc, $"Folha: {name}", before, (part, warnings) =>
        {
            ViewSheet? sheet = null;
            var area = default(RevitSheetArea);
            var born = false;
            Do(doc, "Planta de forma", () =>
            {
                Name(beams, "V");
                Name(columns, "P");
                NameSlabs(floors);
                sheet = ViewSheet.Create(doc, block.Id);
                PieceSheets.Collect(sheet, warnings);
                sheet.Name = PieceSheets.LevelSheet("Forma", level);
                sheet.SheetNumber = number.Length > 0 ? number : PieceSheets.NextNumber(doc, sheet);
                doc.Regenerate();
                area = AreaOf(sheet, lines);
                born = Draw(doc, sheet, area, part, name, level, found, warnings);
            });

            var tables = new List<ViewSchedule>();
            Do(doc, "Tabelas da forma", () =>
            {
                if (beams.Count > 0)
                    Try(warnings, "Tabela de vigas", () => tables.Add(Table(doc, BuiltInCategory.OST_StructuralFraming, $"Vigas - {level.Name}", BuiltInParameter.INSTANCE_REFERENCE_LEVEL_PARAM, level, warnings)));
                if (arriving.Count > 0)
                    Try(warnings, "Tabela de pilares", () => tables.Add(Table(doc, BuiltInCategory.OST_StructuralColumns, $"Pilares - {level.Name}", BuiltInParameter.SCHEDULE_TOP_LEVEL_PARAM, level, warnings, FormData.Top)));
                if (born)
                    Try(warnings, "Tabela de pilares que nascem", () => tables.Add(Table(doc, BuiltInCategory.OST_StructuralColumns, $"Pilares que nascem - {level.Name}", BuiltInParameter.SCHEDULE_BASE_LEVEL_PARAM, level, warnings, FormData.Base, FormData.Born)));
                if (floors.Count > 0)
                    Try(warnings, "Tabela de lajes", () => tables.Add(Table(doc, BuiltInCategory.OST_Floors, $"Lajes - {level.Name}", BuiltInParameter.SCHEDULE_LEVEL_PARAM, level, warnings, form: floors.Exists(FormData.IsCast))));
            });
            Do(doc, "Legenda da forma", () => Try(warnings, "Legenda da forma", () => tables.Add(Legend(doc, level))));
            var top = area.Y + area.Height - 6;
            foreach (var table in tables)
            {
                ScheduleSheetInstance? copy = null;
                // Em transação própria: a cópia só tem tamanho depois de gravada.
                Do(doc, $"{table.Name} na folha", () => copy = ScheduleSheetInstance.Create(doc, sheet!.Id, table.Id, new XYZ(Paper(area.X + area.Width - Tables - 6), Paper(top), 0)));
                using var box = copy!.get_BoundingBox(sheet);
                if (box is not null)
                    top = Millimeters(box.Min.Y) - 8;
            }

            return (sheet!, area);
        });
    }

    /// <summary>Peças da planta de forma de um pavimento.</summary>
    /// <param name="Arriving">Pilares que chegam no pavimento.</param>
    /// <param name="Columns">Os que chegam e os que saem dele sem outro embaixo.</param>
    /// <param name="Others">O que fica escondido na planta.</param>
    /// <param name="Runs">Todos os pilares da estrutura, de todos os níveis.</param>
    private sealed record Pieces(List<FamilyInstance> Beams, List<FamilyInstance> Arriving, List<FamilyInstance> Columns, List<Floor> Floors, HashSet<ElementId> Others, List<FamilyInstance> Runs);

    /// <summary>As barras que entram na planta do nível, todos os pilares da estrutura e o que fica escondido.</summary>
    internal static (List<FamilyInstance> Bars, List<FamilyInstance> Runs, HashSet<ElementId> Others) Structure(Document doc, Level level, List<string> warnings)
    {
        var all = ModelReader.Bars(doc);
        // No prédio de concreto a planta é dele; a estrutura metálica do mesmo nível fica escondida. No projeto sem concreto, a planta é de tudo.
        var bars = all.Where(b => b.StructuralMaterialType is StructuralMaterialType.Concrete or StructuralMaterialType.PrecastConcrete).ToList();
        var others = bars.Exists(b => LevelOf(b)?.Id == level.Id) ? all.Except(bars).Select(b => b.Id).ToHashSet() : [];
        if (others.Count == 0)
            bars = all;
        // O pilar que segue até sem número do Reação não morre.
        var runs = bars.Where(b => b.StructuralType == StructuralType.Column).ToList();
        // O que não veio do Reação, como a estrutura de outro prédio no mesmo nível, afastaria o desenho e sairia sem nome.
        if (bars.Exists(b => LevelOf(b)?.Id == level.Id && BarNumbers.Of(b) is not null) && bars.Where(b => BarNumbers.Of(b) is null).ToList() is { Count: > 0 } strange)
        {
            bars = bars.Except(strange).ToList();
            others.UnionWith(strange.Select(b => b.Id));
            if (strange.Count(b => LevelOf(b)?.Id == level.Id) is > 0 and var left)
                warnings.Add($"{level.Name}: {left} viga(s) ou pilar(es) do nível sem número do Reação ficaram fora da planta de forma.");
        }

        return (bars, runs, others);
    }

    private static Pieces PiecesOf(Document doc, Level level, List<string> warnings)
    {
        var (bars, runs, others) = Structure(doc, level, warnings);
        // A viga inclinada (escada, rampa) aparece se estiver na altura do pavimento, mas não manda na altura do corte.
        var beams = bars.Where(b => b.StructuralType == StructuralType.Beam && LevelOf(b)?.Id == level.Id && ModelReader.EndsOf(b) is var (a, z) && Math.Abs(a.Z - z.Z) < 0.1 * a.DistanceTo(z)).ToList();
        var floors = SlabSheet.OnLevel(doc, level.Id);
        if (beams.Count + floors.Count == 0)
            throw new InvalidOperationException($"O nível {level.Name} não tem viga nem laje.");
        // O pilar do pavimento é o que chega nele; o que nasce sem outro embaixo também se identifica.
        var lines = runs.ToDictionary(c => c.Id, FormData.RunOf);
        var arriving = bars.Where(b => b.StructuralType == StructuralType.Column && LevelOf(b)?.Id == level.Id).ToList();
        var columns = arriving.Concat(bars.Where(b => b.StructuralType == StructuralType.Column && LevelIn(b, BuiltInParameter.FAMILY_BASE_LEVEL_PARAM)?.Id == level.Id
            && !lines.Values.Any(c => RevitFormPieces.Follows(lines[b.Id], c)))).ToList();
        floors.AddRange(Unnumbered(doc, level, [.. beams, .. columns], others, warnings));
        return new(beams, arriving, columns, floors, others, runs);
    }

    private static string NameOf(Level level) => $"Forma {level.Name}";

    /// <summary>Fim do nome da planta só dos pilares, que vai por cima da outra.</summary>
    internal const string OnTop = " - pilares";

    /// <summary>Refaz, depois de receber o pacote, o que as plantas de forma já criadas mostram e o Revit não calcula; precisa de transação aberta.</summary>
    internal static void Refresh(Document doc, List<string> warnings)
    {
        using var collector = new FilteredElementCollector(doc);
        var plans = collector.OfClass(typeof(ViewPlan)).Cast<ViewPlan>().Where(v => !v.IsTemplate).ToLookup(v => v.Name);
        foreach (var level in Levels(doc))
        {
            foreach (var view in plans[NameOf(level)].Concat(plans[NameOf(level) + OnTop]))
                Try(warnings, $"Planta de forma {level.Name}", () =>
                {
                    var p = PiecesOf(doc, level, []);
                    FormData.Write(view, level, p.Beams, p.Columns, p.Floors, p.Runs, warnings);
                });
        }
    }

    /// <summary>
    /// Lajes do nível lançadas no Revit, sem número do Reação, em cima das vigas e pilares do desenho: sem elas faltariam a laje e o concreto
    /// que ela tira das vigas. Os outros pisos do nível, como o revestimento, ficam em <paramref name="hidden"/>.
    /// </summary>
    private static List<Floor> Unnumbered(Document doc, Level level, List<FamilyInstance> bars, HashSet<ElementId> hidden, List<string> warnings)
    {
        using var collector = new FilteredElementCollector(doc);
        var floors = collector.OfClass(typeof(Floor)).Cast<Floor>().Where(f => BarNumbers.Of(f) is null && !ModelReader.IsFoundation(f) && f.LevelId == level.Id).ToList();
        var corners = bars.SelectMany(Corners).ToList();
        bool Over(XYZ p) => corners.Count > 0 && p.X > corners.Min(c => c.X) && p.X < corners.Max(c => c.X) && p.Y > corners.Min(c => c.Y) && p.Y < corners.Max(c => c.Y);
        var here = floors.Where(f => f.get_Parameter(BuiltInParameter.FLOOR_PARAM_IS_STRUCTURAL)?.AsInteger() == 1 && doc.GetElement(f.SketchId) is Sketch && Over(Middle(SlabSheet.OutlineOf(f)))).ToList();
        hidden.UnionWith(floors.Except(here).Select(f => f.Id));
        if (here.Count > 0)
            warnings.Add($"{level.Name}: {here.Count} laje(s) sem número do Reação entraram na planta de forma e na tabela.");
        if (floors.Count > here.Count)
            warnings.Add($"{level.Name}: {floors.Count - here.Count} piso(s) sem a marca Estrutural ou fora das vigas do desenho ficaram fora da planta de forma.");
        return here;
    }

    /// <summary>A planta e o corte.</summary>
    /// <returns>Se algum pilar nasce no pavimento.</returns>
    private static bool Draw(Document doc, ViewSheet sheet, RevitSheetArea area, double part, string name, Level level, Pieces found, List<string> warnings)
    {
        var (beams, _, columns, floors, others, runs) = found;
        // Os pilares passam do pavimento: deles só vale o lugar em planta.
        var here = beams.SelectMany(Corners).Concat(floors.SelectMany(SlabSheet.OutlineOf)).ToList();
        var (low, high) = (here.Min(p => p.Z), here.Max(p => p.Z));
        var corners = here.Concat(columns.SelectMany(Corners).Select(p => new XYZ(p.X, p.Y, high))).ToList();
        var middle = Middle(corners);
        var view = SlabSheet.Plan(doc, level, low, high, name, $"Forma do {(level.Name.Contains("pavimento", StringComparison.OrdinalIgnoreCase) ? "" : "pavimento ")}{level.Name} (nível {Millimeters(level.Elevation) / 10:0})");
        OnlyStructure(view);
        FormData.Paint(view);
        int[] scales = [25, 50, 75, 100, 125, 150, 200, 250];
        doc.Regenerate();
        var (width, height) = (Extent(corners, view.RightDirection), Extent(corners, view.UpDirection));
        // O corte vai na mesma escala, embaixo da planta ou ao lado dela, onde o desenho sai maior.
        var (freeWidth, freeHeight) = (area.Width - Tables - 12, area.Height - Title - 2 * Around);
        var (bottom, ceiling) = (low - ModelReader.ToFeet(0.3), high + ModelReader.ToFeet(0.3));
        var under = Math.Max(ScaleFor(width, (freeWidth - 2 * Around) * part, scales), ScaleFor(height + ceiling - bottom, (freeHeight - CutSpace) * part, scales));
        var aside = Math.Max(ScaleFor(2 * width, (freeWidth - 2 * Around - 2 * CutMark) * part, scales), ScaleFor(height, freeHeight * part, scales));
        var (beside, scale) = (aside < under || (aside == under && height > width), Math.Min(aside, under));
        view.Scale = scale;
        Crop(view, corners, CutMark + 16);
        doc.Regenerate();
        Hide(view, others);

        SlabSheet.Grids(doc, view, corners, warnings, 27);
        doc.Regenerate();

        var born = false;
        Try(warnings, "Situação dos pilares e área de forma", () => born = FormData.Write(view, level, beams, columns, floors, runs, warnings));
        ViewSection? section = null;
        var cutAt = RevitFormPieces.CutAt(corners.Min(p => p.DotProduct(view.UpDirection)), corners.Max(p => p.DotProduct(view.UpDirection)), columns
            .Concat(beams.Where(b => ModelReader.EndsOf(b) is var (a, z) && Math.Abs((z - a).DotProduct(view.UpDirection)) < Math.Abs((z - a).DotProduct(view.RightDirection)))).Select(b => Span(Corners(b), view.UpDirection)), ModelReader.ToFeet(0.052 * scale));
        Try(warnings, "Corte do pavimento", () => section = Cut(doc, view, level, corners, cutAt, bottom, ceiling, others));
        var beamTag = TagOf(doc, view, BuiltInCategory.OST_StructuralFramingTags, "Reação Viga", beams.FirstOrDefault(), warnings);
        var columnTag = TagOf(doc, view, BuiltInCategory.OST_StructuralColumnTags, "Reação Pilar", columns.FirstOrDefault(), warnings);
        (double X, double Y) On(XYZ point) => (SheetArrange.Along(point, view.RightDirection, view), SheetArrange.Along(point, view.UpDirection, view));
        RevitSheetArea BoxOf(List<XYZ> points) => points.ConvertAll(On) is var at ? new(at.Min(p => p.X), at.Min(p => p.Y), at.Max(p => p.X) - at.Min(p => p.X), at.Max(p => p.Y) - at.Min(p => p.Y)) : default;
        // Todas nascem no meio da peça: o tamanho de cada etiqueta só existe depois de regenerar, e é por ele que ela acha o lugar.
        var tags = new List<(IndependentTag Tag, Func<double, double, RevitFormLabel> Spots)>();
        var pieces = new List<RevitSheetArea>();
        // O trecho entre os apoios, e não o eixo, que entra nos pilares.
        ((double X, double Y) From, (double X, double Y) To, double Thickness) Run(FamilyInstance beam)
        {
            var points = Corners(beam);
            var (start, end) = ModelReader.EndsOf(beam)!.Value;
            var along = new XYZ(end.X - start.X, end.Y - start.Y, 0).Normalize();
            var across = along.CrossProduct(XYZ.BasisZ);
            var line = across * ((points.Min(p => p.DotProduct(across)) + points.Max(p => p.DotProduct(across))) / 2);
            return (On(line + along * points.Min(p => p.DotProduct(along))), On(line + along * points.Max(p => p.DotProduct(along))), Millimeters(Extent(points, across)) / scale);
        }

        // A viga de vários tramos leva o nome uma vez em cada trecho seguido da mesma seção: no maior tramo ou, se ali uma linha corta o nome, onde ele couber.
        foreach (var beam in beams.GroupBy(b => b.get_Parameter(BuiltInParameter.ALL_MODEL_MARK)?.AsString() is { Length: > 0 } mark ? $"{mark}/{b.GetTypeId()}" : b.Id.ToString())
            .Select(g => g.OrderByDescending(b => ModelReader.EndsOf(b) is var (a, z) ? a.DistanceTo(z) : 0).ToList()))
        {
            var spans = beam.ConvertAll(Run);
            pieces.AddRange(spans.SelectMany(r => RevitFormLabels.Strip(r.From, r.To, r.Thickness)));
            foreach (var (longest, run) in RevitFormLabels.Runs(spans))
            {
                var (from, to, _) = spans[longest];
                if (Mark(doc, view, beam[longest], beamTag, Middle(Corners(beam[longest])), Math.Abs(to.Y - from.Y) > Math.Abs(to.X - from.X) ? TagOrientation.Vertical : TagOrientation.Horizontal, warnings) is { } tag)
                    tags.Add((tag, (w, h) => RevitFormLabels.OfBeam(w, h, [spans[longest], run])));
            }
        }

        foreach (var column in columns)
        {
            var points = Corners(column);
            var box = BoxOf(points);
            pieces.Add(box);
            if (Mark(doc, view, column, columnTag, Middle(points), TagOrientation.Horizontal, warnings) is { } tag)
                tags.Add((tag, (w, h) => RevitFormLabels.OfColumn(w, h, box)));
        }

        if (floors.Count > 0 && SlabSheet.SlabTag(doc, warnings, "Reação Laje Forma") is { } slabTag)
        {
            foreach (var floor in floors)
            {
                var outline = SlabSheet.OutlineOf(floor);
                var box = BoxOf(outline);
                pieces.AddRange(SlabSheet.LoopsOf(floor).Skip(1).Select(BoxOf));
                if (Mark(doc, view, floor, slabTag, Middle(outline), TagOrientation.Horizontal, warnings) is { } tag)
                    tags.Add((tag, (w, h) => RevitFormLabels.OfSlab(w, h, box)));
            }
        }

        Chain(doc, view, corners, columns, floors, view.RightDirection, view.UpDirection, warnings);
        Chain(doc, view, corners, columns, floors, view.UpDirection, -view.RightDirection, warnings);
        var rows = Inside(doc, view, corners, beams, view.RightDirection, view.UpDirection, warnings);
        var files = Inside(doc, view, corners, beams, view.UpDirection, -view.RightDirection, warnings);
        doc.Regenerate();
        Try(warnings, "Lugar das etiquetas", () =>
        {
            var all = BoxOf(corners);
            var (left, top) = (all.X, all.Y + all.Height);
            // Eixos e as duas cadeias de cota, em cima e à esquerda.
            using var collector = new FilteredElementCollector(doc, view.Id);
            var lines = collector.OfClass(typeof(Grid)).Cast<Grid>().SelectMany(g => g.GetCurvesInView(DatumExtentType.ViewSpecific, view)).OfType<Line>()
                .SelectMany(l => RevitFormLabels.Strip(On(l.GetEndPoint(0)), On(l.GetEndPoint(1)), 1)).ToList();
            foreach (var away in new[] { FirstChain, SecondChain })
                lines.AddRange([new(left, top + away, all.Width, 0), new(left - away, all.Y, 0, all.Height)]);
            // O número fica em cima da linha de cota ou, na vertical, à esquerda dela.
            double OnPaper(double feet) => Millimeters(feet) / scale;
            lines.AddRange(rows.Select(c => new RevitSheetArea(OnPaper(c.From), OnPaper(c.At), OnPaper(c.To - c.From), 5)));
            lines.AddRange(files.Select(c => new RevitSheetArea(-OnPaper(c.At) - 5, OnPaper(c.From), 5, OnPaper(c.To - c.From))));
            // O traço da ponta passa 2 mm da linha.
            lines.AddRange(rows.Select(c => new RevitSheetArea(OnPaper(c.From) - 2, OnPaper(c.At) - 2, OnPaper(c.To - c.From) + 4, 4)));
            lines.AddRange(files.Select(c => new RevitSheetArea(-OnPaper(c.At) - 2, OnPaper(c.From) - 2, 4, OnPaper(c.To - c.From) + 4)));
            if (section is not null)
                lines.Add(new(all.X - CutMark, Millimeters(cutAt) / scale, all.Width + 2 * CutMark, 0));

            tags.RemoveAll(t => SheetArrange.Box(t.Tag, view) is null);
            var boxes = tags.ConvertAll(t => SheetArrange.Box(t.Tag, view)!.Value);
            foreach (var (tag, box, at) in tags.Zip(boxes, RevitFormLabels.Place([.. tags.Zip(boxes, (t, b) => t.Spots(b.Width, b.Height))], pieces, lines)))
                tag.Tag.TagHeadPosition += (view.RightDirection * Paper(at.X - box.X - box.Width / 2) + view.UpDirection * Paper(at.Y - box.Y - box.Height / 2)) * scale;
        });

        var (w, h) = (Millimeters(width) / scale, Millimeters(height) / scale);
        // O título, de uns 5,1 mm por letra, fica centrado embaixo da planta, e o conjunto, no meio do espaço que as tabelas deixam.
        var tall = Millimeters(ceiling - bottom) / scale;
        var label = Math.Max(w, 5.1 * (view.get_Parameter(BuiltInParameter.VIEW_DESCRIPTION)?.AsString()?.Length ?? 25));
        // O corte ao lado leva o espaço da marca dele nas duas pontas.
        var room = beside ? w + 2 * CutMark : 0;
        var left = Math.Clamp(label, w + 2 * Around, Math.Max(w + 2 * Around, freeWidth - room));
        var x = Math.Max(0, (freeWidth - left - room) / 2) + left / 2;
        var y = area.Height - Math.Max(0, (freeHeight - h - (beside ? 0 : tall + CutSpace)) / 2) - Around - h / 2;
        Place(doc, sheet, area, view, middle, x, y, "1", Math.Min(label / 2, x), h / 2 + Around + 4);
        var port = sheet.GetAllViewports().Select(doc.GetElement).Cast<Viewport>().Single();
        PieceSheets.ChangeTitle(doc, port, "Peça", warnings);
        port.LabelLineLength = Paper(label);
        if (section is not null)
        {
            Try(warnings, "Corte do pavimento na folha", () =>
            {
                // As vigas que o corte atravessa, com a etiqueta embaixo.
                foreach (var beam in beams.Where(b => ModelReader.EndsOf(b) is var (a, z) && Math.Abs((z - a).DotProduct(view.UpDirection)) > Math.Abs((z - a).DotProduct(view.RightDirection))))
                {
                    var points = Corners(beam);
                    if (Span(points, view.UpDirection) is var (near, far) && near < cutAt && cutAt < far)
                        Mark(doc, section, beam, beamTag, Middle(points) - XYZ.BasisZ * (Extent(points, XYZ.BasisZ) / 2 + Paper(4) * scale), TagOrientation.Horizontal, warnings);
                }

                var letter = CutLetter(doc, sheet);
                Place(doc, sheet, area, section, new XYZ(middle.X, middle.Y, (bottom + ceiling) / 2) + view.UpDirection * (cutAt - middle.DotProduct(view.UpDirection)),
                    beside ? x + (left + room) / 2 : x, beside ? y : y - h / 2 - Around - Title - tall / 2, letter, w / 2, tall / 2 + 8);
                section.get_Parameter(BuiltInParameter.VIEW_DESCRIPTION)?.Set($"Corte {letter}-{letter}");
                PieceSheets.ChangeTitle(doc, sheet.GetAllViewports().Select(doc.GetElement).Cast<Viewport>().Single(p => p.ViewId == section.Id), "Vista", warnings);
            });
        }

        if (columns.Count > 0 && beams.SelectMany(Corners).Select(p => p.Z).DefaultIfEmpty(low).Max() > columns.Min(c => Corners(c).Max(p => p.Z)) + ModelReader.ToFeet(0.001))
            Try(warnings, "Pilares por cima das vigas", () => ColumnsOnTop(doc, sheet, view, port, middle, low, warnings));
        return born;
    }

    /// <summary>
    /// A viga mais alta que o pilar cobre o preenchimento dele, e o Revit não troca a ordem das peças numa vista. Uma cópia da planta, só com os
    /// pilares e sem título, vai por cima da primeira no mesmo lugar.
    /// </summary>
    private static void ColumnsOnTop(Document doc, ViewSheet sheet, View plan, Viewport below, XYZ middle, double low, List<string> warnings)
    {
        var view = (ViewPlan)doc.GetElement(plan.Duplicate(ViewDuplicateOption.Duplicate));
        view.Name = plan.Name + OnTop;
        // Cortados logo abaixo das vigas, onde a junção com elas não recorta o pilar. O que nasce fica acima do corte: vazio, já está na primeira.
        using (var range = view.GetViewRange())
        {
            foreach (var plane in new[] { PlanViewPlane.ViewDepthPlane, PlanViewPlane.BottomClipPlane, PlanViewPlane.CutPlane, PlanViewPlane.TopClipPlane })
                range.SetOffset(plane, low - view.GenLevel.ProjectElevation - ModelReader.ToFeet(plane is PlanViewPlane.CutPlane or PlanViewPlane.TopClipPlane ? 0.05 : 0.30));
            view.SetViewRange(range);
        }

        var kept = new ElementId(BuiltInCategory.OST_StructuralColumns);
        foreach (var category in doc.Settings.Categories.Cast<Category>().Where(c => c.CategoryType is CategoryType.Model or CategoryType.Annotation && c.Id != kept).Select(c => c.Id).Where(view.CanCategoryBeHidden))
            view.SetCategoryHidden(category, true);
        doc.Regenerate();
        XYZ On(Viewport port, View seen) => port.GetProjectionToSheetTransform().OfPoint(seen.GetModelToProjectionTransforms()[0].GetModelToProjectionTransform().OfPoint(middle));
        var top = Viewport.Create(doc, sheet.Id, view.Id, below.GetBoxCenter());
        doc.Regenerate();
        var (wanted, now) = (On(below, plan), On(top, view));
        top.SetBoxCenter(top.GetBoxCenter() + new XYZ(wanted.X - now.X, wanted.Y - now.Y, 0));
        PieceSheets.ChangeTitle(doc, top, "Sem título", warnings);
        doc.GetElement(top.GetTypeId()).get_Parameter(BuiltInParameter.VIEWPORT_ATTR_SHOW_LABEL)?.Set(0);
    }

    internal static (double From, double To) Span(List<XYZ> points, XYZ along) => (points.Min(p => p.DotProduct(along)), points.Max(p => p.DotProduct(along)));

    /// <summary>Só a estrutura, sem os outros elementos do modelo nem as marcas das outras vistas.</summary>
    internal static void OnlyStructure(View view)
    {
        ElementId[] shown = [.. new[] { BuiltInCategory.OST_StructuralFraming, BuiltInCategory.OST_StructuralColumns, BuiltInCategory.OST_Floors, BuiltInCategory.OST_Walls, BuiltInCategory.OST_Stairs }.Select(c => new ElementId(c))];
        ElementId[] marks = [.. new[] { BuiltInCategory.OST_Elev, BuiltInCategory.OST_Sections, BuiltInCategory.OST_Callouts, BuiltInCategory.OST_ReferenceViewer }.Select(c => new ElementId(c))];
        foreach (var category in view.Document.Settings.Categories.Cast<Category>().Where(c => c.CategoryType == CategoryType.Model && !shown.Contains(c.Id)).Select(c => c.Id).Concat(marks).Where(view.CanCategoryBeHidden))
            view.SetCategoryHidden(category, true);
    }

    internal static void Hide(View view, HashSet<ElementId> others)
    {
        using var seen = new FilteredElementCollector(view.Document, view.Id);
        if (seen.WhereElementIsNotElementType().Where(e => others.Contains(e.Id) && e.CanBeHidden(view)).Select(e => e.Id).ToList() is { Count: > 0 } left)
            view.HideElements(left);
    }

    /// <summary>Corte nativo do pavimento, deitado na planta e olhando para cima dela, com a marca só dele na planta.</summary>
    private static ViewSection Cut(Document doc, View plan, Level level, List<XYZ> corners, double at, double bottom, double ceiling, HashSet<ElementId> others)
    {
        using var types = new FilteredElementCollector(doc);
        var type = types.OfClass(typeof(ViewFamilyType)).Cast<ViewFamilyType>().FirstOrDefault(t => t.ViewFamily == ViewFamily.Section) ?? throw new InvalidOperationException("o projeto não tem tipo de vista de corte");
        var middle = Middle(corners);
        var frame = Transform.Identity;
        // A vista olha para o eixo Z do volume; o X dele sai para a esquerda da vista.
        (frame.BasisX, frame.BasisY, frame.BasisZ) = (-plan.RightDirection, XYZ.BasisZ, plan.UpDirection);
        frame.Origin = new XYZ(middle.X, middle.Y, 0) + plan.UpDirection * (at - middle.DotProduct(plan.UpDirection));
        var half = Extent(corners, plan.RightDirection) / 2 + Paper(CutMark) * plan.Scale;
        using var volume = new BoundingBoxXYZ { Transform = frame, Min = new XYZ(-half, bottom, 0), Max = new XYZ(half, ceiling, ModelReader.ToFeet(0.3)) };
        var view = ViewSection.CreateSection(doc, type.Id, volume);
        view.ViewTemplateId = ElementId.InvalidElementId;
        (view.Name, view.DetailLevel, view.Discipline, view.Scale) = ($"Forma {level.Name} - corte", ViewDetailLevel.Fine, ViewDiscipline.Structural, plan.Scale);
        view.get_Parameter(BuiltInParameter.VIEW_DESCRIPTION)?.Set("Corte");
        view.CropBoxVisible = false;
        view.get_Parameter(BuiltInParameter.VIEWER_ANNOTATION_CROP_ACTIVE)?.Set(0);
        OnlyStructure(view);
        FormData.Paint(view);
        foreach (var category in new[] { BuiltInCategory.OST_Grids, BuiltInCategory.OST_Levels }.Select(c => new ElementId(c)).Where(view.CanCategoryBeHidden))
            view.SetCategoryHidden(category, true);
        doc.Regenerate();
        Hide(view, others);

        plan.SetCategoryHidden(new ElementId(BuiltInCategory.OST_Sections), false);
        doc.Regenerate();
        using var marks = new FilteredElementCollector(doc, plan.Id);
        if (marks.OfCategory(BuiltInCategory.OST_Viewers).Where(m => m.Name != view.Name && m.CanBeHidden(plan)).Select(m => m.Id).ToList() is { Count: > 0 } strange)
            plan.HideElements(strange);
        return view;
    }

    internal static IndependentTag? Mark(Document doc, View view, Element element, ElementId type, XYZ at, TagOrientation orientation, List<string> warnings)
    {
        IndependentTag? tag = null;
        Try(warnings, $"Etiqueta de {element.Name}", () =>
        {
            using var reference = new Reference(element);
            tag = IndependentTag.Create(doc, type, view.Id, reference, false, orientation, InPlane(view, at));
        });
        return tag;
    }

    /// <summary>
    /// A etiqueta do projeto que mostra o nome da peça, de preferência com a seção; no empate, a ativa do Revit. O
    /// texto de cada uma só se conhece etiquetando uma peça, o que se desfaz em seguida.
    /// </summary>
    /// <param name="own">Família feita no Revit e posta ao lado do add-in, com a marca e a marca de tipo, que é a seção em cm.</param>
    /// <param name="markOnly">Prefere a que mostra só a marca, para o desenho em que o nome do perfil não cabe.</param>
    internal static ElementId TagOf(Document doc, View view, BuiltInCategory category, string own, Element? sample, List<string> warnings, bool markOnly = false)
    {
        var active = doc.GetDefaultFamilyTypeId(new ElementId(category));
        var types = TagTypes(doc, category, own).OrderByDescending(t => t.Id == active).ToList();
        if (types.Count == 0)
            throw new InvalidOperationException("Falta no projeto uma etiqueta de viga ou de pilar.");
        var type = types[0];
        if (sample?.get_Parameter(BuiltInParameter.ALL_MODEL_MARK)?.AsString() is { Length: > 0 } mark)
        {
            var section = sample.get_Parameter(FormData.Section)?.AsString() is { Length: > 0 } text ? text : sample.Name;
            var texts = types.ConvertAll(t => TextOf(doc, view, t, sample));
            int Rank(int i) => !texts[i].Contains(mark, StringComparison.Ordinal) ? 0 : markOnly ? texts[i].Trim() == mark ? 2 : 1 : texts[i].Contains(section, StringComparison.Ordinal) ? 3 : texts[i].Contains(sample.Name, StringComparison.Ordinal) ? 2 : 1;
            var best = Enumerable.Range(0, types.Count).MaxBy(Rank);
            type = types[best];
            if (Rank(best) == 0)
                warnings.Add($"Nenhuma etiqueta de {sample.Category.Name} do projeto mostra a marca ({mark}): a planta saiu sem o nome delas. Carregue uma que mostre a marca e refaça a folha.");
        }

        if (!type.IsActive)
            type.Activate();
        return type.Id;
    }

    private static string TextOf(Document doc, View view, FamilySymbol type, Element sample)
    {
        using var attempt = new SubTransaction(doc);
        attempt.Start();
        try
        {
            if (!type.IsActive)
                type.Activate();
            using var reference = new Reference(sample);
            var tag = IndependentTag.Create(doc, type.Id, view.Id, reference, false, TagOrientation.Horizontal, InPlane(view, Middle(Corners(sample))));
            doc.Regenerate();
            return tag.TagText;
        }
        catch (Exception e) when (e is InvalidOperationException or Autodesk.Revit.Exceptions.ApplicationException)
        {
            return "";
        }
        finally
        {
            attempt.RollBack();
        }
    }

    /// <summary>
    /// Cotas ao longo de <paramref name="along"/>, do lado <paramref name="side"/>: a cadeia de face a face dos pilares, com a largura deles, e o
    /// total. Se o Revit não aceita as faces, entre os eixos do projeto ou os centros dos pilares.
    /// </summary>
    private static void Chain(Document doc, View view, List<XYZ> corners, List<FamilyInstance> columns, List<Floor> floors, XYZ along, XYZ side, List<string> warnings) => Try(warnings, "Cotas da forma", () =>
    {
        var (middle, half) = (Middle(corners), Extent(corners, side) / 2);
        XYZ From(double away) => middle + side * (half + Paper(away) * view.Scale);
        var stops = FacesOf([.. columns.Where(c => IsSquare(c, along))], along, side);
        if (stops.Count > 1 && Dimension(doc, view, stops, along, side, From(FirstChain), axes: AxesAcross(doc, view, along)))
        {
            // A laje em balanço passa dos pilares: a segunda cadeia vai até a borda dela.
            var edges = floors.SelectMany(Faces).Where(f => Math.Abs(f.Normal.DotProduct(along)) > 0.9999).Select(f => (At: f.Origin.DotProduct(along), f.Reference)).OrderBy(f => f.At).ToList();
            var beyond = edges.Where(e => e.At < stops[0].At - ModelReader.ToFeet(0.05)).Take(1).Concat([stops[0], stops[^1]]).Concat(edges.Where(e => e.At > stops[^1].At + ModelReader.ToFeet(0.05)).TakeLast(1)).ToList();
            if (beyond.Count > 2 && Dimension(doc, view, beyond, along, side, From(SecondChain)))
                return;
            if (stops.Count > 2)
                Dimension(doc, view, [stops[0], stops[^1]], along, side, From(SecondChain));
            return;
        }

        bool Parallel(XYZ direction) => Math.Abs(direction.DotProduct(along)) > 0.9999;
        using var collector = new FilteredElementCollector(doc, view.Id);
        var axes = collector.OfClass(typeof(Grid)).Cast<Grid>().Where(g => g.Curve is Line line && Parallel(line.Direction.CrossProduct(XYZ.BasisZ)))
            .Select(g => (At: g.Curve.GetEndPoint(0).DotProduct(along), Reference: new Reference(g))).ToList();
        if (axes.Count < 2)
        {
            axes = columns.Where(c => c.Location is LocationPoint).SelectMany(c =>
                (Parallel(c.HandOrientation) ? c.GetReferences(FamilyInstanceReferenceType.CenterLeftRight) : Parallel(c.FacingOrientation) ? c.GetReferences(FamilyInstanceReferenceType.CenterFrontBack) : [])
                .Take(1).Select(r => (Flat(c).DotProduct(along), r))).ToList();
        }

        axes = axes.OrderBy(s => s.At).Aggregate(new List<(double At, Reference Reference)>(), (kept, s) =>
        {
            if (kept.Count == 0 || s.At - kept[^1].At > ModelReader.ToFeet(0.01))
                kept.Add(s);
            return kept;
        });
        if (axes.Count < 2)
            return;
        warnings.Add("Cotas da forma: o Revit não aceitou as faces dos pilares; a cadeia ficou entre os eixos.");
        Dimension(doc, view, axes, along, side, From(FirstChain));
        if (axes.Count > 2)
            Dimension(doc, view, [axes[0], axes[^1]], along, side, From(SecondChain));
    });

    /// <summary>Cotas por dentro, uma cadeia em cada faixa entre as vigas paralelas a <paramref name="along"/>: vãos livres e larguras das vigas que a cruzam.</summary>
    /// <returns>Altura de cada cadeia ao longo de <paramref name="side"/> e as pontas dela ao longo de <paramref name="along"/>.</returns>
    private static List<(double At, double From, double To)> Inside(Document doc, View view, List<XYZ> corners, List<FamilyInstance> beams, XYZ along, XYZ side, List<string> warnings)
    {
        var chains = new List<(double At, double From, double To)>();
        Try(warnings, "Cotas por dentro da forma", () =>
        {
            var square = beams.Where(b => IsSquare(b, along)).ToList();
            var (low, high) = Span(corners, side);
            var refused = 0;
            // A linha das cadeias da outra direção não passa por um número; as em pé se medem da direita para a esquerda.
            var crossing = along.DotProduct(view.RightDirection) > 0.5 ? Lanes(view, corners, beams, view.UpDirection, -view.RightDirection).ConvertAll(l => -l.Line)
                : Lanes(view, corners, beams, view.RightDirection, view.UpDirection).ConvertAll(l => l.Line);
            foreach (var (at, line) in Lanes(view, corners, beams, along, side))
            {
                var stops = FacesOf([.. square.Where(b => !Runs(b, along, side) && Span(Corners(b), side) is var (start, end) && start < at && at < end)], along, side);
                if (stops.Count < 2)
                    continue;
                if (Dimension(doc, view, stops, along, side, side * line + along * stops[0].At, axes: line < low || line > high ? AxesAcross(doc, view, along) : crossing))
                    chains.Add((line, stops.Min(s => s.At), stops.Max(s => s.At)));
                else
                    refused++;
            }

            if (refused > 0)
                warnings.Add($"Cotas por dentro da forma: {refused} cadeia(s) não saíram, pois o Revit não aceitou as faces das vigas.");
        });
        return chains;
    }

    /// <summary>Se a viga corre mais ao longo de <paramref name="along"/> que de <paramref name="side"/>.</summary>
    private static bool Runs(FamilyInstance beam, XYZ along, XYZ side) => ModelReader.EndsOf(beam) is var (a, z) && Math.Abs((z - a).DotProduct(along)) > Math.Abs((z - a).DotProduct(side));

    /// <summary>Altura, ao longo de <paramref name="side"/>, de cada cadeia por dentro: onde ela atravessa as vigas e onde fica a linha.</summary>
    private static List<(double At, double Line)> Lanes(View view, List<XYZ> corners, List<FamilyInstance> beams, XYZ along, XYZ side)
    {
        var (low, high) = Span(corners, side);
        return RevitFormPieces.Free(low, high, beams.Where(b => IsSquare(b, along) && Runs(b, along, side)).Select(b => Span(Corners(b), side)), ModelReader.ToFeet(0.6)).Select(f =>
        {
            var (from, to) = f;
            // A um quarto da faixa: no meio ficam o nome da laje e o corte.
            var quarter = Millimeters(to - from) / 4 / view.Scale;
            // Em pé e na faixa estreita, onde o nome da viga ao lado já não cabe, a cadeia encosta nela para deixar o lugar do nome da que ela cruza.
            var at = from + ModelReader.ToFeet((quarter is > 5 and < 10.6 && along.DotProduct(view.UpDirection) > 0.5 ? 5 : quarter) * view.Scale / 1000);
            // Na faixa estreita da borda, onde fica o balanço, a cadeia cobriria o nome das vigas: vai para fora, com o número entre ela e a peça.
            return (at, Millimeters(to - from) / view.Scale > 40 ? at : from <= low ? low - ModelReader.ToFeet(0.007 * view.Scale) : to >= high ? high + ModelReader.ToFeet(0.0015 * view.Scale) : at);
        }).ToList();
    }

    /// <summary>Lugar, ao longo de <paramref name="along"/>, dos eixos que atravessam uma cadeia de cotas fora da planta.</summary>
    private static List<double> AxesAcross(Document doc, View view, XYZ along)
    {
        using var collector = new FilteredElementCollector(doc, view.Id);
        return [.. collector.OfClass(typeof(Grid)).Cast<Grid>().Where(g => g.Curve is Line line && Math.Abs(line.Direction.DotProduct(along)) < 1e-3).Select(g => g.Curve.GetEndPoint(0).DotProduct(along))];
    }

    /// <summary>Se a peça está no esquadro da direção: a torta não entra em cadeia reta.</summary>
    private static bool IsSquare(FamilyInstance bar, XYZ along)
    {
        var direction = bar.StructuralType == StructuralType.Beam && ModelReader.EndsOf(bar) is var (a, z) ? new XYZ(z.X - a.X, z.Y - a.Y, 0).Normalize() : bar.HandOrientation;
        return Math.Abs(direction.DotProduct(along)) is < 1e-3 or > 0.99999;
    }

    /// <summary>Faces das peças ao longo da cadeia, de ponta a ponta: a primeira fila é a mais perto do lado da cota.</summary>
    internal static List<(double At, Reference Reference)> FacesOf(List<FamilyInstance> bars, XYZ along, XYZ side)
    {
        var points = bars.ConvertAll(Corners);
        var chain = RevitFormPieces.InChain(points.ConvertAll(p => (Meters(p.Min(c => c.DotProduct(along))), Meters(p.Max(c => c.DotProduct(along))), -Meters(p.Max(c => c.DotProduct(side))))));
        return chain.SelectMany(i =>
        {
            var (faces, edges, (from, to)) = (Faces(bars[i]), Edges(bars[i]), Span(points[i], along));
            return new[] { from, to }.SelectMany(at => ReferencesAt(faces, edges, along, at).Take(1).Select(r => (at, r)));
        }).ToList();
    }

    private static double Meters(double feet) => ModelReader.ToMeters(feet);

    /// <summary>Cadeia de cotas por <paramref name="origin"/>; só fica se cada trecho der a medida pedida.</summary>
    /// <param name="steel">Cotas em milímetros, como nas folhas de estrutura metálica.</param>
    /// <param name="tried">Recebe o que o Revit respondeu quando a cadeia não fica.</param>
    /// <param name="axes">Eixos que atravessam a cadeia: o número que ficaria em cima de um deles vai para o lado.</param>
    internal static bool Dimension(Document doc, View view, List<(double At, Reference Reference)> stops, XYZ along, XYZ side, XYZ origin, bool steel = false, ISet<string>? tried = null, List<double>? axes = null)
    {
        using var attempt = new SubTransaction(doc);
        attempt.Start();
        try
        {
            var references = new ReferenceArray();
            stops.ForEach(s => references.Append(s.Reference));
            origin = InPlane(view, origin);
            using var line = Line.CreateBound(origin, origin + along);
            // Azul claro, como as cotas da folha do João.
            var style = steel ? DimensionStyle(doc, "Reação aço mm", 1, 0xC8A000, millimeters: true) : DimensionStyle(doc, "Reação forma cm", 0.1, 0xC8A000);
            // Linha de chamada curta, presa à de cota: a que vai até a face cobriria o contorno das peças e as etiquetas.
            style.get_Parameter(BuiltInParameter.DIM_WITNS_LINE_CNTRL)?.Set(1);
            style.get_Parameter(BuiltInParameter.DIM_WITNS_LINE_EXTENSION_BELOW)?.Set(Paper(2));
            style.get_Parameter(BuiltInParameter.TEXT_SIZE)?.Set(Paper(2));
            style.get_Parameter(BuiltInParameter.DIM_TEXT_BACKGROUND)?.Set(1);
            var dimension = doc.Create.NewDimension(view, line, references, style);
            doc.Regenerate();
            var wanted = stops.Zip(stops.Skip(1), (a, b) => b.At - a.At).ToList();
            var segments = dimension.Segments.Cast<DimensionSegment>().ToList();
            List<double?> values = segments.Count == 0 ? [dimension.Value] : segments.ConvertAll(s => s.Value);
            if (values.Count == wanted.Count && values.Zip(wanted).All(v => v.First is { } value && Math.Abs(value - v.Second) < ModelReader.ToFeet(0.001)))
            {
                // O número que não cabe entre as linhas sobe para não cobrir o vizinho.
                double OnPaper(double feet) => Millimeters(feet) / view.Scale;
                var widths = wanted.ConvertAll(OnPaper);
                foreach (var (segment, i) in segments.Select((s, i) => (s, i)).Where(p => p.s.IsTextPositionAdjustable()))
                {
                    if (axes is not null && RevitFormPieces.Aside(widths, i, 1.4 * segment.ValueString.Length, axes.ConvertAll(a => OnPaper(a - stops[i].At))) is var aside && aside != 0)
                        segment.TextPosition += along * (Paper(aside) * view.Scale);
                    else if (widths[i] < 1.4 * segment.ValueString.Length)
                        segment.TextPosition += side * (Paper(2.4) * view.Scale);
                }

                // O total comprido tem o eixo do meio da estrutura passando pelo número.
                if (steel && segments.Count == 0 && Millimeters(dimension.Value ?? 0) / view.Scale > 60 && dimension.IsTextPositionAdjustable())
                {
                    dimension.TextPosition += along * (Paper(10) * view.Scale);
                    if (dimension.HasLeader)
                        dimension.HasLeader = false;
                }

                if (segments.Count > 0 && dimension.HasLeader)
                    dimension.HasLeader = false;
                attempt.Commit();
                return true;
            }

            tried?.Add($"medidas {string.Join(" ", values.Select(v => $"{Millimeters(v ?? 0):0}"))} em vez de {string.Join(" ", wanted.Select(w => $"{Millimeters(w):0}"))}");
        }
        catch (Exception e) when (e is InvalidOperationException or Autodesk.Revit.Exceptions.ApplicationException)
        {
            // Face que não se cota nesta direção: quem chamou tenta de outro jeito ou avisa.
            tried?.Add(e.Message.TrimEnd('.'));
        }

        attempt.RollBack();
        return false;
    }

    /// <summary>Tabela do Revit com nome, seção, elevação em relação ao nível, volume e área de forma, somados no fim, das peças do pavimento.</summary>
    /// <param name="state">Nos pilares, o parâmetro que diz se ele nasce, passa ou morre.</param>
    /// <param name="only">Mostra só as peças com este valor nele.</param>
    /// <param name="form">Se entra a coluna da área de forma, que a laje pré-moldada não tem.</param>
    private static ViewSchedule Table(Document doc, BuiltInCategory category, string name, BuiltInParameter levelParameter, Level level, List<string> warnings, Guid? state = null, string? only = null, bool form = true)
    {
        var table = ViewSchedule.CreateSchedule(doc, new ElementId(category));
        table.Name = name;
        var definition = table.Definition;
        definition.ClearFields();
        var available = definition.GetSchedulableFields();
        ScheduleField? Column(ElementId parameter, string heading, double width, ForgeTypeId? unit = null, double accuracy = 1)
        {
            if (available.FirstOrDefault(f => f.ParameterId == parameter) is not { } source)
            {
                warnings.Add($"Tabela {name}: o Revit não tem o campo {heading}.");
                return null;
            }

            var field = definition.AddField(source);
            (field.ColumnHeading, field.SheetColumnWidth, field.HorizontalAlignment) = (heading, Paper(width), ScheduleHorizontalAlignment.Center);
            if (unit is not null)
            {
                using var format = new FormatOptions(unit) { Accuracy = accuracy };
                field.SetFormatOptions(format);
            }

            return field;
        }

        var mark = Column(new(BuiltInParameter.ALL_MODEL_MARK), "Nome", 11);
        ScheduleField? kind = null;
        if (category == BuiltInCategory.OST_Floors)
            Column(new(BuiltInParameter.ELEM_TYPE_PARAM), "Tipo", 38);
        else
            kind = Column(FormData.IdOf(doc, FormData.Section), "Seção (cm)", state is null ? 38 : 16);
        var situation = state is { } parameter ? Column(FormData.IdOf(doc, parameter), "Situação", 22) : null;
        var above = Column(FormData.IdOf(doc, FormData.Above), "Elevação (cm)", 15, UnitTypeId.Centimeters);
        Column(FormData.IdOf(doc, FormData.Height), "Nível (cm)", 15, UnitTypeId.Centimeters);
        foreach (var total in new[] { Column(category == BuiltInCategory.OST_Floors ? FormData.IdOf(doc, FormData.Concrete) : new(BuiltInParameter.HOST_VOLUME_COMPUTED), "Volume (m³)", 15, UnitTypeId.CubicMeters, 0.01), form ? Column(FormData.IdOf(doc, FormData.Area), "Forma (m²)", 15, UnitTypeId.SquareMeters, 0.01) : null })
        {
            if (total?.CanTotal() != true)
                continue;
            total.DisplayType = ScheduleFieldDisplayType.Totals;
            (definition.ShowGrandTotal, definition.ShowGrandTotalTitle) = (true, true);
        }

        var on = Column(new(levelParameter), "Nível", 20) ?? throw new InvalidOperationException("sem o nível a tabela mostraria o projeto inteiro");
        // O nível está no nome da tabela.
        on.IsHidden = true;
        // Só o que aparece na planta: a estrutura metálica do nível fica de fora.
        definition.IsFilteredBySheet = true;
        definition.AddFilter(new ScheduleFilter(on.FieldId, ScheduleFilterType.Equal, level.Id));
        if (only is not null && situation is not null)
            definition.AddFilter(new ScheduleFilter(situation.FieldId, ScheduleFilterType.Equal, only));
        if (mark is not null)
            definition.AddSortGroupField(new ScheduleSortGroupField(mark.FieldId));
        // A viga de vários tramos sai numa linha por seção e altura, com a soma dos tramos.
        if (category == BuiltInCategory.OST_StructuralFraming && mark is not null && kind is not null && above is not null)
        {
            definition.AddSortGroupField(new ScheduleSortGroupField(kind.FieldId));
            definition.AddSortGroupField(new ScheduleSortGroupField(above.FieldId));
            definition.IsItemized = false;
        }

        Letter(table);
        return table;
    }

    /// <summary>
    /// Legenda dos preenchimentos da planta. A API não cria vista de legenda, e por isso ela é o cabeçalho de uma tabela sem linhas, com a cor
    /// de cada situação no fundo da célula.
    /// </summary>
    private static ViewSchedule Legend(Document doc, Level level)
    {
        var table = ViewSchedule.CreateSchedule(doc, new ElementId(BuiltInCategory.OST_StructuralColumns));
        table.Name = $"Legenda - {level.Name}";
        var definition = table.Definition;
        definition.ClearFields();
        var available = definition.GetSchedulableFields();
        ScheduleField Column(BuiltInParameter parameter, double width)
        {
            var field = definition.AddField(available.First(f => f.ParameterId == new ElementId(parameter)));
            field.SheetColumnWidth = Paper(width);
            return field;
        }

        var mark = Column(BuiltInParameter.ALL_MODEL_MARK, 14);
        Column(BuiltInParameter.ELEM_TYPE_PARAM, 46);
        definition.AddFilter(new ScheduleFilter(mark.FieldId, ScheduleFilterType.Equal, "-"));
        definition.ShowHeaders = false;
        Letter(table);
        doc.Regenerate();
        var header = table.GetTableData().GetSectionData(SectionType.Header);
        // O cabeçalho nasce com uma coluna só, a do título; sem outra, a cor vai no fundo do texto.
        var first = header.FirstColumnNumber;
        if (header.CanInsertColumn(first + 1))
        {
            header.InsertColumn(first + 1);
            header.SetColumnWidth(first, Paper(10));
            header.SetColumnWidth(first + 1, Paper(50));
            using var title = new TableMergedCell(header.FirstRowNumber, first, header.FirstRowNumber, first + 1);
            header.MergeCells(title);
        }

        header.SetCellText(header.FirstRowNumber, first, "Legenda");
        var words = header.LastColumnNumber;
        (string Text, Color Color)[] rows = [("Pilar que morre", FormData.Green), ("Pilar que passa (hachura)", FormData.Orange), ("Pilar que nasce (vazio)", new(255, 255, 255)), ("Viga", FormData.Tan)];
        foreach (var (text, color) in rows)
        {
            var row = header.LastRowNumber + 1;
            header.InsertRow(row);
            header.SetCellText(row, words, text);
            using var style = header.GetTableCellStyle(row, first);
            using var changes = style.GetCellStyleOverrideOptions();
            // A célula não aceita hachura: o traço inclinado, na cor dela, faz as vezes no pilar que passa.
            using var white = new Color(255, 255, 255);
            var hatched = words > first && text.EndsWith("(hachura)", StringComparison.Ordinal);
            if (hatched)
                header.SetCellText(row, first, "//////");
            (changes.BackgroundColor, changes.FontColor) = (true, hatched);
            style.SetCellStyleOverrideOptions(changes);
            style.BackgroundColor = hatched ? white : color;
            if (hatched)
                style.TextColor = color;
            header.SetCellStyle(row, first, style);
            color.Dispose();
        }

        return table;
    }

    /// <summary>Põe na marca do Revit o nome das folhas de armação (V7, P3); a que o projetista já deu fica.</summary>
    internal static void Name(List<FamilyInstance> bars, string code)
    {
        foreach (var bar in bars)
        {
            if (BarNumbers.Of(bar) is { } number && bar.get_Parameter(BuiltInParameter.ALL_MODEL_MARK) is { IsReadOnly: false } mark && string.IsNullOrWhiteSpace(mark.AsString()))
                mark.Set($"{code}{number}");
        }
    }

    /// <summary>L1, L2… nas lajes sem marca, depois do maior número que o pavimento já usa.</summary>
    private static void NameSlabs(List<Floor> floors)
    {
        static string MarkOf(Floor floor) => floor.get_Parameter(BuiltInParameter.ALL_MODEL_MARK)?.AsString() ?? "";
        var last = floors.Select(f => MarkOf(f) is ['L', .. var number] && int.TryParse(number, out var n) ? n : BarNumbers.Of(f) ?? 0).DefaultIfEmpty().Max();
        foreach (var floor in floors.Where(f => string.IsNullOrWhiteSpace(MarkOf(f))))
            floor.get_Parameter(BuiltInParameter.ALL_MODEL_MARK)?.Set($"L{BarNumbers.Of(floor) ?? ++last}");
    }

    private static Level? LevelIn(Element element, BuiltInParameter parameter) => element.get_Parameter(parameter)?.AsElementId() is { } id ? element.Document.GetElement(id) as Level : null;

    private static XYZ Flat(FamilyInstance column)
    {
        var at = column.Location is LocationPoint point ? point.Point : ModelReader.EndsOf(column)?.Start ?? XYZ.Zero;
        return new XYZ(at.X, at.Y, 0);
    }
}
