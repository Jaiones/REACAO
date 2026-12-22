using System.IO;
using Autodesk.Revit.DB;
using Autodesk.Revit.DB.Structure;
using Reacao.Interop.Revit;

namespace Reacao.Revit;

/// <summary>
/// Folha de um lance de pilar já armado (ADR 0180, 10.1f), toda com elementos do Revit ligados ao modelo, para acompanhar
/// a armadura sem o add-in: vistas da montagem (seção em 1:20, Vista H e Vista B em 1:25), detalhe de dobra e etiqueta de
/// cada posição, anotação das faixas de estribo, cotas e cotas de nível. Nada é linha ou texto solto (regra do João).
/// </summary>
public static class ColumnSheet
{
    private const int ElevationScale = 25;
    private const int SectionScale = 20;

    /// <summary>Largura de papel (mm) para o detalhe de dobra de um estribo com a etiqueta embaixo.</summary>
    private const double ShapeColumn = 44;

    /// <summary>Família de etiqueta com quantidade, marca, bitola e comprimento; sem ela, vale a padrão do projeto.</summary>
    private const string TagFamily = "Reação Vergalhão";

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
        var tableAt = XYZ.Zero;
        Do(doc, "Vistas do pilar", () =>
        {
            sheet = AssemblyViewUtils.CreateSheet(doc, assembly!.Id, block.Id);
            (sheet.SheetNumber, sheet.Name) = (number, $"Armação do pilar {bar}");
            // Sem regenerar, a folha nova ainda não tem contorno.
            doc.Regenerate();
            tableAt = Draw(doc, sheet, assembly.Id, bar, column, rebars.Select(doc.GetElement).Cast<Rebar>().ToList(), warnings);
        });

        // Criada e posta na folha na mesma transação, a tabela não acompanhava a mudança de quantidade até ser aberta uma vez.
        ViewSchedule? table = null;
        Do(doc, "Tabela de ferros", () => table = Table(doc, assembly!.Id, bar, warnings));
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
    private static XYZ Draw(Document doc, ViewSheet sheet, ElementId assembly, int bar, FamilyInstance column, List<Rebar> rebars, List<string> warnings)
    {
        var corners = Corners(column);
        var (bottom, top) = (corners.Min(p => p.Z), corners.Max(p => p.Z));
        var (sheetWidth, sheetHeight) = (Millimeters(sheet.Outline.Max.U - sheet.Outline.Min.U), Millimeters(sheet.Outline.Max.V - sheet.Outline.Min.V));
        var transverse = rebars.Where(IsTransverse).ToList();
        var longitudinal = rebars.Except(transverse).ToList();
        var ends = longitudinal.SelectMany(r => Axis(r)).ToList();
        var rise = Math.Max(0, ends.Select(p => p.Z).DefaultIfEmpty(top).Max() - top);

        var tall = ScaleFor(top - bottom + rise, sheetHeight - 100, ElevationScale, 50, 75, 100);
        View Detail(AssemblyDetailViewOrientation from, string name, int scale, ViewDetailLevel level, IEnumerable<XYZ> crop, double margin = 1)
        {
            var view = AssemblyViewUtils.CreateDetailSection(doc, assembly, from);
            (view.Name, view.Scale, view.DetailLevel) = ($"Pilar {bar} - {name}", scale, ViewDetailLevel.Fine);
            view.get_Parameter(BuiltInParameter.VIEW_DESCRIPTION)?.Set(name.ToUpperInvariant());
            if (from != AssemblyDetailViewOrientation.HorizontalDetail)
                Approach(doc, view, corners, from == AssemblyDetailViewOrientation.ElevationFront ? 24 : 18, warnings);
            Paint(doc, view, column, level);
            foreach (var r in rebars)
                r.SetUnobscuredInView(view, true);
            Crop(view, crop, margin);
            return view;
        }

        // Nas elevações o nível baixo desenha cada vergalhão como uma linha; na seção o fino mostra a bitola.
        var sideH = Detail(AssemblyDetailViewOrientation.ElevationRight, "Vista H", tall, ViewDetailLevel.Coarse, [.. corners, .. ends]);
        var sideB = Detail(AssemblyDetailViewOrientation.ElevationFront, "Vista B", tall, ViewDetailLevel.Coarse, [.. corners, .. ends]);
        // Só há elementos da montagem na vista: a folga do recorte serve às marcas das Vistas H e B.
        const double SectionMargin = 26;
        var size = Math.Max(Extent(corners, XYZ.BasisX), Extent(corners, XYZ.BasisY));
        var section = Detail(AssemblyDetailViewOrientation.HorizontalDetail, "Seção", ScaleFor(size, 120, SectionScale, 25, 50), ViewDetailLevel.Fine, corners, SectionMargin);
        foreach (var view in new[] { sideH, sideB })
        {
            // Só a seção mostra onde ficam as Vistas H e B.
            var marks = new ElementId(BuiltInCategory.OST_Sections);
            if (view.CanCategoryBeHidden(marks))
                view.SetCategoryHidden(marks, true);
        }

        doc.Regenerate();

        const double Left = 55;
        double PaperOf(double feet, View view) => Millimeters(feet) / view.Scale;
        double Width(View view) => PaperOf(Extent(corners, view.RightDirection), view);
        var up = sheetHeight - 45 - PaperOf(rise, sideH);
        var down = up - PaperOf(top - bottom, sideH);
        var faces = Faces(column);
        var style = DimensionStyle(doc, "Reação cm", 0.1);
        var details = DetailType(doc, warnings);
        var tag = TagType(doc, "chamada", warnings);

        // Seção com as cotas em cima e à esquerda; à direita, o detalhe de dobra de cada estribo e grampo.
        var (wide, high) = (Width(section), PaperOf(Extent(corners, section.UpDirection), section));
        var x = Left + 14 + wide / 2;
        Place(doc, sheet, section, Middle(corners), x, up - 30 - high / 2, "A", wide / 2, high / 2 + SectionMargin + 13);
        Dimension(doc, section, corners, faces, section.RightDirection, section.UpDirection, 7, style, "largura", warnings);
        Dimension(doc, section, corners, faces, section.UpDirection, -section.RightDirection, 7, style, "comprimento", warnings);
        var next = x + wide / 2 + SectionMargin + 2;
        foreach (var shape in transverse.GroupBy(MarkOf).OrderBy(g => IsTie(g.First())).ThenBy(g => g.Key, StringComparer.Ordinal))
        {
            var axis = Axis(shape.First());
            var width1 = Math.Max(ShapeColumn, PaperOf(Extent(axis, section.RightDirection), section) + 16);
            var at = InPlane(section, Middle(corners)) + section.RightDirection * (Paper(next + width1 / 2 - x) * section.Scale);
            Bend(doc, section, shape.First(), details, at, warnings);
            var under = at - section.UpDirection * (Extent(axis, section.UpDirection) / 2 + Paper(13) * section.Scale);
            Tag(doc, section, shape.First(), tag, under, TagOrientation.Horizontal, warnings);
            next += width1;
        }

        // Vista H com os níveis à esquerda e as barras longitudinais à direita; Vista B com as faixas de estribo.
        var half = Width(sideH) / 2;
        var center = next + 30 + half;
        var foot = Middle(corners) is var m ? new XYZ(m.X, m.Y, bottom) : XYZ.Zero;
        var placeH = Place(doc, sheet, sideH, foot, center, down, "H", half + 3, 16);
        Elevations(doc, sideH, corners, faces, warnings);
        next = half + 14;
        foreach (var group in longitudinal.GroupBy(MarkOf).OrderBy(g => g.Key, StringComparer.Ordinal))
        {
            var axis = Axis(group.First());
            var at = InPlane(sideH, Middle(corners)) + sideH.RightDirection * (Paper(next) * sideH.Scale);
            at = new XYZ(at.X, at.Y, (axis.Min(p => p.Z) + axis.Max(p => p.Z)) / 2);
            Bend(doc, sideH, group.First(), details, at, warnings);
            Tag(doc, sideH, group.First(), tag, at + sideH.RightDirection * (Paper(5) * sideH.Scale), TagOrientation.Vertical, warnings);
            next += 16;
        }

        half = Width(sideB) / 2;
        center += next + half;
        var placeB = Place(doc, sheet, sideB, foot, center, down, "B", half + 3, 16);
        Zones(doc, sideB, corners, transverse.Where(r => !IsTie(r)).ToList(), style, warnings);
        Dimension(doc, sideB, corners, faces, XYZ.BasisZ, sideB.RightDirection, 24, style, "altura", warnings);
        // Na vista de montagem só há a montagem: sem recorte ela cresce sozinha com o pilar, e a cota de altura não some.
        (sideH.CropBoxActive, sideB.CropBoxActive) = (false, false);
        doc.Regenerate();
        placeH();
        placeB();
        if (center + half + 30 > sheetWidth - 10)
            warnings.Add("O desenho passa da largura da folha: use um carimbo maior.");
        return new XYZ(sheet.Outline.Min.U + Paper(Left), sheet.Outline.Min.V + Paper(up - high - 80), 0);
    }

    /// <summary>Detalhe de dobra nativo da barra, em escala, centrado no ponto.</summary>
    private static void Bend(Document doc, View view, Rebar rebar, RebarBendingDetailType type, XYZ at, List<string> warnings) =>
        Try(warnings, $"Detalhe de dobra de {MarkOf(rebar)}", () => RebarBendingDetail.Create(doc, view.Id, rebar.Id, 0, type, at, 0));

    /// <summary>Etiqueta da posição, sem linha de chamada, numa barra só: em várias o Revit não soma e mostra "varia" por décimos de milímetro. O total está na tabela.</summary>
    private static void Tag(Document doc, View view, Rebar rebar, ElementId type, XYZ at, TagOrientation orientation, List<string> warnings) =>
        Try(warnings, $"Etiqueta de {MarkOf(rebar)}", () =>
        {
            // Desde o Revit 2023 a etiqueta marca o subelemento, não o conjunto.
            var tag = IndependentTag.Create(doc, type, view.Id, rebar.GetSubelements()[0].GetReference(), false, orientation, at);
            tag.TagHeadPosition = at;
        });

    /// <summary>Tabela de ferros nativa da montagem: uma linha por posição e bitola, com o total de barras somado pelo Revit.</summary>
    private static ViewSchedule? Table(Document doc, ElementId assembly, int bar, List<string> warnings)
    {
        ViewSchedule? table = null;
        Try(warnings, "Tabela de ferros", () =>
        {
            table = AssemblyViewUtils.CreateSingleCategorySchedule(doc, assembly, new ElementId(BuiltInCategory.OST_Rebar));
            table.Name = $"Pilar {bar} - Ferros";
            var definition = table.Definition;
            definition.ClearFields();
            var available = definition.GetSchedulableFields();
            ScheduleField? Column(BuiltInParameter parameter, string heading, double millimeters, ForgeTypeId? unit = null, double accuracy = 1, bool total = false)
            {
                if (available.FirstOrDefault(f => f.ParameterId == new ElementId(parameter)) is not { } source)
                {
                    warnings.Add($"Tabela de ferros: o Revit não tem o campo {heading}.");
                    return null;
                }

                var field = definition.AddField(source);
                (field.ColumnHeading, field.SheetColumnWidth, field.HorizontalAlignment) = (heading, Paper(millimeters), ScheduleHorizontalAlignment.Center);
                if (total && field.CanTotal())
                    field.DisplayType = ScheduleFieldDisplayType.Totals;
                if (unit is not null)
                {
                    using var format = new FormatOptions(unit) { Accuracy = accuracy };
                    field.SetFormatOptions(format);
                }

                return field;
            }

            var mark = Column(BuiltInParameter.REBAR_ELEM_SCHEDULE_MARK, "N", 14);
            var type = Column(BuiltInParameter.ELEM_TYPE_PARAM, "Bitola e aço", 28);
            Column(BuiltInParameter.REBAR_ELEM_QUANTITY_OF_BARS, "Quant.", 16, total: true);
            Column(BuiltInParameter.REBAR_ELEM_LENGTH, "Comp. (cm)", 22, UnitTypeId.Centimeters);
            Column(BuiltInParameter.REBAR_ELEM_TOTAL_LENGTH, "Total (m)", 20, UnitTypeId.Meters, 0.01, total: true);
            foreach (var field in new[] { mark, type }.OfType<ScheduleField>())
                definition.AddSortGroupField(new ScheduleSortGroupField(field.FieldId));
            definition.IsItemized = false;
        });
        return table;
    }

    /// <summary>Cota de nível nativa na base e no topo do concreto, à esquerda da vista.</summary>
    private static void Elevations(Document doc, View view, List<XYZ> corners, List<(XYZ Normal, XYZ Origin, Reference Reference)> faces, List<string> warnings)
    {
        var flat = faces.Where(f => Math.Abs(f.Normal.Z) > 0.9999).OrderBy(f => f.Origin.Z).ToList();
        if (flat.Count < 2)
            return;
        // O ponto tem de cair na própria face, não no plano da vista, que passa fora do pilar.
        var edge = Middle(corners) - view.RightDirection * (Extent(corners, view.RightDirection) / 2 - Paper(0.5) * view.Scale);
        foreach (var face in new[] { flat[0], flat[^1] })
        {
            var origin = new XYZ(edge.X, edge.Y, face.Origin.Z);
            // O Revit escreve do fim da chamada para o pilar: 18 mm deixam o texto fora dele.
            var end = origin - view.RightDirection * (Paper(18) * view.Scale);
            Try(warnings, "Cota de nível", () =>
            {
                var spot = doc.Create.NewSpotElevation(view, face.Reference, origin, end, end, origin, true);
                spot.ChangeTypeId(LevelStyle(doc, spot.GetTypeId()));
            });
        }
    }

    /// <summary>Cota de nível em metros com dois decimais, copiada da padrão do projeto na primeira vez.</summary>
    private static ElementId LevelStyle(Document doc, ElementId source)
    {
        const string Name = "Reação nível m";
        using var collector = new FilteredElementCollector(doc);
        if (collector.OfClass(typeof(SpotDimensionType)).FirstOrDefault(t => t.Name == Name) is { } ready)
            return ready.Id;
        var style = (SpotDimensionType)((SpotDimensionType)doc.GetElement(source)).Duplicate(Name);
        using var meters = new FormatOptions(UnitTypeId.Meters) { Accuracy = 0.01 };
        style.SetUnitsFormatOptions(meters);
        return style.Id;
    }

    /// <summary>O Revit cria a vista a metros do pilar; aproximada, a marca dela aparece na seção, a <paramref name="away"/> mm de papel da face.</summary>
    private static void Approach(Document doc, View view, List<XYZ> corners, double away, List<string> warnings) =>
        Try(warnings, $"Marca de {view.Name}", () =>
        {
            doc.Regenerate();
            using var collector = new FilteredElementCollector(doc);
            var viewer = collector.OfCategory(BuiltInCategory.OST_Viewers).FirstOrDefault(e => e.Name == view.Name)
                ?? throw new InvalidOperationException("o Revit não criou a marca da vista");
            var front = corners.Max(p => p.DotProduct(view.ViewDirection)) + Paper(away) * SectionScale;
            ElementTransformUtils.MoveElement(doc, viewer.Id, view.ViewDirection * (front - view.Origin.DotProduct(view.ViewDirection)));
            doc.Regenerate();
        });

    /// <summary>Concreto cinza e armadura azul.</summary>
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
    }

    /// <summary>Anotação nativa de várias armaduras, uma por conjunto de estribos, à direita da vista.</summary>
    private static void Zones(Document doc, View view, List<XYZ> corners, List<Rebar> stirrups, DimensionType style, List<string> warnings)
    {
        const string Name = "Reação faixa";
        using var collector = new FilteredElementCollector(doc);
        var types = collector.OfClass(typeof(MultiReferenceAnnotationType)).Cast<MultiReferenceAnnotationType>().ToList();
        if (types.FirstOrDefault(t => t.Name == Name) is not { } type)
        {
            type = (MultiReferenceAnnotationType)(types.FirstOrDefault(t => t.ReferenceCategoryId == new ElementId(BuiltInCategory.OST_Rebar)) ?? MultiReferenceAnnotationType.CreateDefault(doc)).Duplicate(Name);
            (type.DimensionStyleId, type.ShowDimensionText, type.GroupTagHeads) = (style.Id, false, true);
        }

        var tag = TagType(doc, "faixa", warnings);
        if (type.IsAllowedTagType(tag))
            type.TagTypeId = tag;
        var origin = InPlane(view, Middle(corners)) + view.RightDirection * (Extent(corners, view.RightDirection) / 2 + Paper(8) * view.Scale);
        foreach (var set in stirrups)
        {
            var (from, to) = Range(set);
            Try(warnings, $"Faixa de {MarkOf(set)}", () =>
            {
                using var options = new MultiReferenceAnnotationOptions(type)
                {
                    DimensionLineDirection = XYZ.BasisZ,
                    DimensionPlaneNormal = view.ViewDirection,
                    DimensionLineOrigin = origin,
                    TagHeadPosition = new XYZ(origin.X, origin.Y, (from + to) / 2) + view.RightDirection * (Paper(8) * view.Scale),
                };
                options.SetElementsToDimension([set.Id]);
                var annotation = MultiReferenceAnnotation.Create(doc, view.Id, options);
                if (doc.GetElement(annotation.TagId) is IndependentTag head)
                    head.TagOrientation = TagOrientation.Vertical;
            });
        }
    }

    /// <summary>Tipo de etiqueta da família do Reação, com o nome pedido ou o primeiro; sem ela, a padrão do projeto.</summary>
    private static ElementId TagType(Document doc, string name, List<string> warnings)
    {
        List<FamilySymbol> Loaded()
        {
            using var collector = new FilteredElementCollector(doc);
            return collector.OfCategory(BuiltInCategory.OST_RebarTags).OfClass(typeof(FamilySymbol)).Cast<FamilySymbol>().ToList();
        }

        var types = Loaded();
        // A família fica ao lado da biblioteca, no add-in: assim cada projeto a recebe na primeira folha.
        var file = Path.Combine(Path.GetDirectoryName(typeof(ColumnSheet).Assembly.Location) ?? "", TagFamily + ".rfa");
        if (!types.Exists(t => t.FamilyName == TagFamily) && File.Exists(file) && doc.LoadFamily(file))
            types = Loaded();
        var own = types.Where(t => t.FamilyName == TagFamily).ToList();
        var type = own.FirstOrDefault(t => t.Name.Contains(name, StringComparison.OrdinalIgnoreCase)) ?? types.FirstOrDefault(t => t.Id == doc.GetDefaultFamilyTypeId(new ElementId(BuiltInCategory.OST_RebarTags)))
            ?? types.FirstOrDefault() ?? throw new InvalidOperationException("Não há etiqueta de vergalhão carregada no projeto.");
        var missing = $"A etiqueta \"{TagFamily}\" não está no projeto: as chamadas saem com a etiqueta padrão.";
        if (own.Count == 0 && !warnings.Contains(missing))
            warnings.Add(missing);
        if (!type.IsActive)
            type.Activate();
        return type.Id;
    }

    /// <summary>Tipo de detalhe de dobra em escala, com as medidas em cm inteiros e sem etiqueta própria: ela marcaria uma barra só.</summary>
    private static RebarBendingDetailType DetailType(Document doc, List<string> warnings)
    {
        const string Name = "Reação dobra";
        using var collector = new FilteredElementCollector(doc);
        if (collector.OfClass(typeof(RebarBendingDetailType)).Cast<RebarBendingDetailType>().FirstOrDefault(t => t.Name == Name) is { } ready)
            return ready;
        var type = RebarBendingDetailType.CreateRealistic(doc);
        type.Name = Name;
        type.SegmentLengthDimensionTypeId = DimensionStyle(doc, "Reação dobra cm", 1).Id;
        (type.SegmentLengthDimensionsEnabled, type.SegmentLengthDimensionsForHooksEnabled, type.OrthogonalAndOverallDimesionsEnabled) = (true, false, false);
        (type.BendDiameterDimensionsEnabled, type.AngularDimensionsEnabled) = (false, false);
        (type.SegmentLengthsDisplayOption, type.DetailLevel) = (BendingDetailSegmentLengthsDisplayOptions.Text, BendingDetailLevelOfDetail.Coarse);
        Try(warnings, "Etiqueta própria do detalhe de dobra", () => type.TagTypeId = ElementId.InvalidElementId);
        return type;
    }

    private static void Try(List<string> warnings, string what, Action action)
    {
        try
        {
            action();
        }
        catch (Exception e) when (e is InvalidOperationException or Autodesk.Revit.Exceptions.ApplicationException)
        {
            warnings.Add($"{what}: {e.Message}");
        }
    }

    /// <summary>Cota entre as duas faces mais afastadas na direção, a <paramref name="away"/> mm do pilar no papel, do lado pedido.</summary>
    private static void Dimension(Document doc, View view, List<XYZ> corners, List<(XYZ Normal, XYZ Origin, Reference Reference)> faces, XYZ along, XYZ side,
        double away, DimensionType style, string name, List<string> warnings)
    {
        var across = faces.Where(f => Math.Abs(f.Normal.DotProduct(along)) > 0.9999).OrderBy(f => f.Origin.DotProduct(along)).ToList();
        var origin = InPlane(view, Middle(corners)) + side * (Extent(corners, side) / 2 + Paper(away) * view.Scale);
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
    private static DimensionType DimensionStyle(Document doc, string name, double accuracy)
    {
        using var collector = new FilteredElementCollector(doc);
        var types = collector.OfClass(typeof(DimensionType)).Cast<DimensionType>().Where(t => t.StyleType == DimensionStyleType.Linear).ToList();
        if (types.FirstOrDefault(t => t.Name == name) is { } ready)
            return ready;
        var source = doc.GetElement(doc.GetDefaultElementTypeId(ElementTypeGroup.LinearDimensionType)) as DimensionType ?? types.First(t => t.FamilyName.Length > 0);
        var style = (DimensionType)source.Duplicate(name);
        using var centimeters = new FormatOptions(UnitTypeId.Centimeters) { Accuracy = accuracy, SuppressTrailingZeros = accuracy < 1 };
        style.SetUnitsFormatOptions(centimeters);
        style.get_Parameter(BuiltInParameter.LINE_COLOR)?.Set(0x808080);
        style.get_Parameter(BuiltInParameter.TEXT_SIZE)?.Set(Paper(2.5));
        return style;
    }

    /// <summary>A maior escala da lista em que a medida cabe no espaço do papel.</summary>
    private static int ScaleFor(double feet, double millimeters, params int[] scales) => scales.FirstOrDefault(s => feet / s <= Paper(millimeters), scales[^1]);

    /// <summary>Recorta a vista em volta dos pontos; as cotas ficam fora do recorte, visíveis.</summary>
    private static void Crop(View view, IEnumerable<XYZ> points, double millimeters)
    {
        var crop = view.CropBox;
        using var toView = crop.Transform.Inverse;
        var inside = points.Select(toView.OfPoint).ToList();
        var margin = Paper(millimeters) * view.Scale;
        crop.Min = new XYZ(inside.Min(c => c.X) - margin, inside.Min(c => c.Y) - margin, crop.Min.Z);
        crop.Max = new XYZ(inside.Max(c => c.X) + margin, inside.Max(c => c.Y) + margin, crop.Max.Z);
        view.CropBox = crop;
        (view.CropBoxActive, view.CropBoxVisible) = (true, false);
        view.get_Parameter(BuiltInParameter.VIEWER_ANNOTATION_CROP_ACTIVE)?.Set(0);
    }

    /// <summary>
    /// Põe a vista na folha com o ponto do modelo no ponto do papel (mm) e o título à esquerda e abaixo dele (mm); a marca vai
    /// no título e na seta da vista na seção.
    /// </summary>
    /// <returns>O que repõe vista e título no lugar quando o contorno da vista muda.</returns>
    private static Action Place(Document doc, ViewSheet sheet, View view, XYZ model, double x, double y, string mark, double titleLeft, double titleBelow)
    {
        var target = new XYZ(sheet.Outline.Min.U + Paper(x), sheet.Outline.Min.V + Paper(y), 0);
        var viewport = Viewport.Create(doc, sheet.Id, view.Id, target);
        viewport.LabelLineLength = Paper(24);
        viewport.get_Parameter(BuiltInParameter.VIEWPORT_DETAIL_NUMBER)?.Set(mark);
        doc.Regenerate();
        Settle();
        return Settle;

        void Settle()
        {
            var now = viewport.GetProjectionToSheetTransform().OfPoint(view.GetModelToProjectionTransforms()[0].GetModelToProjectionTransform().OfPoint(model));
            viewport.SetBoxCenter(viewport.GetBoxCenter() + new XYZ(target.X - now.X, target.Y - now.Y, 0));
            using var box = viewport.GetBoxOutline();
            viewport.LabelOffset = new XYZ(target.X - Paper(titleLeft) - box.MinimumPoint.X, target.Y - Paper(titleBelow) - box.MinimumPoint.Y, 0);
        }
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
