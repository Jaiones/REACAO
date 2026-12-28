using Autodesk.Revit.DB;
using Reacao.Interop.Revit;
using static Reacao.Revit.RebarSheet;

namespace Reacao.Revit;

/// <summary>
/// Planta de locação das fundações e dos pilares de concreto (ADR 0180, 10.1f), no arranjo das pranchas do João: eixos cotados, cada fundação
/// cotada a partir do eixo, os nomes e a tabela com o centro de cada pilar, os esforços e as medidas. Tudo é elemento do Revit.
/// </summary>
public static class LocationSheet
{
    private const string PlanName = "Locação das fundações";

    /// <summary>Papel (mm) em volta do desenho, para o título e do desenho às duas linhas de cota.</summary>
    private const double Around = 46, Title = 26, FirstChain = 14, SecondChain = 22;

    /// <summary>Papel (mm) da borda da fundação à cota dela.</summary>
    private const double Beside = 6;

    /// <summary>Se o elemento é fundação que veio do Reação.</summary>
    internal static bool Has(Element element) => FoundationSheet.NumberOf(element) is > 0;

    /// <summary>Cria a folha; abre as próprias transações e, se algo falhar, desfaz todas.</summary>
    /// <param name="number">Número da folha; vazio = o seguinte ao maior do projeto.</param>
    /// <param name="titleBlock">Nome do tipo ou da família do carimbo; sem ele, o mais usado nas folhas do projeto.</param>
    /// <returns>A folha e o que ficou para conferir.</returns>
    public static (ViewSheet Sheet, IReadOnlyList<string> Warnings) Create(Document doc, string number = "", string titleBlock = "")
    {
        ArgumentNullException.ThrowIfNull(doc);
        var before = new List<string>();
        using (var views = new FilteredElementCollector(doc))
        {
            if (views.OfClass(typeof(ViewPlan)).Any(v => v.Name == PlanName))
                throw new InvalidOperationException($"{PlanName}: a folha já existe e acompanha o modelo. Para refazer, apague a folha, a planta e a tabela dela.");
        }

        var foundations = FoundationData.Find(doc);
        if (foundations.Count == 0)
            throw new InvalidOperationException("Não há fundação do Reação com pilar de concreto em cima. A locação dos pilares de aço sai em Folhas de aço.");
        var block = TitleBlock(doc, titleBlock) ?? throw new InvalidOperationException("Não há carimbo carregado no projeto.");
        var lines = LinesOf(doc, block, before);
        PieceSheets.Titles(doc, before);
        return SheetArrange.Compose(doc, "Folha: planta de locação", before, (part, warnings) =>
        {
            ViewSheet? sheet = null;
            ViewSchedule? table = null;
            var (area, corner, taken) = (default(RevitSheetArea), (X: 0.0, Y: 0.0), new List<RevitSheetArea>());
            ViewPlan? view = null;
            Do(doc, "Planta de locação", () =>
            {
                FormSheet.Name([.. foundations.SelectMany(f => f.Columns)], "P");
                foundations.SelectMany(f => f.Columns).ToList().ForEach(FormData.MarkType);
                FoundationData.Write(doc, foundations);
                sheet = ViewSheet.Create(doc, block.Id);
                PieceSheets.Collect(sheet, warnings);
                sheet.Name = PlanName;
                sheet.SheetNumber = number.Length > 0 ? number : PieceSheets.NextNumber(doc, sheet);
                doc.Regenerate();
                area = AreaOf(sheet, lines);
                table = Table(doc, Origin(doc, warnings), warnings, out var wide);
                // Duas linhas de cabeçalho e o título; a linha do Revit com letra de 2 mm tem uns 4 mm.
                (view, corner) = Draw(doc, sheet, area, part, foundations, wide, 28 + 4.2 * foundations.Count, taken, warnings);
            });
            Try(warnings, "Etiqueta da fundação", () => FootingTag(doc, view!, foundations[0]));
            Do(doc, "Nomes na locação", () => Try(warnings, "Nomes na locação", () => Names(doc, view!, foundations, taken, warnings)));
            // Em transação própria: a cópia só tem tamanho depois de gravada.
            Do(doc, "Tabela de locação na folha", () => ScheduleSheetInstance.Create(doc, sheet!.Id, table!.Id, At(area, corner.X, corner.Y)));
            return (sheet!, area);
        });
    }

    /// <summary>Põe em dia, depois de receber o pacote, o que a tabela mostra; precisa de transação aberta.</summary>
    internal static void Refresh(Document doc)
    {
        using var views = new FilteredElementCollector(doc);
        if (views.OfClass(typeof(ViewPlan)).Any(v => v.Name == PlanName))
            FoundationData.Write(doc, FoundationData.Find(doc));
    }

    /// <summary>A planta na folha.</summary>
    /// <returns>A planta e o canto de cima, à esquerda, da tabela no campo livre (mm).</returns>
    private static (ViewPlan View, (double X, double Y) Table) Draw(Document doc, ViewSheet sheet, RevitSheetArea area, double part, List<LocatedFoundation> foundations, double wide, double tall, List<RevitSheetArea> taken, List<string> warnings)
    {
        var corners = foundations.SelectMany(f => Corners(f.Element)).ToList();
        var (low, high, middle) = (corners.Min(p => p.Z), corners.Max(p => p.Z), Middle(corners));
        var level = ModelReader.Levels(doc).MinBy(l => Math.Abs(l.ProjectElevation - high)) ?? throw new InvalidOperationException("O projeto não tem nível.");
        var view = SlabSheet.Plan(doc, level, low, high, PlanName, "Planta de locação");
        Dress(view);
        doc.Regenerate();

        int[] scales = [25, 50, 75, 100, 125, 150, 200, 250];
        var (width, height) = (Extent(corners, view.RightDirection), Extent(corners, view.UpDirection));
        // A tabela vai ao lado ou embaixo da planta, onde o desenho sai maior.
        var (freeWidth, freeHeight) = (area.Width - 2 * Around, area.Height - Title - 2 * Around);
        var beside = Math.Max(ScaleFor(width, (freeWidth - wide - 12) * part, scales), ScaleFor(height, freeHeight * part, scales));
        var under = Math.Max(ScaleFor(width, freeWidth * part, scales), ScaleFor(height, (freeHeight - tall - 12) * part, scales));
        var scale = Math.Min(beside, under);
        view.Scale = scale;
        Crop(view, corners, 44);
        doc.Regenerate();
        var kept = foundations.SelectMany(f => f.Columns.Select(c => c.Id).Append(f.Element.Id).Concat(ModelReader.Piles(doc, f.Number).Select(p => p.Id))).ToHashSet();
        using (var seen = new FilteredElementCollector(doc, view.Id))
        {
            FormSheet.Hide(view, seen.WherePasses(new ElementMulticategoryFilter([BuiltInCategory.OST_StructuralColumns, BuiltInCategory.OST_StructuralFoundation])).Select(e => e.Id).Where(id => !kept.Contains(id)).ToHashSet());
        }

        SlabSheet.Grids(doc, view, corners, warnings, 31);
        doc.Regenerate();
        Axes(doc, view, corners, view.RightDirection, view.UpDirection, taken, warnings);
        Axes(doc, view, corners, view.UpDirection, -view.RightDirection, taken, warnings);
        foreach (var foundation in foundations)
            Measure(doc, view, foundation, taken, warnings);

        var (w, h) = (Millimeters(width) / scale, Millimeters(height) / scale);
        var label = Math.Max(w, 5.1 * "PLANTA DE LOCAÇÃO".Length);
        var aside = beside < under;
        var x = Math.Max(w / 2 + Around, (area.Width - (aside ? wide + 12 : 0)) / 2);
        var y = area.Height - Math.Max(0, (freeHeight - h - (aside ? 0 : tall + 12)) / 2) - Around - h / 2;
        Place(doc, sheet, area, view, middle, x, y, "1", Math.Min(label / 2, x), h / 2 + Around + 4);
        var port = sheet.GetAllViewports().Select(doc.GetElement).Cast<Viewport>().Single();
        PieceSheets.ChangeTitle(doc, port, "Peça", warnings);
        port.LabelLineLength = Paper(label);
        return (view, aside ? (area.Width - wide - 6, area.Height - 6) : (Math.Max(0, x - wide / 2), y - h / 2 - Around - Title));
    }

    /// <summary>Só as fundações e os pilares.</summary>
    private static void Dress(ViewPlan view)
    {
        FormSheet.OnlyStructure(view);
        FormData.Paint(view);
        foreach (var category in new[] { BuiltInCategory.OST_StructuralFraming, BuiltInCategory.OST_Floors, BuiltInCategory.OST_Walls, BuiltInCategory.OST_Stairs }.Select(c => new ElementId(c)).Where(view.CanCategoryBeHidden))
            view.SetCategoryHidden(category, true);
        view.SetCategoryHidden(new ElementId(BuiltInCategory.OST_StructuralFoundation), false);
        using var plain = new OverrideGraphicSettings();
        view.SetCategoryOverrides(new ElementId(BuiltInCategory.OST_StructuralFoundation), plain.SetSurfaceForegroundPatternVisible(false).SetSurfaceBackgroundPatternVisible(false)
            .SetProjectionLineWeight(3));
    }

    /// <summary>Eixos da planta que cortam <paramref name="along"/>, na ordem.</summary>
    private static List<(double At, Reference Reference)> GridsAcross(Document doc, View view, XYZ along)
    {
        using var collector = new FilteredElementCollector(doc, view.Id);
        return [.. collector.OfClass(typeof(Grid)).Cast<Grid>().Where(g => g.Curve is Line line && Math.Abs(line.Direction.DotProduct(along)) < 1e-3)
            .Select(g => (At: g.Curve.GetEndPoint(0).DotProduct(along), Reference: new Reference(g))).OrderBy(g => g.At)];
    }

    /// <summary>Cota de eixo a eixo e o total, do lado <paramref name="side"/> do desenho.</summary>
    private static void Axes(Document doc, View view, List<XYZ> corners, XYZ along, XYZ side, List<RevitSheetArea> taken, List<string> warnings) => Try(warnings, "Cotas entre eixos", () =>
    {
        var axes = GridsAcross(doc, view, along);
        if (axes.Count < 2)
        {
            warnings.Add("Locação: há menos de dois eixos numa das direções, e ela saiu sem a cota entre eixos. Valem o X e o Y da tabela.");
            return;
        }

        var (middle, half) = (Middle(corners), Extent(corners, side) / 2);
        bool Chain(List<(double At, Reference Reference)> stops, double away)
        {
            var origin = middle + side * (half + Paper(away) * view.Scale);
            if (!FormSheet.Dimension(doc, view, stops, along, side, origin))
                return false;
            taken.Add(Strip(view, origin, along, stops[0].At, stops[^1].At));
            return true;
        }

        if (!Chain(axes, FirstChain))
            warnings.Add("Locação: o Revit não aceitou a cota entre os eixos de uma das direções.");
        if (axes.Count > 2)
            Chain([axes[0], axes[^1]], SecondChain);
    });

    /// <summary>Linha de cota e o número dela, no papel.</summary>
    private static RevitSheetArea Strip(View view, XYZ origin, XYZ along, double from, double to)
    {
        XYZ On(double at) => origin + along * (at - origin.DotProduct(along));
        var (a, b) = (On(from), On(to));
        double Across(XYZ p) => SheetArrange.Along(p, view.RightDirection, view);
        double Up(XYZ p) => SheetArrange.Along(p, view.UpDirection, view);
        // O número fica em cima da linha ou, na vertical, à esquerda dela.
        var upright = Math.Abs(Up(b) - Up(a)) > Math.Abs(Across(b) - Across(a));
        var (left, bottom) = (Math.Min(Across(a), Across(b)) - (upright ? 4 : 2), Math.Min(Up(a), Up(b)) - 2);
        return new(left, bottom, Math.Abs(Across(b) - Across(a)) + (upright ? 6 : 4), Math.Abs(Up(b) - Up(a)) + (upright ? 4 : 6));
    }

    /// <summary>Lados da fundação a partir do eixo que passa mais perto do pilar e, se o pilar não está nele, a distância entre os dois.</summary>
    private static void Measure(Document doc, View view, LocatedFoundation foundation, List<RevitSheetArea> taken, List<string> warnings) => Try(warnings, $"Cotas da fundação {foundation.Number}", () =>
    {
        var (corners, faces, edges) = (Corners(foundation.Element), Faces(foundation.Element), Edges(foundation.Element));
        var middle = Middle(corners);
        var center = Middle([.. foundation.Columns.Select(FoundationData.CenterOf)]);
        foreach (var (along, side) in new[] { (foundation.Along, -foundation.Across), (foundation.Across, -foundation.Along) })
        {
            var (from, to) = FormSheet.Span(corners, along);
            var ends = new[] { from, to }.SelectMany(at => ReferencesAt(faces, edges, along, at).Take(1).Select(r => (At: at, Reference: r))).ToList();
            var axis = GridsAcross(doc, view, along).OrderBy(g => Math.Abs(g.At - center.DotProduct(along))).Take(1).ToList();
            var origin = middle + side * (Extent(corners, side) / 2 + Paper(Beside) * view.Scale);
            var inside = axis.Where(a => a.At > from + ModelReader.ToFeet(0.05) && a.At < to - ModelReader.ToFeet(0.05)).ToList();
            List<double> crossing = [.. GridsAcross(doc, view, along).Select(g => g.At)];
            if (ends.Count == 2 && ((inside.Count > 0 && FormSheet.Dimension(doc, view, [ends[0], inside[0], ends[1]], along, side, origin, axes: crossing)) || FormSheet.Dimension(doc, view, ends, along, side, origin)))
                taken.Add(Strip(view, origin, along, from, to));
            else
                warnings.Add($"Fundação {foundation.Number}: o Revit não aceitou a cota de um lado; vale a medida da tabela.");

            if (foundation.Columns is not [var column] || axis.Count == 0 || Math.Abs(axis[0].At - center.DotProduct(along)) < ModelReader.ToFeet(0.005))
                continue;
            var plane = Math.Abs(column.HandOrientation.DotProduct(along)) > 0.9999 ? column.GetReferences(FamilyInstanceReferenceType.CenterLeftRight)
                : Math.Abs(column.FacingOrientation.DotProduct(along)) > 0.9999 ? column.GetReferences(FamilyInstanceReferenceType.CenterFrontBack) : [];
            var stops = plane.Take(1).Select(r => (At: center.DotProduct(along), Reference: r)).Append(axis[0]).OrderBy(s => s.At).ToList();
            // Do outro lado do pilar, dentro da fundação.
            var beyond = center - side * (Extent(Corners(column), side) / 2 + Paper(3) * view.Scale);
            if (stops.Count == 2 && FormSheet.Dimension(doc, view, stops, along, side, beyond))
                taken.Add(Strip(view, beyond, along, stops[0].At, stops[1].At));
            else
                warnings.Add($"Fundação {foundation.Number}: o pilar está fora do eixo, e o Revit não aceitou a cota; valem o X e o Y da tabela.");
        }
    });

    private const string OwnTag = "Reação Fundação";

    /// <summary>
    /// Carrega a etiqueta que mostra a marca da fundação, se o projeto não tem uma: é a de pilar do próprio projeto com a categoria trocada, porque a
    /// API não cria texto de etiqueta. A família só abre fora de transação.
    /// </summary>
    private static void FootingTag(Document doc, View view, LocatedFoundation sample)
    {
        ElementId? source = null;
        Do(doc, "Etiqueta de partida", () =>
        {
            var missing = new List<string>();
            if (TagTypes(doc, BuiltInCategory.OST_StructuralFoundationTags, OwnTag).Count > 0)
                FormSheet.TagOf(doc, view, BuiltInCategory.OST_StructuralFoundationTags, OwnTag, sample.Element, missing, markOnly: true);
            else
                missing.Add("");
            if (missing.Count > 0)
                source = FormSheet.TagOf(doc, view, BuiltInCategory.OST_StructuralColumnTags, "Reação Pilar", sample.Columns[0], [], markOnly: true);
        });
        if (source is null)
            return;
        var family = doc.EditFamily(((FamilySymbol)doc.GetElement(source)).Family);
        var folder = Directory.CreateTempSubdirectory("reacao");
        try
        {
            using var texts = new FilteredElementCollector(family);
            var labels = texts.OfClass(typeof(TextElement)).ToLookup(t => family.GetElement(t.GetTypeId()).get_Parameter(BuiltInParameter.TEXT_SIZE)?.AsDouble() ?? 0, t => t.Id);
            Do(family, "Categoria da etiqueta", () =>
            {
                family.OwnerFamily.FamilyCategory = Category.GetCategory(family, BuiltInCategory.OST_StructuralFoundationTags);
                // A linha de letra menor é a seção do pilar, que a fundação não tem e sairia como "?".
                family.Delete([.. labels.OrderByDescending(l => l.Key).Skip(1).SelectMany(l => l)]);
            });
            var file = Path.Combine(folder.FullName, OwnTag + ".rfa");
            using var options = new SaveAsOptions { OverwriteExistingFile = true };
            family.SaveAs(file, options);
            Do(doc, "Etiqueta de fundação", () => doc.LoadFamily(file));
        }
        finally
        {
            // O arquivo fica preso enquanto a família está aberta.
            family.Close(false);
            folder.Delete(recursive: true);
        }
    }

    /// <summary>Etiquetas do pilar e da fundação, em volta dela, sem cobrir cota, eixo nem a vizinha.</summary>
    private static void Names(Document doc, View view, List<LocatedFoundation> foundations, List<RevitSheetArea> taken, List<string> warnings)
    {
        var columnTag = FormSheet.TagOf(doc, view, BuiltInCategory.OST_StructuralColumnTags, "Reação Pilar", foundations[0].Columns[0], warnings);
        ElementId? footingTag = TagTypes(doc, BuiltInCategory.OST_StructuralFoundationTags, OwnTag).Count == 0 ? null
            : FormSheet.TagOf(doc, view, BuiltInCategory.OST_StructuralFoundationTags, OwnTag, foundations[0].Element, [], markOnly: true);
        (double X, double Y) On(XYZ point) => (SheetArrange.Along(point, view.RightDirection, view), SheetArrange.Along(point, view.UpDirection, view));
        var (tags, pieces) = (new List<(IndependentTag Tag, RevitSheetArea Around, Element? Foundation)>(), new List<RevitSheetArea>());
        foreach (var foundation in foundations)
        {
            var points = Corners(foundation.Element).ConvertAll(On);
            var box = new RevitSheetArea(points.Min(p => p.X), points.Min(p => p.Y), points.Max(p => p.X) - points.Min(p => p.X), points.Max(p => p.Y) - points.Min(p => p.Y));
            pieces.Add(box);
            foreach (var column in foundation.Columns)
            {
                if (FormSheet.Mark(doc, view, column, columnTag, Middle(Corners(column)), TagOrientation.Horizontal, warnings) is { } tag)
                    tags.Add((tag, box, null));
            }

            if (footingTag is not null && FormSheet.Mark(doc, view, foundation.Element, footingTag, Middle(Corners(foundation.Element)), TagOrientation.Horizontal, warnings) is { } name)
                tags.Add((name, box, foundation.Element));
        }

        doc.Regenerate();
        // A etiqueta que não mostra a marca poria o tipo no lugar do nome.
        var nameless = tags.Where(t => t.Foundation is { } f && !t.Tag.TagText.Contains(f.get_Parameter(BuiltInParameter.ALL_MODEL_MARK)?.AsString() ?? "", StringComparison.Ordinal)).ToList();
        nameless.ForEach(t => doc.Delete(t.Tag.Id));
        tags.RemoveAll(nameless.Contains);
        if (footingTag is null || nameless.Count > 0)
            warnings.Add("Nenhuma etiqueta de fundação do projeto mostra a marca: na planta de locação sai o nome do pilar, e o da fundação fica na tabela.");
        using var collector = new FilteredElementCollector(doc, view.Id);
        var lines = collector.OfClass(typeof(Grid)).Cast<Grid>().SelectMany(g => g.GetCurvesInView(DatumExtentType.ViewSpecific, view)).OfType<Line>()
            .SelectMany(l => RevitFormLabels.Strip(On(l.GetEndPoint(0)), On(l.GetEndPoint(1)), 1)).Concat(taken).ToList();
        tags.RemoveAll(t => SheetArrange.Box(t.Tag, view) is null);
        var boxes = tags.ConvertAll(t => SheetArrange.Box(t.Tag, view)!.Value);
        foreach (var (tag, box, at) in tags.Zip(boxes, RevitFormLabels.Place([.. tags.Zip(boxes, (t, b) => RevitFormLabels.OfFooting(b.Width, b.Height, t.Around))], pieces, lines)))
            tag.Tag.TagHeadPosition += (view.RightDirection * Paper(at.X - box.X - box.Width / 2) + view.UpDirection * Paper(at.Y - box.Y - box.Height / 2)) * view.Scale;
    }

    /// <summary>De onde a tabela mede: o ponto base não sai no papel, então vale o cruzamento de eixos que passa nele.</summary>
    private static string Origin(Document doc, List<string> warnings)
    {
        var start = BasePoint.GetProjectBasePoint(doc).Position;
        using var collector = new FilteredElementCollector(doc);
        var through = collector.OfClass(typeof(Grid)).Cast<Grid>().Where(g => g.Curve is Line line && Math.Abs((start - line.Origin).DotProduct(XYZ.BasisZ.CrossProduct(line.Direction))) < ModelReader.ToFeet(0.001))
            .GroupBy(g => Math.Abs(((Line)g.Curve).Direction.X) > 0.7).Select(g => g.MinBy(a => a.Id.Value)!.Name).Order(StringComparer.Ordinal).ToList();
        if (through.Count == 2)
            return $"Centro, dos eixos {through[0]} e {through[1]}";
        warnings.Add("Locação: o ponto base do projeto, de onde a tabela mede X e Y, não está num cruzamento de eixos e não aparece no papel.");
        return "Centro, do ponto base";
    }

    /// <summary>Tabela do Revit com o pilar, o centro dele, os esforços de serviço e as medidas de cada fundação.</summary>
    private static ViewSchedule Table(Document doc, string origin, List<string> warnings, out double wide)
    {
        var table = ViewSchedule.CreateSchedule(doc, new ElementId(BuiltInCategory.OST_StructuralFoundation));
        table.Name = PlanName;
        var definition = table.Definition;
        definition.ClearFields();
        var available = definition.GetSchedulableFields();
        var (total, columns) = (0.0, 0);
        ScheduleField? Column(ElementId parameter, string heading, double width, ForgeTypeId? unit = null, double accuracy = 0.1)
        {
            if (available.FirstOrDefault(f => f.ParameterId == parameter) is not { } source)
            {
                warnings.Add($"Tabela de locação: o Revit não tem o campo {heading}.");
                return null;
            }

            var field = definition.AddField(source);
            (field.ColumnHeading, field.SheetColumnWidth, field.HorizontalAlignment) = (heading, Paper(width), ScheduleHorizontalAlignment.Center);
            if (unit is not null)
            {
                using var format = new FormatOptions(unit) { Accuracy = accuracy };
                field.SetFormatOptions(format);
            }

            (total, columns) = (total + width, columns + 1);
            return field;
        }

        var groups = new List<(int From, int To, string Caption)>();
        void Group(string caption, Action fill)
        {
            var from = columns;
            fill();
            if (columns > from)
                groups.Add((from, columns - 1, caption));
        }

        ScheduleField? name = null, side = null;
        Group("Pilar", () =>
        {
            name = Column(FormData.IdOf(doc, FoundationData.Column), "Nome", 12);
            Column(FormData.IdOf(doc, FoundationData.Section), "Seção (cm)", 16);
        });
        Group(origin, () =>
        {
            Column(FormData.IdOf(doc, FoundationData.X), "X (cm)", 17, UnitTypeId.Centimeters);
            Column(FormData.IdOf(doc, FoundationData.Y), "Y (cm)", 17, UnitTypeId.Centimeters);
        });
        Group("Esforços máximos em serviço, no topo da fundação", () =>
        {
            string[] headings = ["N máx. (tf)", "N mín. (tf)", "Mx + (tf·m)", "Mx − (tf·m)", "My + (tf·m)", "My − (tf·m)", "Fx + (tf)", "Fx − (tf)", "Fy + (tf)", "Fy − (tf)"];
            foreach (var (load, heading) in FoundationData.Loads.Zip(headings))
                Column(FormData.IdOf(doc, load.Id), heading, 13, load.Moment ? UnitTypeId.TonneForceMeters : UnitTypeId.TonnesForce, load.Moment ? 0.01 : 0.1);
        });
        Group("Fundação", () =>
        {
            Column(new(BuiltInParameter.ALL_MODEL_MARK), "Nome", 12);
            side = Column(FormData.IdOf(doc, FoundationData.SideX), "Lado X (cm)", 13, UnitTypeId.Centimeters);
            Column(FormData.IdOf(doc, FoundationData.SideY), "Lado Y (cm)", 13, UnitTypeId.Centimeters);
            Column(FormData.IdOf(doc, FoundationData.Edge), "h0 (cm)", 12, UnitTypeId.Centimeters);
            Column(FormData.IdOf(doc, FoundationData.Height), "h1 (cm)", 12, UnitTypeId.Centimeters);
            Column(FormData.IdOf(doc, FoundationData.Bottom), "Fundo (cm)", 14, UnitTypeId.Centimeters);
        });
        // As estacas são da mesma categoria e não têm lado.
        if (side is not null)
            definition.AddFilter(new ScheduleFilter(side.FieldId, ScheduleFilterType.GreaterThan, 0.0));
        definition.IsFilteredBySheet = true;
        if (name is not null)
            definition.AddSortGroupField(new ScheduleSortGroupField(name.FieldId));
        Letter(table);
        doc.Regenerate();
        foreach (var (from, to, caption) in groups.Where(g => g.To > g.From))
        {
            Try(warnings, $"Cabeçalho {caption}", () =>
            {
                if (table.CanGroupHeaders(0, from, 0, to))
                    table.GroupHeaders(0, from, 0, to, caption);
            });
        }

        wide = total;
        return table;
    }
}
