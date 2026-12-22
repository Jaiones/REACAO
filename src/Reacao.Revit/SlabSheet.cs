using Autodesk.Revit.DB;
using Autodesk.Revit.DB.Structure;
using static Reacao.Revit.RebarSheet;

namespace Reacao.Revit;

/// <summary>
/// Folha das lajes de um pavimento (ADR 0180, 10.1f), no arranjo das pranchas do João, em 1:50: uma planta com a armadura inferior
/// e outra com a superior, só com a barra do meio de cada conjunto, e a tabela de ferros. As plantas são do Revit, com filtro pela
/// partição do vergalhão, e não montagem: assim a barra ou a laje que chega depois também aparece.
/// </summary>
public static class SlabSheet
{
    private const string TagFamily = "Reação Laje";

    /// <summary>A de menor número entre as lajes do mesmo nível, que vale pelo pavimento; nulo se o elemento não é laje do Reação.</summary>
    internal static int? NumberOf(Element element) => element is Floor floor && BarNumbers.Of(floor) is not null && !ModelReader.IsFoundation(floor)
        ? OnLevel(floor.Document, floor.LevelId).Min(f => BarNumbers.Of(f)) : null;

    /// <summary>Partição do vergalhão da laje: é por ela que as plantas e a tabela escolhem as barras.</summary>
    internal static string Partition(Floor host, bool top) => $"{NameOf(host)} {(top ? "superior" : "inferior")}";

    /// <summary>Tabela de ferros de uma folha de lajes.</summary>
    internal static bool IsTable(ViewSchedule table, IEnumerable<Floor> hosts) => hosts.Any(h => table.Name == TableName(NameOf(h)));

    /// <summary>Cria a folha do pavimento desta laje; abre as próprias transações e, se algo falhar, desfaz todas.</summary>
    /// <param name="titleBlock">Nome do tipo ou da família do carimbo; sem ele, o mais usado nas folhas do projeto.</param>
    /// <returns>A folha e o que ficou para conferir.</returns>
    public static (ViewSheet Sheet, IReadOnlyList<string> Warnings) Create(Document doc, int slab, string number, string titleBlock = "")
    {
        ArgumentNullException.ThrowIfNull(doc);
        var warnings = new List<string>();
        var chosen = ModelReader.Slabs(doc).Find(f => !ModelReader.IsFoundation(f) && BarNumbers.Of(f) == slab) ?? throw new InvalidOperationException($"A laje {slab} não está no projeto.");
        var floors = OnLevel(doc, chosen.LevelId);
        var rebars = RebarWriter.Existing(doc, floors.Select(f => f.Id).ToHashSet()).Select(doc.GetElement).Cast<Rebar>().ToList();
        if (rebars.Count == 0)
            throw new InvalidOperationException($"As lajes do nível da laje {slab} não têm armadura do Reação. Receba o pacote com armadura antes.");
        var name = NameOf(chosen);
        using (var tables = new FilteredElementCollector(doc))
        {
            if (tables.OfClass(typeof(ViewSchedule)).Any(t => t.Name == TableName(name)))
                throw new InvalidOperationException($"{name}: a folha já existe e acompanha o modelo. Para refazer, apague a folha, as plantas e a tabela dela.");
        }

        var block = TitleBlock(doc, titleBlock) ?? throw new InvalidOperationException("Não há carimbo carregado no projeto.");
        using var all = new TransactionGroup(doc, $"Folha: {name}");
        all.Start();
        ViewSheet? sheet = null;
        var tableAt = XYZ.Zero;
        Do(doc, "Vistas", () =>
        {
            sheet = ViewSheet.Create(doc, block.Id);
            (sheet.SheetNumber, sheet.Name) = (number, $"Armação - {name}");
            doc.Regenerate();
            tableAt = Draw(doc, sheet, name, floors, rebars, warnings);
        });

        ViewSchedule? table = null;
        Do(doc, "Tabela de ferros", () => Try(warnings, "Tabela de ferros", () =>
        {
            table = ViewSchedule.CreateSchedule(doc, new ElementId(BuiltInCategory.OST_Rebar));
            Fill(table, TableName(name), warnings);
            var partition = table.Definition.AddField(table.Definition.GetSchedulableFields().First(f => f.ParameterId == new ElementId(BuiltInParameter.NUMBER_PARTITION_PARAM)));
            partition.IsHidden = true;
            table.Definition.AddFilter(new ScheduleFilter(partition.FieldId, ScheduleFilterType.BeginsWith, name + " "));
        }));
        if (table is not null)
        {
            Do(doc, "Tabela na folha", () =>
            {
                table.RefreshData();
                ScheduleSheetInstance.Create(doc, sheet!.Id, table.Id, tableAt);
            });
        }

        all.Assimilate();
        return (sheet!, warnings);
    }

    /// <returns>O canto da tabela de ferros na folha.</returns>
    private static XYZ Draw(Document doc, ViewSheet sheet, string name, List<Floor> floors, List<Rebar> rebars, List<string> warnings)
    {
        const double Left = 50, Between = 45, Top = 50, Table = 125, Title = 20, TitleWidth = 105;
        var corners = floors.SelectMany(OutlineOf).ToList();
        var middle = Middle(corners);
        var (sheetWidth, sheetHeight) = (Millimeters(sheet.Outline.Max.U - sheet.Outline.Min.U), Millimeters(sheet.Outline.Max.V - sheet.Outline.Min.V));
        bool IsTop(Rebar r) => Height(r) > Middle(OutlineOf((Floor)doc.GetElement(r.GetHostId()))).Z;
        var faces = new[] { (Top: false, Title: "Armadura inferior"), (Top: true, Title: "Armadura superior") }
            .Select(f => (f.Top, f.Title, Bars: rebars.Where(r => IsTop(r) == f.Top).ToList())).Where(f => f.Bars.Count > 0).ToList();
        var (tag, slabTag) = (TagType(doc, "malha", warnings), SlabTag(doc, warnings));

        var views = new List<ViewPlan>();
        foreach (var (top, title, bars) in faces)
        {
            var view = Plan(doc, floors, $"{name} - {title}", title);
            views.Add(view);
            Only(doc, view, Partition(floors[0], top));
        }

        // Lado a lado se couberem em 1:50; senão, uma sobre a outra na escala que couber.
        doc.Regenerate();
        var (width, height) = (Extent(corners, views[0].RightDirection), Extent(corners, views[0].UpDirection));
        var (freeWidth, freeHeight) = (sheetWidth - Left - 25, sheetHeight - Top - 60);
        var beside = views.Count == 1 || (views.Count * width / 50 <= Paper(freeWidth - Table - Between) && height / 50 <= Paper(freeHeight));
        var scale = beside
            ? Math.Max(ScaleFor(views.Count * width, freeWidth - Table - Between * (views.Count - 1), 50, 75, 100, 125, 200), ScaleFor(height, freeHeight, 50, 75, 100, 125, 200))
            : Math.Max(ScaleFor(width, freeWidth - Table, 50, 75, 100, 125, 200), ScaleFor(views.Count * height, freeHeight - Between, 50, 75, 100, 125, 200));
        var (w, h) = (Millimeters(width) / scale, Millimeters(height) / scale);
        var slot = Math.Max(w, TitleWidth);
        for (var i = 0; i < views.Count; i++)
        {
            var view = views[i];
            view.Scale = scale;
            Crop(view, corners, 12);
            Grids(doc, view, corners, warnings);
            foreach (var bar in faces[i].Bars)
                bar.SetUnobscuredInView(view, true);
            doc.Regenerate();
            // As curtas primeiro, que têm menos lugar para a etiqueta.
            var taken = new Labels(view, corners);
            foreach (var bar in faces[i].Bars.OrderBy(b => Longest(b).Length))
            {
                if (bar.CanApplyPresentationMode(view))
                    bar.SetPresentationMode(view, RebarPresentationMode.Middle);
                var axis = Axis(bar, bar.NumberOfBarPositions / 2).OrderBy(p => p.DotProduct(view.RightDirection + view.UpDirection)).ToList();
                var along = axis[^1] - axis[0];
                var vertical = Math.Abs(along.DotProduct(view.UpDirection)) > Math.Abs(along.DotProduct(view.RightDirection));
                var aside = (vertical ? -view.RightDirection : view.UpDirection) * (Paper(1) * scale);
                // A um quarto do comprimento, para as das duas direções não se cruzarem no meio da laje; sem lugar, afasta-se com linha de chamada.
                var places = new[] { 2.5, -2.5, 7, -7, 11.5, -11.5, 16, -16, 20.5, -20.5 }.SelectMany(away => new[] { 0.25, 0.75, 0.5, 0.1, 0.9 }.Select(f => (At: axis[0] + along * f + aside * away, On: axis[0] + along * f, Away: Math.Abs(away))));
                var place = taken.Take(places, p => p.At, vertical ? 4 : 42, vertical ? 42 : 4);
                Tag(doc, view, bar, tag, InPlane(view, place.At), vertical ? TagOrientation.Vertical : TagOrientation.Horizontal, warnings, leader: place.Away > 3, end: InPlane(view, place.On));
            }

            if (slabTag is not null)
            {
                foreach (var floor in floors)
                {
                    var own = OutlineOf(floor);
                    var holes = LoopsOf(floor).Skip(1).ToList();
                    double[] steps = [0.2, -0.2, 0.3, -0.3, 0.1, -0.1, 0.4, -0.4, 0];
                    var spots = steps.SelectMany(u => steps.Select(v => Middle(own) + view.RightDirection * (Extent(own, view.RightDirection) * u) + view.UpDirection * (Extent(own, view.UpDirection) * v)))
                        .Where(p => !holes.Exists(h => new[] { view.RightDirection, view.UpDirection }.All(d => Math.Abs((p - Middle(h)).DotProduct(d)) < Extent(h, d) / 2 + Paper(6) * scale)));
                    var at = taken.Take(spots.DefaultIfEmpty(Middle(own)), p => p, 24, 9);
                    Try(warnings, $"Etiqueta da laje {BarNumbers.Of(floor)}", () =>
                    {
                        using var reference = new Reference(floor);
                        IndependentTag.Create(doc, slabTag, view.Id, reference, false, TagOrientation.Horizontal, InPlane(view, at));
                    });
                }
            }

            var (x, y) = beside ? (Left + w / 2 + i * (slot + Between), sheetHeight - Top - h / 2) : (Left + w / 2, sheetHeight - Top - h / 2 - i * (h + Between));
            Place(doc, sheet, view, middle, x, y, $"{i + 1}", w / 2, -(h / 2 + Title));
        }

        var right = Left + (beside ? views.Count : 1) * (slot + Between);
        if (right + Table > sheetWidth || (beside ? h : views.Count * h + Between) > freeHeight)
            warnings.Add("O desenho passa do tamanho da folha: use um carimbo maior.");
        return new XYZ(sheet.Outline.Min.U + Paper(right), sheet.Outline.Min.V + Paper(sheetHeight - Top), 0);
    }

    /// <summary>Planta estrutural do nível, cortada logo acima da laje: os pilares que seguem aparecem cortados e as vigas, tracejadas.</summary>
    private static ViewPlan Plan(Document doc, List<Floor> floors, string name, string title)
    {
        using var collector = new FilteredElementCollector(doc);
        var types = collector.OfClass(typeof(ViewFamilyType)).Cast<ViewFamilyType>().ToList();
        var type = types.Find(t => t.ViewFamily == ViewFamily.StructuralPlan) ?? types.Find(t => t.ViewFamily == ViewFamily.FloorPlan)
            ?? throw new InvalidOperationException("O projeto não tem tipo de vista de planta.");
        var level = (Level)doc.GetElement(floors[0].LevelId);
        var view = ViewPlan.Create(doc, type.Id, level.Id);
        view.ViewTemplateId = ElementId.InvalidElementId;
        (view.Name, view.DetailLevel, view.Discipline) = (name, ViewDetailLevel.Fine, ViewDiscipline.Structural);
        view.get_Parameter(BuiltInParameter.VIEW_DESCRIPTION)?.Set(title.ToUpperInvariant());
        view.get_Parameter(BuiltInParameter.VIEW_SHOW_HIDDEN_LINES)?.Set(2);
        var heights = floors.SelectMany(OutlineOf).Select(p => p.Z).ToList();
        using var range = view.GetViewRange();
        foreach (var plane in new[] { PlanViewPlane.TopClipPlane, PlanViewPlane.CutPlane, PlanViewPlane.BottomClipPlane, PlanViewPlane.ViewDepthPlane })
        {
            range.SetLevelId(plane, level.Id);
            var at = plane is PlanViewPlane.TopClipPlane or PlanViewPlane.CutPlane ? heights.Max() + ModelReader.ToFeet(0.10) : heights.Min() - ModelReader.ToFeet(0.10);
            range.SetOffset(plane, at - level.ProjectElevation);
        }

        view.SetViewRange(range);
        using var blue = new Color(0, 0, 255);
        using var steel = new OverrideGraphicSettings();
        steel.SetProjectionLineColor(blue).SetCutLineColor(blue).SetProjectionLineWeight(2).SetCutLineWeight(2).SetDetailLevel(ViewDetailLevel.Coarse);
        view.SetCategoryOverrides(new ElementId(BuiltInCategory.OST_Rebar), steel);
        return view;
    }

    /// <summary>Filtro nativo que esconde o vergalhão de outra partição.</summary>
    private static void Only(Document doc, View view, string partition)
    {
        // Nome de filtro não aceita dois-pontos.
        var name = $"Reação - só {partition}";
        using var collector = new FilteredElementCollector(doc);
        var filter = collector.OfClass(typeof(ParameterFilterElement)).Cast<ParameterFilterElement>().FirstOrDefault(f => f.Name == name);
        if (filter is null)
        {
            using var other = new ElementParameterFilter(ParameterFilterRuleFactory.CreateNotEqualsRule(new ElementId(BuiltInParameter.NUMBER_PARTITION_PARAM), partition));
            filter = ParameterFilterElement.Create(doc, name, [new ElementId(BuiltInCategory.OST_Rebar)], other);
        }

        view.AddFilter(filter.Id);
        view.SetFilterVisibility(filter.Id, false);
    }

    private static ElementId? SlabTag(Document doc, List<string> warnings)
    {
        var types = TagTypes(doc, BuiltInCategory.OST_FloorTags, TagFamily);
        var type = types.Find(t => t.FamilyName == TagFamily) ?? types.Find(t => t.Id == doc.GetDefaultFamilyTypeId(new ElementId(BuiltInCategory.OST_FloorTags))) ?? types.FirstOrDefault();
        if (type is null)
        {
            warnings.Add("Não há etiqueta de piso carregada no projeto: as lajes saem sem o nome e a espessura.");
            return null;
        }

        if (!type.IsActive)
            type.Activate();
        return type.Id;
    }

    /// <summary>Contorno e depois as aberturas, pelo esboço: na junção com as vigas o sólido da laje perde as bordas.</summary>
    private static List<List<XYZ>> LoopsOf(Floor floor) => ((Sketch)floor.Document.GetElement(floor.SketchId)).Profile.Cast<CurveArray>()
        .Select(l => l.Cast<Curve>().SelectMany(c => c.Tessellate()).ToList()).OrderByDescending(l => Extent(l, XYZ.BasisX) * Extent(l, XYZ.BasisY)).ToList();

    /// <summary>Cantos do contorno na face de baixo e na de cima.</summary>
    private static List<XYZ> OutlineOf(Floor floor)
    {
        var top = ((Level)floor.Document.GetElement(floor.LevelId)).ProjectElevation + floor.get_Parameter(BuiltInParameter.FLOOR_HEIGHTABOVELEVEL_PARAM).AsDouble();
        var bottom = top - floor.get_Parameter(BuiltInParameter.FLOOR_ATTR_THICKNESS_PARAM).AsDouble();
        return LoopsOf(floor)[0].SelectMany(p => new[] { new XYZ(p.X, p.Y, bottom), new XYZ(p.X, p.Y, top) }).ToList();
    }

    /// <summary>Encurta os eixos do projeto em volta do desenho, só nesta vista, e esconde os que não passam por ele.</summary>
    private static void Grids(Document doc, View view, List<XYZ> corners, List<string> warnings)
    {
        using var collector = new FilteredElementCollector(doc, view.Id);
        var (middle, margin) = (Middle(corners), Paper(10) * view.Scale);
        var hidden = new List<ElementId>();
        foreach (var grid in collector.OfClass(typeof(Grid)).Cast<Grid>().ToList())
        {
            if (!grid.CanBeVisibleInView(view))
                continue;
            if (grid.GetCurvesInView(DatumExtentType.Model, view).OfType<Line>().FirstOrDefault() is not { } line)
            {
                hidden.Add(grid.Id);
                continue;
            }

            // Trecho da reta dentro do retângulo do desenho com a margem.
            var (from, to, origin, direction) = (double.MinValue, double.MaxValue, line.GetEndPoint(0), line.Direction);
            foreach (var axis in new[] { view.RightDirection, view.UpDirection })
            {
                var (offset, slope, half) = ((origin - middle).DotProduct(axis), direction.DotProduct(axis), Extent(corners, axis) / 2);
                if (Math.Abs(slope) < 1e-9)
                {
                    if (Math.Abs(offset) > half + 1e-3)
                        to = double.MinValue;
                    continue;
                }

                var (p, q) = ((-half - margin - offset) / slope, (half + margin - offset) / slope);
                (from, to) = (Math.Max(from, Math.Min(p, q)), Math.Min(to, Math.Max(p, q)));
            }

            if (to - from < margin)
            {
                hidden.Add(grid.Id);
                continue;
            }

            Try(warnings, $"Eixo {grid.Name}", () =>
            {
                grid.SetDatumExtentType(DatumEnds.End0, view, DatumExtentType.ViewSpecific);
                grid.SetDatumExtentType(DatumEnds.End1, view, DatumExtentType.ViewSpecific);
                using var part = Line.CreateBound(origin + direction * from, origin + direction * to);
                grid.SetCurveInView(DatumExtentType.ViewSpecific, view, part);
            });
        }

        if (hidden.Count > 0)
            view.HideElements(hidden);
    }

    /// <summary>Lugares já ocupados pelas etiquetas, em milímetros de papel a partir do meio do desenho.</summary>
    private sealed class Labels(View view, List<XYZ> corners)
    {
        private readonly List<(double X, double Y, double Width, double Height)> _taken = [];

        /// <summary>O primeiro lugar em que a etiqueta não encosta em outra nem sai do desenho; se nenhum serve, o primeiro.</summary>
        public T Take<T>(IEnumerable<T> places, Func<T, XYZ> at, double width, double height)
        {
            var all = places.ToList();
            var middle = Middle(corners);
            (double X, double Y, double Width, double Height) Box(T place)
            {
                var from = at(place) - middle;
                return (Millimeters(from.DotProduct(view.RightDirection)) / view.Scale, Millimeters(from.DotProduct(view.UpDirection)) / view.Scale, width, height);
            }

            bool Free(T place)
            {
                var box = Box(place);
                return Math.Abs(box.X) + width / 2 < Millimeters(Extent(corners, view.RightDirection)) / view.Scale / 2 + 12
                    && Math.Abs(box.Y) + height / 2 < Millimeters(Extent(corners, view.UpDirection)) / view.Scale / 2 + 12
                    && _taken.TrueForAll(t => Math.Abs(t.X - box.X) > (t.Width + width) / 2 || Math.Abs(t.Y - box.Y) > (t.Height + height) / 2);
            }

            var chosen = all.Exists(Free) ? all.First(Free) : all[0];
            _taken.Add(Box(chosen));
            return chosen;
        }
    }

    private static List<Floor> OnLevel(Document doc, ElementId level) => ModelReader.Slabs(doc).Where(f => !ModelReader.IsFoundation(f) && f.LevelId == level).ToList();

    private static string NameOf(Floor floor) => $"Lajes {floor.Document.GetElement(floor.LevelId).Name}";

    private static string TableName(string name) => $"{name} - Ferros";
}
