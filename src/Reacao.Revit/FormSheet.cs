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
    private const double Around = 32, Title = 26, Tables = 85;

    /// <summary>Do desenho às linhas de cota (mm de papel): a cadeia entre os eixos e o total.</summary>
    private const double FirstChain = 8, SecondChain = 15;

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
        var all = ModelReader.Bars(doc);
        // Forma é do concreto; a estrutura metálica do mesmo nível fica escondida. No projeto sem concreto, a planta é de tudo.
        var bars = all.Where(b => b.StructuralMaterialType is StructuralMaterialType.Concrete or StructuralMaterialType.PrecastConcrete).ToList();
        var others = bars.Exists(b => LevelOf(b)?.Id == level.Id) ? all.Except(bars).Select(b => b.Id).ToHashSet() : [];
        if (others.Count == 0)
            bars = all;
        // O que não veio do Reação, como a estrutura de outro prédio no mesmo nível, afastaria o desenho e sairia sem nome.
        if (bars.Exists(b => LevelOf(b)?.Id == level.Id && BarNumbers.Of(b) is not null) && bars.Where(b => BarNumbers.Of(b) is null).ToList() is { Count: > 0 } strange)
        {
            bars = bars.Except(strange).ToList();
            others.UnionWith(strange.Select(b => b.Id));
            if (strange.Count(b => LevelOf(b)?.Id == level.Id) is > 0 and var left)
                before.Add($"{level.Name}: {left} viga(s) ou pilar(es) do nível sem número do Reação ficaram fora da planta de forma.");
        }

        // A viga inclinada (escada, rampa) aparece se estiver na altura do pavimento, mas não manda na altura do corte.
        var beams = bars.Where(b => b.StructuralType == StructuralType.Beam && LevelOf(b)?.Id == level.Id && ModelReader.EndsOf(b) is var (a, z) && Math.Abs(a.Z - z.Z) < 0.1 * a.DistanceTo(z)).ToList();
        var floors = SlabSheet.OnLevel(doc, level.Id);
        if (beams.Count + floors.Count == 0)
            throw new InvalidOperationException($"O nível {level.Name} não tem viga nem laje.");
        // O pilar do pavimento é o que chega nele; o que nasce sem outro embaixo também se identifica.
        var arriving = bars.Where(b => b.StructuralType == StructuralType.Column && LevelOf(b)?.Id == level.Id).ToList();
        var columns = arriving.Concat(bars.Where(b => b.StructuralType == StructuralType.Column && LevelIn(b, BuiltInParameter.FAMILY_BASE_LEVEL_PARAM)?.Id == level.Id
            && !arriving.Exists(c => Flat(c).DistanceTo(Flat(b)) < ModelReader.ToFeet(0.05)))).ToList();
        floors.AddRange(Unnumbered(doc, level, [.. beams, .. columns], others, before));
        var name = $"Forma {level.Name}";
        using (var views = new FilteredElementCollector(doc))
        {
            if (views.OfClass(typeof(ViewPlan)).Any(v => v.Name == name))
                throw new InvalidOperationException($"{name}: a folha já existe e acompanha o modelo. Para refazer, apague a folha, a planta e as tabelas dela.");
        }

        var block = TitleBlock(doc, titleBlock) ?? throw new InvalidOperationException("Não há carimbo carregado no projeto.");
        var lines = LinesOf(doc, block, before);
        PieceSheets.Titles(doc, before);
        return SheetArrange.Compose(doc, $"Folha: {name}", before, (part, warnings) =>
        {
            ViewSheet? sheet = null;
            var area = default(RevitSheetArea);
            Do(doc, "Planta de forma", () =>
            {
                Name(beams, "V");
                Name(columns, "P");
                sheet = ViewSheet.Create(doc, block.Id);
                sheet.Name = PieceSheets.LevelSheet("Forma", level);
                sheet.SheetNumber = number.Length > 0 ? number : PieceSheets.NextNumber(doc, sheet);
                doc.Regenerate();
                area = AreaOf(sheet, lines);
                Draw(doc, sheet, area, part, name, level, beams, columns, floors, others, warnings);
            });

            var tables = new List<ViewSchedule>();
            Do(doc, "Tabelas da forma", () =>
            {
                if (beams.Count > 0)
                    Try(warnings, "Tabela de vigas", () => tables.Add(Table(doc, BuiltInCategory.OST_StructuralFraming, $"Vigas - {level.Name}", BuiltInParameter.INSTANCE_REFERENCE_LEVEL_PARAM, level,
                        BuiltInParameter.STRUCTURAL_BEAM_END0_ELEVATION, warnings)));
                if (arriving.Count > 0)
                    Try(warnings, "Tabela de pilares", () => tables.Add(Table(doc, BuiltInCategory.OST_StructuralColumns, $"Pilares - {level.Name}", BuiltInParameter.SCHEDULE_TOP_LEVEL_PARAM, level,
                        BuiltInParameter.SCHEDULE_TOP_LEVEL_OFFSET_PARAM, warnings)));
                if (floors.Count > 0)
                    Try(warnings, "Tabela de lajes", () => tables.Add(Table(doc, BuiltInCategory.OST_Floors, $"Lajes - {level.Name}", BuiltInParameter.SCHEDULE_LEVEL_PARAM, level,
                        BuiltInParameter.FLOOR_HEIGHTABOVELEVEL_PARAM, warnings)));
            });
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

    private static void Draw(Document doc, ViewSheet sheet, RevitSheetArea area, double part, string name, Level level, List<FamilyInstance> beams, List<FamilyInstance> columns, List<Floor> floors, HashSet<ElementId> others, List<string> warnings)
    {
        // Os pilares passam do pavimento: deles só vale o lugar em planta.
        var here = beams.SelectMany(Corners).Concat(floors.SelectMany(SlabSheet.OutlineOf)).ToList();
        var (low, high) = (here.Min(p => p.Z), here.Max(p => p.Z));
        var corners = here.Concat(columns.SelectMany(Corners).Select(p => new XYZ(p.X, p.Y, high))).ToList();
        var middle = Middle(corners);
        var view = SlabSheet.Plan(doc, level, low, high, name, $"Forma do pavimento {level.Name} (nível {(Millimeters(level.Elevation) / 1000).ToString("0.00", System.Globalization.CultureInfo.GetCultureInfo("pt-BR"))} m)");
        // Só a estrutura do pavimento, sem os outros elementos do modelo nem as marcas das outras vistas.
        ElementId[] shown = [.. new[] { BuiltInCategory.OST_StructuralFraming, BuiltInCategory.OST_StructuralColumns, BuiltInCategory.OST_Floors, BuiltInCategory.OST_Walls, BuiltInCategory.OST_Stairs }.Select(c => new ElementId(c))];
        ElementId[] marks = [.. new[] { BuiltInCategory.OST_Elev, BuiltInCategory.OST_Sections, BuiltInCategory.OST_Callouts, BuiltInCategory.OST_ReferenceViewer }.Select(c => new ElementId(c))];
        foreach (var category in doc.Settings.Categories.Cast<Category>().Where(c => c.CategoryType == CategoryType.Model && !shown.Contains(c.Id)).Select(c => c.Id).Concat(marks).Where(view.CanCategoryBeHidden))
            view.SetCategoryHidden(category, true);
        // Com a laje transparente, as vigas saem em linha cheia embaixo dela, como na planta de forma.
        using (var clear = new OverrideGraphicSettings())
            view.SetCategoryOverrides(new ElementId(BuiltInCategory.OST_Floors), clear.SetSurfaceTransparency(100));

        int[] scales = [50, 75, 100, 125, 150, 200, 250];
        doc.Regenerate();
        var (width, height) = (Extent(corners, view.RightDirection), Extent(corners, view.UpDirection));
        var (freeWidth, freeHeight) = (area.Width - Tables - 12 - 2 * Around, area.Height - 2 * Around - Title);
        var scale = Math.Max(ScaleFor(width, freeWidth * part, scales), ScaleFor(height, freeHeight * part, scales));
        view.Scale = scale;
        Crop(view, corners, 24);
        doc.Regenerate();
        using (var seen = new FilteredElementCollector(doc, view.Id))
        {
            if (seen.WhereElementIsNotElementType().Where(e => others.Contains(e.Id) && e.CanBeHidden(view)).Select(e => e.Id).ToList() is { Count: > 0 } left)
                view.HideElements(left);
        }

        SlabSheet.Grids(doc, view, corners, warnings, 22);
        doc.Regenerate();

        var beamTag = TagOf(doc, BuiltInCategory.OST_StructuralFramingTags);
        var columnTag = TagOf(doc, BuiltInCategory.OST_StructuralColumnTags);
        (double X, double Y) On(XYZ point) => (SheetArrange.Along(point, view.RightDirection, view), SheetArrange.Along(point, view.UpDirection, view));
        RevitSheetArea BoxOf(List<XYZ> points) => points.ConvertAll(On) is var at ? new(at.Min(p => p.X), at.Min(p => p.Y), at.Max(p => p.X) - at.Min(p => p.X), at.Max(p => p.Y) - at.Min(p => p.Y)) : default;
        // Todas nascem no meio da peça: o tamanho de cada etiqueta só existe depois de regenerar, e é por ele que ela acha o lugar.
        var tags = new List<(IndependentTag Tag, Func<double, double, RevitFormLabel> Spots)>();
        var pieces = new List<RevitSheetArea>();
        foreach (var beam in beams)
        {
            var points = Corners(beam);
            var (start, end) = ModelReader.EndsOf(beam)!.Value;
            var along = new XYZ(end.X - start.X, end.Y - start.Y, 0).Normalize();
            var across = along.CrossProduct(XYZ.BasisZ);
            // O trecho entre os apoios, e não o eixo, que entra nos pilares.
            var line = across * ((points.Min(p => p.DotProduct(across)) + points.Max(p => p.DotProduct(across))) / 2);
            var (from, to) = (On(line + along * points.Min(p => p.DotProduct(along))), On(line + along * points.Max(p => p.DotProduct(along))));
            var thickness = Millimeters(Extent(points, across)) / scale;
            pieces.AddRange(RevitFormLabels.Strip(from, to, thickness));
            if (Mark(doc, view, beam, beamTag, Middle(points), Math.Abs(to.Y - from.Y) > Math.Abs(to.X - from.X) ? TagOrientation.Vertical : TagOrientation.Horizontal, warnings) is { } tag)
                tags.Add((tag, (w, h) => RevitFormLabels.OfBeam(w, h, from, to, thickness)));
        }

        foreach (var column in columns)
        {
            var points = Corners(column);
            var box = BoxOf(points);
            pieces.Add(box);
            if (Mark(doc, view, column, columnTag, Middle(points), TagOrientation.Horizontal, warnings) is { } tag)
                tags.Add((tag, (w, h) => RevitFormLabels.OfColumn(w, h, box)));
        }

        if (floors.Count > 0 && SlabSheet.SlabTag(doc, warnings) is { } slabTag)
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

        Chain(doc, view, corners, columns, view.RightDirection, view.UpDirection, warnings);
        Chain(doc, view, corners, columns, view.UpDirection, -view.RightDirection, warnings);
        doc.Regenerate();
        Try(warnings, "Lugar das etiquetas", () =>
        {
            var all = BoxOf(corners);
            var (left, top) = (all.X, all.Y + all.Height);
            // Eixos, as duas cadeias de cota, em cima e à esquerda, e as linhas de chamada delas, que saem dos eixos ou dos pilares.
            using var collector = new FilteredElementCollector(doc, view.Id);
            var lines = collector.OfClass(typeof(Grid)).Cast<Grid>().SelectMany(g => g.GetCurvesInView(DatumExtentType.ViewSpecific, view)).OfType<Line>()
                .SelectMany(l => RevitFormLabels.Strip(On(l.GetEndPoint(0)), On(l.GetEndPoint(1)), 0)).ToList();
            foreach (var away in new[] { FirstChain, SecondChain })
                lines.AddRange([new(left, top + away, all.Width, 0), new(left - away, all.Y, 0, all.Height)]);
            lines.AddRange(columns.Select(c => On(Flat(c))).SelectMany(at => new RevitSheetArea[] { new(at.X, top, 0, SecondChain), new(left - SecondChain, at.Y, SecondChain, 0) }));

            tags.RemoveAll(t => SheetArrange.Box(t.Tag, view) is null);
            var boxes = tags.ConvertAll(t => SheetArrange.Box(t.Tag, view)!.Value);
            foreach (var (tag, box, at) in tags.Zip(boxes, RevitFormLabels.Place([.. tags.Zip(boxes, (t, b) => t.Spots(b.Width, b.Height))], pieces, lines)))
                tag.Tag.TagHeadPosition += (view.RightDirection * Paper(at.X - box.X - box.Width / 2) + view.UpDirection * Paper(at.Y - box.Y - box.Height / 2)) * scale;
        });

        var (w, h) = (Millimeters(width) / scale, Millimeters(height) / scale);
        Place(doc, sheet, area, view, middle, Around + w / 2, area.Height - Around - h / 2, "1", w / 2, h / 2 + Around + 4);
        var port = sheet.GetAllViewports().Select(doc.GetElement).Cast<Viewport>().Single();
        PieceSheets.ChangeTitle(doc, port, "Peça", warnings);
        // A linha pega o texto todo, de uns 4,9 mm por letra.
        port.LabelLineLength = Paper(Math.Max(w, 4.9 * (view.get_Parameter(BuiltInParameter.VIEW_DESCRIPTION)?.AsString()?.Length ?? 25)));
    }

    private static IndependentTag? Mark(Document doc, View view, Element element, ElementId type, XYZ at, TagOrientation orientation, List<string> warnings)
    {
        IndependentTag? tag = null;
        Try(warnings, $"Etiqueta de {element.Name}", () =>
        {
            using var reference = new Reference(element);
            tag = IndependentTag.Create(doc, type, view.Id, reference, false, orientation, InPlane(view, at));
        });
        return tag;
    }

    /// <summary>A etiqueta ativa do Revit na categoria.</summary>
    private static ElementId TagOf(Document doc, BuiltInCategory category)
    {
        using var collector = new FilteredElementCollector(doc);
        var types = collector.OfCategory(category).OfClass(typeof(FamilySymbol)).Cast<FamilySymbol>().ToList();
        var type = types.Find(t => t.Id == doc.GetDefaultFamilyTypeId(new ElementId(category))) ?? types.FirstOrDefault() ?? throw new InvalidOperationException("Falta no projeto uma etiqueta de viga ou de pilar.");
        if (!type.IsActive)
            type.Activate();
        return type.Id;
    }

    /// <summary>Cotas ao longo de <paramref name="along"/>, do lado <paramref name="side"/>: a cadeia entre os eixos e o total. Sem eixos no projeto, entre os centros dos pilares.</summary>
    private static void Chain(Document doc, View view, List<XYZ> corners, List<FamilyInstance> columns, XYZ along, XYZ side, List<string> warnings) => Try(warnings, "Cotas da forma", () =>
    {
        bool Parallel(XYZ direction) => Math.Abs(direction.DotProduct(along)) > 0.9999;
        using var collector = new FilteredElementCollector(doc, view.Id);
        var stops = collector.OfClass(typeof(Grid)).Cast<Grid>().Where(g => g.Curve is Line line && Parallel(line.Direction.CrossProduct(XYZ.BasisZ)))
            .Select(g => (At: g.Curve.GetEndPoint(0).DotProduct(along), Reference: new Reference(g))).ToList();
        if (stops.Count < 2)
        {
            stops = columns.Where(c => c.Location is LocationPoint).SelectMany(c =>
                (Parallel(c.HandOrientation) ? c.GetReferences(FamilyInstanceReferenceType.CenterLeftRight) : Parallel(c.FacingOrientation) ? c.GetReferences(FamilyInstanceReferenceType.CenterFrontBack) : [])
                .Take(1).Select(r => (Flat(c).DotProduct(along), r))).ToList();
        }

        stops = stops.OrderBy(s => s.At).Aggregate(new List<(double At, Reference Reference)>(), (kept, s) =>
        {
            if (kept.Count == 0 || s.At - kept[^1].At > ModelReader.ToFeet(0.01))
                kept.Add(s);
            return kept;
        });
        if (stops.Count < 2)
            return;
        var (style, middle, half) = (DimensionStyle(doc, "Reação cm", 0.1), Middle(corners), Extent(corners, side) / 2);
        void Add(IEnumerable<Reference> references, double away)
        {
            var array = new ReferenceArray();
            foreach (var reference in references)
                array.Append(reference);
            var origin = InPlane(view, middle + side * (half + Paper(away) * view.Scale));
            using var line = Line.CreateBound(origin, origin + along);
            doc.Create.NewDimension(view, line, array, style);
        }

        Add(stops.Select(s => s.Reference), FirstChain);
        if (stops.Count > 2)
            Add([stops[0].Reference, stops[^1].Reference], SecondChain);
    });

    /// <summary>Tabela do Revit com nome, seção, elevação em relação ao nível e volume, somado no fim, das peças do pavimento.</summary>
    private static ViewSchedule Table(Document doc, BuiltInCategory category, string name, BuiltInParameter levelParameter, Level level, BuiltInParameter offset, List<string> warnings)
    {
        var table = ViewSchedule.CreateSchedule(doc, new ElementId(category));
        table.Name = name;
        var definition = table.Definition;
        definition.ClearFields();
        var available = definition.GetSchedulableFields();
        ScheduleField? Column(BuiltInParameter parameter, string heading, double width, ForgeTypeId? unit = null, double accuracy = 1)
        {
            if (available.FirstOrDefault(f => f.ParameterId == new ElementId(parameter)) is not { } source)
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

        var mark = Column(BuiltInParameter.ALL_MODEL_MARK, "Nome", 15);
        Column(BuiltInParameter.ELEM_TYPE_PARAM, category == BuiltInCategory.OST_Floors ? "Tipo" : "Seção", 32);
        Column(offset, "Elevação (cm)", 20, UnitTypeId.Centimeters);
        if (Column(BuiltInParameter.HOST_VOLUME_COMPUTED, "Volume (m³)", 18, UnitTypeId.CubicMeters, 0.01) is { } volume && volume.CanTotal())
        {
            volume.DisplayType = ScheduleFieldDisplayType.Totals;
            (definition.ShowGrandTotal, definition.ShowGrandTotalTitle) = (true, true);
        }

        var on = Column(levelParameter, "Nível", 20) ?? throw new InvalidOperationException("sem o nível a tabela mostraria o projeto inteiro");
        // O nível está no nome da tabela.
        on.IsHidden = true;
        // Só o que aparece na planta: a estrutura metálica do nível fica de fora.
        definition.IsFilteredBySheet = true;
        definition.AddFilter(new ScheduleFilter(on.FieldId, ScheduleFilterType.Equal, level.Id));
        if (mark is not null)
            definition.AddSortGroupField(new ScheduleSortGroupField(mark.FieldId));
        Letter(table);
        return table;
    }

    /// <summary>Põe na marca do Revit o nome das folhas de armação (V7, P3); a que o projetista já deu fica.</summary>
    private static void Name(List<FamilyInstance> bars, string code)
    {
        foreach (var bar in bars)
        {
            if (BarNumbers.Of(bar) is { } number && bar.get_Parameter(BuiltInParameter.ALL_MODEL_MARK) is { IsReadOnly: false } mark && string.IsNullOrWhiteSpace(mark.AsString()))
                mark.Set($"{code}{number}");
        }
    }

    private static Level? LevelIn(Element element, BuiltInParameter parameter) => element.get_Parameter(parameter)?.AsElementId() is { } id ? element.Document.GetElement(id) as Level : null;

    private static XYZ Flat(FamilyInstance column)
    {
        var at = column.Location is LocationPoint point ? point.Point : ModelReader.EndsOf(column)?.Start ?? XYZ.Zero;
        return new XYZ(at.X, at.Y, 0);
    }
}
