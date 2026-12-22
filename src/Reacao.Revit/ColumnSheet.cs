using System.Globalization;
using Autodesk.Revit.DB;
using Autodesk.Revit.DB.Structure;
using Reacao.Interop.Revit;

namespace Reacao.Revit;

/// <summary>
/// Folha nativa de um lance de pilar já armado (ADR 0180, 10.1f), no padrão do João: seção em 1:20 com os estribos e
/// grampos desdobrados ao lado, Vista H e Vista B em 1:25, a barra longitudinal por fora com os comprimentos, as faixas de
/// estribo cotadas e os níveis tracejados. Medidas em cm. As vistas, os vergalhões e as cotas são do modelo; os
/// desdobramentos, chamadas e níveis são linhas e textos da folha, em escala.
/// </summary>
public static class ColumnSheet
{
    private const int ElevationScale = 25;
    private const int SectionScale = 20;

    /// <summary>Largura de papel (mm) para um estribo desdobrado com as chamadas embaixo.</summary>
    private const double ShapeColumn = 44;

    /// <summary>Número gravado no pilar pelo Reação; nulo se o elemento não é pilar ou não veio dele.</summary>
    internal static int? NumberOf(Element element) =>
        element is FamilyInstance { StructuralType: StructuralType.Column } ? BarNumbers.Of(element) : null;

    /// <summary>Cria a folha do pilar de número <paramref name="bar"/>; abre as próprias transações e, se algo falhar, desfaz todas.</summary>
    /// <param name="titleBlock">Nome do tipo ou da família do carimbo; sem ele, o mais usado nas folhas do projeto.</param>
    /// <returns>A folha e o que ficou para conferir.</returns>
    public static (ViewSheet Sheet, IReadOnlyList<string> Warnings) Create(Document doc, int bar, string number, string titleBlock = "")
    {
        ArgumentNullException.ThrowIfNull(doc);
        var warnings = new List<string>();
        var column = ModelReader.Bars(doc).FirstOrDefault(b => BarNumbers.Of(b) == bar)
            ?? throw new InvalidOperationException($"O pilar {bar} não está no projeto.");
        var rebars = RebarWriter.Existing(doc, [bar]);
        if (rebars.Count == 0)
            throw new InvalidOperationException($"O pilar {bar} não tem armadura do Reação. Receba o pacote com armadura antes.");
        if (column.AssemblyInstanceId != ElementId.InvalidElementId)
            throw new InvalidOperationException($"O pilar {bar} já está numa montagem. Desfaça a montagem antes de criar a folha.");
        var block = TitleBlock(doc, titleBlock) ?? throw new InvalidOperationException("Não há carimbo carregado no projeto.");

        using var all = new TransactionGroup(doc, "Folha do pilar");
        all.Start();
        AssemblyInstance? assembly = null;
        Do(doc, "Montagem do pilar", () => assembly = AssemblyInstance.Create(doc, [column.Id, .. rebars], column.Category.Id));

        // As vistas só podem ser criadas depois de a montagem existir no modelo.
        ViewSheet? sheet = null;
        Do(doc, "Vistas do pilar", () =>
        {
            sheet = AssemblyViewUtils.CreateSheet(doc, assembly!.Id, block.Id);
            (sheet.SheetNumber, sheet.Name) = (number, $"Armação do pilar {bar}");
            // Sem regenerar, a folha nova ainda não tem contorno.
            doc.Regenerate();
            Draw(doc, sheet, assembly.Id, bar, column, rebars.Select(doc.GetElement).Cast<Rebar>().ToList(), warnings);
        });

        all.Assimilate();
        return (sheet!, warnings);
    }

    private static void Draw(Document doc, ViewSheet sheet, ElementId assembly, int bar, FamilyInstance column, List<Rebar> rebars, List<string> warnings)
    {
        var corners = Corners(column);
        var (bottom, top) = (corners.Min(p => p.Z), corners.Max(p => p.Z));
        var (sheetWidth, sheetHeight) = (Millimeters(sheet.Outline.Max.U - sheet.Outline.Min.U), Millimeters(sheet.Outline.Max.V - sheet.Outline.Min.V));
        var transverse = rebars.Where(IsTransverse).ToList();
        var longitudinal = rebars.Except(transverse).ToList();
        var rise = Math.Max(0, longitudinal.SelectMany(r => Axis(r)).Select(p => p.Z).DefaultIfEmpty(top).Max() - top);

        var tall = ScaleFor(top - bottom + rise, sheetHeight - 100, ElevationScale, 50, 75, 100);
        View Detail(AssemblyDetailViewOrientation from, string name, int scale, ViewDetailLevel level, IEnumerable<XYZ> crop)
        {
            var view = AssemblyViewUtils.CreateDetailSection(doc, assembly, from);
            (view.Name, view.Scale, view.DetailLevel) = ($"Pilar {bar} - {name}", scale, ViewDetailLevel.Fine);
            Paint(doc, view, column, level);
            foreach (var r in rebars)
                r.SetUnobscuredInView(view, true);
            Crop(view, crop);
            return view;
        }

        // Nas elevações o nível baixo desenha cada vergalhão como uma linha; na seção o fino mostra a bitola.
        var ends = longitudinal.SelectMany(r => Axis(r)).ToList();
        var sideH = Detail(AssemblyDetailViewOrientation.ElevationRight, "Vista H", tall, ViewDetailLevel.Coarse, [.. corners, .. ends]);
        var sideB = Detail(AssemblyDetailViewOrientation.ElevationFront, "Vista B", tall, ViewDetailLevel.Coarse, [.. corners, .. ends]);
        var size = Math.Max(Extent(corners, XYZ.BasisX), Extent(corners, XYZ.BasisY));
        var section = Detail(AssemblyDetailViewOrientation.HorizontalDetail, "Seção", ScaleFor(size, 120, SectionScale, 25, 50), ViewDetailLevel.Fine, corners);
        doc.Regenerate();

        var draw = new SheetDrawing(doc, sheet);
        const double Left = 40;
        double PaperOf(double feet, View view) => Millimeters(feet) / view.Scale;
        double Width(View view) => PaperOf(Extent(corners, view.RightDirection), view);
        var up = sheetHeight - 58 - PaperOf(rise, sideH);
        var down = up - PaperOf(top - bottom, sideH);
        var mark = column.get_Parameter(BuiltInParameter.ALL_MODEL_MARK)?.AsString() is { Length: > 0 } m ? m : $"P{bar}";
        draw.Text(mark, Left, sheetHeight - 25, HorizontalTextAlignment.Left, height: 5);

        // Seção, com as cotas em cima e à esquerda e as setas das vistas à direita e embaixo.
        var (wide, high) = (Width(section), PaperOf(Extent(corners, section.UpDirection), section));
        var (x, y) = (Left + 14 + wide / 2, up - 28 - high / 2);
        Place(doc, sheet, section, Middle(corners), x, y);
        draw.Title("SEÇÃO", section.Scale, x, up - 5);
        var faces = Faces(column);
        var style = DimensionStyle(doc);
        Dimension(doc, section, corners, faces, section.RightDirection, section.UpDirection, style, "largura", warnings);
        Dimension(doc, section, corners, faces, section.UpDirection, -section.RightDirection, style, "comprimento", warnings);
        var (right, under) = (x + wide / 2 + 5, y - high / 2 - 5);
        draw.Line(SheetDrawing.Outline, (right, y), (right + 2, y + 3), (right + 2, y - 3), (right, y));
        draw.Text("VISTA H", right + 3, y, HorizontalTextAlignment.Center, VerticalTextAlignment.Top, vertical: true);
        draw.Line(SheetDrawing.Outline, (x, under), (x - 3, under - 2), (x + 3, under - 2), (x, under));
        draw.Text("VISTA B", x, under - 3, HorizontalTextAlignment.Center);

        // Estribos e grampos desdobrados na escala da seção; as chamadas dos grampos ficam com as do primeiro estribo.
        var next = right + 12;
        var shapes = transverse.GroupBy(MarkOf).OrderBy(g => IsTie(g.First())).ThenBy(g => g.Key, StringComparer.Ordinal).ToList();
        var ties = shapes.Where(g => IsTie(g.First())).SelectMany(Calls).ToList();
        foreach (var shape in shapes)
        {
            var (first, tie) = (shape.First(), IsTie(shape.First()));
            var column1 = Math.Max(tie ? 24 : ShapeColumn, PaperOf(Extent(Axis(first), section.RightDirection), section) + 16);
            var center = next + column1 / 2;
            var (w, h) = Unfold(draw, section, first, center, y);
            if (tie)
            {
                draw.Text(shape.Key, center, y - h / 2 - 2, HorizontalTextAlignment.Center);
            }
            else
            {
                var phi = Diameter(doc, first);
                draw.Text(Centimeters(Extent(Axis(first), section.UpDirection) + phi), center + w / 2 + 1.5, y, HorizontalTextAlignment.Left, VerticalTextAlignment.Middle);
                draw.Text(Centimeters(Extent(Axis(first), section.RightDirection) + phi), center, y - h / 2 - 1, HorizontalTextAlignment.Center);
                draw.Text(string.Join("\r", Calls(shape).Concat(shape == shapes[0] ? ties : [])), center, y - h / 2 - 6, HorizontalTextAlignment.Center);
            }

            next += column1;
        }

        // Vista H, barras longitudinais por fora, Vista B.
        var levels = next + 6;
        var half = Width(sideH) / 2;
        var at = levels + 24 + half;
        Elevation(sideH, "VISTA H", at, half);
        next = at + half + 12;
        foreach (var group in longitudinal.GroupBy(MarkOf).OrderBy(g => g.Key, StringComparer.Ordinal))
        {
            var axis = Axis(group.First());
            var (from, to) = (axis.Min(p => p.Z), axis.Max(p => p.Z));
            double Y(double z) => down + PaperOf(z - bottom, sideH);
            draw.Line(SheetDrawing.Outline, (next, Y(from)), (next, Y(to)));
            // A espera é o que sobra do comprimento da chamada, para as duas medidas somarem o C.
            var total = group.First().get_Parameter(BuiltInParameter.REBAR_ELEM_LENGTH)?.AsDouble() ?? to - from;
            var inside = Math.Min(to, top) - from;
            foreach (var (a, b, text) in new[] { (from, from + inside, $"{WholeCentimeters(inside)}"), (top, to, $"{WholeCentimeters(total) - WholeCentimeters(inside)}") })
            {
                if (Millimeters(b - a) > 1)
                    draw.Text(text, next - 1, Y((a + b) / 2), HorizontalTextAlignment.Center, VerticalTextAlignment.Bottom, vertical: true);
            }

            draw.Text($"{group.Sum(r => r.NumberOfBarPositions)} {group.Key} {Bar(group.First())}", next + 1, Y((from + Math.Min(to, top)) / 2),
                HorizontalTextAlignment.Center, VerticalTextAlignment.Top, vertical: true);
            next += 14;
        }

        half = Width(sideB) / 2;
        at = next + half;
        Elevation(sideB, "VISTA B", at, half);
        Zones(doc, sideB, corners, transverse.Where(r => !IsTie(r)).ToList(), style, warnings);

        var end = at + half + 24;
        using (var collector = new FilteredElementCollector(doc))
        {
            var floors = collector.OfClass(typeof(Level)).Cast<Level>().ToList();
            foreach (var (z, line) in new[] { (top, up), (bottom, down) })
            {
                draw.Line(SheetDrawing.Level, (Left - 4, line), (end, line));
                if (floors.FirstOrDefault(f => Millimeters(Math.Abs(f.ProjectElevation - z)) < 10) is { } floor)
                    draw.Text(floor.Name, Left - 3, line + 1, HorizontalTextAlignment.Left, VerticalTextAlignment.Bottom);
                draw.Line(SheetDrawing.Outline, (levels, line), (levels - 1.2, line + 2.5), (levels + 1.2, line + 2.5), (levels, line));
                draw.Line(SheetDrawing.Outline, (levels, line + 2.5), (levels, line + 5), (levels + 14, line + 5));
                draw.Text(Centimeters(z), levels + 2, line + 5.5, HorizontalTextAlignment.Left, VerticalTextAlignment.Bottom);
            }
        }

        if (end > sheetWidth - 10)
            warnings.Add("O desenho passa da largura da folha: use um carimbo maior.");
        warnings.Add("Os desdobramentos, as chamadas e os níveis são linhas e textos da folha: se mudar um vergalhão à mão, corrija-os ou refaça a folha.");

        void Elevation(View view, string name, double center, double halfWidth)
        {
            var middle = Middle(corners);
            Place(doc, sheet, view, new XYZ(middle.X, middle.Y, bottom), center, down);
            draw.Title(name, view.Scale, center, sheetHeight - 25);
            if (Millimeters(rise) < 1)
                return;

            // O pilar continua acima do nível, com a linha de ruptura.
            var cut = up + PaperOf(rise, view) + 4;
            var (l, r) = (center - halfWidth, center + halfWidth);
            draw.Line(SheetDrawing.Outline, (l, up), (l, cut));
            draw.Line(SheetDrawing.Outline, (r, up), (r, cut));
            draw.Line(SheetDrawing.Outline, (l - 3, cut), (center - 1.6, cut), (center - 0.8, cut + 3), (center + 0.8, cut - 3), (center + 1.6, cut), (r + 3, cut));
        }

        // Uma linha por faixa, como "20 N2 ø5.0 C=127"; conjuntos na mesma faixa viram "2x20".
        IEnumerable<string> Calls(IGrouping<string, Rebar> sets) => sets.GroupBy(Range).OrderBy(z => z.Key.From).Select(z => $"{Quantity(z.ToList())} {sets.Key} {Bar(z.First())}");

        string Bar(Rebar r) => $"ø{(Millimeters(Diameter(doc, r))).ToString("0.0", CultureInfo.InvariantCulture)}"
            + (r.get_Parameter(BuiltInParameter.REBAR_ELEM_LENGTH) is { } l ? $" C={Centimeters(l.AsDouble())}" : "");
    }

    /// <summary>Concreto cinza e armadura azul, sem as marcas de corte das outras vistas.</summary>
    private static void Paint(Document doc, View view, FamilyInstance column, ViewDetailLevel rebar)
    {
        using var collector = new FilteredElementCollector(doc);
        var solid = collector.OfClass(typeof(FillPatternElement)).Cast<FillPatternElement>().FirstOrDefault(f => f.GetFillPattern().IsSolidFill)?.Id ?? ElementId.InvalidElementId;
        using Color gray = new(192, 192, 192), black = new(0, 0, 0), blue = new(0, 0, 255);
        using var concrete = new OverrideGraphicSettings();
        concrete.SetSurfaceForegroundPatternId(solid).SetSurfaceForegroundPatternColor(gray).SetCutForegroundPatternId(solid).SetCutForegroundPatternColor(gray)
            .SetProjectionLineColor(black).SetCutLineColor(black).SetProjectionLineWeight(1).SetCutLineWeight(1);
        view.SetElementOverrides(column.Id, concrete);
        using var steel = new OverrideGraphicSettings();
        steel.SetProjectionLineColor(blue).SetCutLineColor(blue).SetProjectionLineWeight(1).SetCutLineWeight(1).SetDetailLevel(rebar);
        view.SetCategoryOverrides(new ElementId(BuiltInCategory.OST_Rebar), steel);
        var marks = new ElementId(BuiltInCategory.OST_Sections);
        if (view.CanCategoryBeHidden(marks))
            view.SetCategoryHidden(marks, true);
    }

    /// <summary>Desenha o eixo do estribo ou grampo, com os ganchos, em volta do ponto da folha; devolve o tamanho sem os ganchos (mm).</summary>
    private static (double Width, double Height) Unfold(SheetDrawing draw, View section, Rebar rebar, double x, double y)
    {
        (double X, double Y) Flat(XYZ p) => (Millimeters(p.DotProduct(section.RightDirection)) / section.Scale, Millimeters(p.DotProduct(section.UpDirection)) / section.Scale);
        var body = Axis(rebar).ConvertAll(Flat);
        var (minX, maxX, minY, maxY) = (body.Min(p => p.X), body.Max(p => p.X), body.Min(p => p.Y), body.Max(p => p.Y));
        var (dx, dy) = (x - (minX + maxX) / 2, y - (minY + maxY) / 2);
        // Sem o raio das dobras, que no papel fica menor que a menor linha do Revit.
        foreach (var curve in rebar.GetTransformedCenterlineCurves(false, false, true, MultiplanarOption.IncludeOnlyPlanarCurves, 0))
            draw.Line(SheetDrawing.Steel, curve.Tessellate().Select(Flat).Select(p => (p.X + dx, p.Y + dy)).ToArray());
        return (maxX - minX, maxY - minY);
    }

    /// <summary>
    /// Cota corrida das faixas de estribo à direita da vista, da base ao topo, com a armadura de cada uma embaixo do valor.
    /// Entre duas faixas o limite fica a meio caminho dos estribos vizinhos.
    /// </summary>
    private static void Zones(Document doc, View view, List<XYZ> corners, List<Rebar> stirrups, DimensionType style, List<string> warnings)
    {
        var zones = stirrups.GroupBy(Range).OrderBy(z => z.Key.From).ToList();
        if (zones.Count == 0)
            return;
        var limits = zones.Zip(zones.Skip(1), (a, b) => (a.Key.To + b.Key.From) / 2).Prepend(corners.Min(p => p.Z)).Append(corners.Max(p => p.Z)).ToList();
        try
        {
            var middle = InPlane(view, Middle(corners));
            var side = view.RightDirection * (Extent(corners, view.RightDirection) / 2);
            var references = new ReferenceArray();
            foreach (var z in limits)
            {
                var at = new XYZ(middle.X, middle.Y, z);
                using var line = Line.CreateBound(at - side, at + side);
                var limit = doc.Create.NewDetailCurve(view, line);
                if (limit.GetLineStyleIds().FirstOrDefault(i => (doc.GetElement(i) as GraphicsStyle)?.GraphicsStyleCategory?.BuiltInCategory == BuiltInCategory.OST_InvisibleLines) is { } hidden)
                    limit.LineStyle = doc.GetElement(hidden);
                references.Append(limit.GeometryCurve.Reference);
            }

            doc.Regenerate();
            var origin = middle + side + view.RightDirection * (Paper(10) * view.Scale);
            using var along = Line.CreateBound(origin, origin + XYZ.BasisZ);
            var dimension = doc.Create.NewDimension(view, along, references, style);
            var texts = zones.ConvertAll(z => string.Join(" + ", z.GroupBy(MarkOf).Select(g => $"{Quantity(g.ToList())} {g.Key}"
                + (g.First().NumberOfBarPositions > 1 ? $" c/{(Millimeters(g.First().MaxSpacing) / 10).ToString("0.#", CultureInfo.InvariantCulture)}" : ""))));
            if (zones.Count == 1)
                dimension.Below = texts[0];
            else
                foreach (var (segment, text) in dimension.Segments.Cast<DimensionSegment>().OrderBy(s => s.Origin.Z).Zip(texts))
                    segment.Below = text;
        }
        catch (Exception e) when (e is InvalidOperationException or Autodesk.Revit.Exceptions.ApplicationException)
        {
            warnings.Add($"Cota das faixas de estribo: {e.Message}.");
        }
    }

    /// <summary>Cota entre as duas faces mais afastadas na direção, a 7 mm do pilar no papel, do lado pedido.</summary>
    private static void Dimension(Document doc, View view, List<XYZ> corners, List<(XYZ Normal, XYZ Origin, Reference Reference)> faces, XYZ along, XYZ side,
        DimensionType style, string name, List<string> warnings)
    {
        var across = faces.Where(f => Math.Abs(f.Normal.DotProduct(along)) > 0.9999).OrderBy(f => f.Origin.DotProduct(along)).ToList();
        var origin = InPlane(view, Middle(corners)) + side * (Extent(corners, side) / 2 + Paper(7) * view.Scale);
        try
        {
            if (across.Count < 2)
                throw new InvalidOperationException("o pilar não tem as duas faces planas nessa direção");
            var references = new ReferenceArray();
            references.Append(across[0].Reference);
            references.Append(across[^1].Reference);
            using var line = Line.CreateBound(origin - along, origin + along);
            doc.Create.NewDimension(view, line, references, style);
        }
        catch (Exception e) when (e is InvalidOperationException or Autodesk.Revit.Exceptions.ApplicationException)
        {
            warnings.Add($"Cota de {name} em {view.Name}: {e.Message}.");
        }
    }

    /// <summary>Estilo de cota em cm e cinza, copiado do padrão do projeto na primeira vez.</summary>
    private static DimensionType DimensionStyle(Document doc)
    {
        const string Name = "Reação cm";
        using var collector = new FilteredElementCollector(doc);
        var types = collector.OfClass(typeof(DimensionType)).Cast<DimensionType>().Where(t => t.StyleType == DimensionStyleType.Linear).ToList();
        if (types.FirstOrDefault(t => t.Name == Name) is { } ready)
            return ready;
        var source = doc.GetElement(doc.GetDefaultElementTypeId(ElementTypeGroup.LinearDimensionType)) as DimensionType ?? types.First(t => t.FamilyName.Length > 0);
        var style = (DimensionType)source.Duplicate(Name);
        using var centimeters = new FormatOptions(UnitTypeId.Centimeters) { Accuracy = 0.1, SuppressTrailingZeros = true };
        style.SetUnitsFormatOptions(centimeters);
        style.get_Parameter(BuiltInParameter.LINE_COLOR)?.Set(0x808080);
        style.get_Parameter(BuiltInParameter.TEXT_SIZE)?.Set(Paper(2.5));
        return style;
    }

    /// <summary>A maior escala da lista em que a medida cabe no espaço do papel.</summary>
    private static int ScaleFor(double feet, double millimeters, params int[] scales) => scales.FirstOrDefault(s => feet / s <= Paper(millimeters), scales[^1]);

    /// <summary>Recorta a vista em volta dos pontos; as cotas ficam fora do recorte, visíveis.</summary>
    private static void Crop(View view, IEnumerable<XYZ> points)
    {
        var crop = view.CropBox;
        using var toView = crop.Transform.Inverse;
        var inside = points.Select(toView.OfPoint).ToList();
        var margin = Paper(1) * view.Scale;
        crop.Min = new XYZ(inside.Min(c => c.X) - margin, inside.Min(c => c.Y) - margin, crop.Min.Z);
        crop.Max = new XYZ(inside.Max(c => c.X) + margin, inside.Max(c => c.Y) + margin, crop.Max.Z);
        view.CropBox = crop;
        (view.CropBoxActive, view.CropBoxVisible) = (true, false);
        view.get_Parameter(BuiltInParameter.VIEWER_ANNOTATION_CROP_ACTIVE)?.Set(0);
    }

    /// <summary>Põe a vista na folha, sem título, com o ponto do modelo no ponto do papel (mm).</summary>
    private static void Place(Document doc, ViewSheet sheet, View view, XYZ model, double x, double y)
    {
        var target = new XYZ(sheet.Outline.Min.U + Paper(x), sheet.Outline.Min.V + Paper(y), 0);
        var viewport = Viewport.Create(doc, sheet.Id, view.Id, target);
        ElementType? Untitled(IEnumerable<ElementId> ids) => ids.Select(doc.GetElement).OfType<ElementType>().FirstOrDefault(t => t.get_Parameter(BuiltInParameter.VIEWPORT_ATTR_SHOW_LABEL)?.AsInteger() == 0);
        if (Untitled(viewport.GetValidTypes()) is not { } type)
        {
            type = ((ElementType)doc.GetElement(viewport.GetTypeId())).Duplicate("Reação sem título");
            type.get_Parameter(BuiltInParameter.VIEWPORT_ATTR_SHOW_LABEL)?.Set(0);
        }

        viewport.ChangeTypeId(type.Id);
        doc.Regenerate();
        var now = viewport.GetProjectionToSheetTransform().OfPoint(view.GetModelToProjectionTransforms()[0].GetModelToProjectionTransform().OfPoint(model));
        viewport.SetBoxCenter(viewport.GetBoxCenter() + new XYZ(target.X - now.X, target.Y - now.Y, 0));
    }

    /// <summary>Sólidos do pilar; <paramref name="options"/> precisa continuar vivo enquanto as faces e arestas são lidas.</summary>
    private static List<(Solid Solid, Transform At)> Solids(FamilyInstance column, Options options)
    {
        IEnumerable<(Solid, Transform)> In(GeometryElement geometry, Transform at) => geometry.SelectMany(g => g switch
        {
            GeometryInstance i => In(i.GetSymbolGeometry(), at.Multiply(i.Transform)),
            Solid s => [(s, at)],
            _ => [],
        });
        return In(column.get_Geometry(options), Transform.Identity).ToList();
    }

    /// <summary>
    /// Faces planas do pilar no modelo, com a referência da família, que é a que a cota aceita. As famílias de pilar do
    /// projeto não têm planos de referência esquerda, direita, base e topo.
    /// </summary>
    private static List<(XYZ Normal, XYZ Origin, Reference Reference)> Faces(FamilyInstance column)
    {
        using var options = new Options { ComputeReferences = true, DetailLevel = ViewDetailLevel.Fine };
        return Solids(column, options).SelectMany(s => s.Solid.Faces.OfType<PlanarFace>().Where(f => f.Reference is not null)
            .Select(f => (s.At.OfVector(f.FaceNormal).Normalize(), s.At.OfPoint(f.Origin), f.Reference))).ToList();
    }

    /// <summary>Pontos das arestas do pilar no modelo.</summary>
    private static List<XYZ> Corners(FamilyInstance column)
    {
        using var options = new Options { DetailLevel = ViewDetailLevel.Fine };
        return Solids(column, options).SelectMany(s => s.Solid.Edges.Cast<Edge>().SelectMany(e => e.Tessellate()).Select(s.At.OfPoint)).ToList();
    }

    private static XYZ Middle(List<XYZ> points) => (new XYZ(points.Min(p => p.X), points.Min(p => p.Y), points.Min(p => p.Z))
        + new XYZ(points.Max(p => p.X), points.Max(p => p.Y), points.Max(p => p.Z))) / 2;

    private static double Extent(List<XYZ> points, XYZ along) => points.Max(p => p.DotProduct(along)) - points.Min(p => p.DotProduct(along));

    private static XYZ InPlane(View view, XYZ point) => point - view.ViewDirection * (point - view.Origin).DotProduct(view.ViewDirection);

    /// <summary>Vértices do eixo de uma barra do conjunto, sem os ganchos e o raio das dobras.</summary>
    private static List<XYZ> Axis(Rebar rebar, int index = 0) =>
        rebar.GetTransformedCenterlineCurves(false, true, true, MultiplanarOption.IncludeOnlyPlanarCurves, index).SelectMany(c => c.Tessellate()).ToList();

    private static bool IsTransverse(Rebar rebar) => rebar.Document.GetElement(rebar.GetShapeId()) is RebarShape { RebarStyle: RebarStyle.StirrupTie };

    /// <summary>Grampo: um trecho reto só, fora os ganchos.</summary>
    private static bool IsTie(Rebar rebar) => rebar.GetTransformedCenterlineCurves(false, true, true, MultiplanarOption.IncludeOnlyPlanarCurves, 0).Count == 1;

    private static string MarkOf(Rebar rebar) => rebar.get_Parameter(BuiltInParameter.REBAR_ELEM_SCHEDULE_MARK)?.AsString() ?? "";

    /// <summary>Alturas do primeiro e do último estribo do conjunto, em pés; arredondadas para comparar conjuntos.</summary>
    private static (double From, double To) Range(Rebar rebar)
    {
        var (a, b) = (Axis(rebar)[0].Z, Axis(rebar, rebar.NumberOfBarPositions - 1)[0].Z);
        return (Math.Round(Math.Min(a, b), 3), Math.Round(Math.Max(a, b), 3));
    }

    /// <summary>"20" ou, com mais de um conjunto igual na mesma faixa, "2x20".</summary>
    private static string Quantity(List<Rebar> sets)
    {
        var counts = sets.Select(r => r.NumberOfBarPositions).Distinct().ToList();
        return sets.Count > 1 && counts.Count == 1 ? $"{sets.Count}x{counts[0]}" : $"{sets.Sum(r => r.NumberOfBarPositions)}";
    }

    private static double Diameter(Document doc, Rebar rebar) => ((RebarBarType)doc.GetElement(rebar.GetTypeId())).BarNominalDiameter;

    /// <summary>Pés em centímetros inteiros, como na lista de ferros.</summary>
    private static int WholeCentimeters(double feet) => (int)Math.Round(Math.Round(Millimeters(feet), 3) / 10, MidpointRounding.AwayFromZero);

    private static string Centimeters(double feet) => WholeCentimeters(feet).ToString(CultureInfo.InvariantCulture);

    private static FamilySymbol? TitleBlock(Document doc, string name)
    {
        using var collector = new FilteredElementCollector(doc);
        var blocks = collector.OfCategory(BuiltInCategory.OST_TitleBlocks).OfClass(typeof(FamilySymbol)).Cast<FamilySymbol>().ToList();
        if (name.Length == 0)
        {
            using var used = new FilteredElementCollector(doc);
            var most = used.OfCategory(BuiltInCategory.OST_TitleBlocks).OfClass(typeof(FamilyInstance)).GroupBy(t => t.GetTypeId()).MaxBy(g => g.Count())?.Key;
            return blocks.FirstOrDefault(b => b.Id == most) ?? blocks.FirstOrDefault();
        }

        return blocks.FirstOrDefault(b => string.Equals(b.Name, name, StringComparison.OrdinalIgnoreCase))
            ?? blocks.FirstOrDefault(b => string.Equals(b.FamilyName, name, StringComparison.OrdinalIgnoreCase))
            ?? throw new InvalidOperationException($"O carimbo {name} não está no projeto. Há: {string.Join(", ", blocks.Select(b => $"{b.FamilyName}: {b.Name}"))}.");
    }

    private static void Do(Document doc, string name, Action action)
    {
        using var transaction = new Transaction(doc, name);
        transaction.Start();
        action();
        if (transaction.Commit() != TransactionStatus.Committed)
            throw new InvalidOperationException($"{name}: o Revit não aceitou e desfez tudo.");
    }

    private static double Millimeters(double feet) => ModelReader.ToMeters(feet) * 1000;

    /// <summary>Milímetros no papel para pés.</summary>
    internal static double Paper(double millimeters) => ModelReader.ToFeet(millimeters / 1000);
}
