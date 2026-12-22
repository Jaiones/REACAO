using Autodesk.Revit.DB;
using Autodesk.Revit.DB.Structure;
using Reacao.Interop.Revit;

namespace Reacao.Revit;

/// <summary>
/// Folha nativa de um pilar já armado (ADR 0180, 10.1f): montagem com o pilar e os vergalhões, elevação, seção
/// horizontal, 3D, cotas, identificadores e tabela de ferros. Tudo é do Revit e continua editável; usa o carimbo, os
/// identificadores e os estilos que o projeto já tem.
/// </summary>
public static class ColumnSheet
{
    private const int ElevationScale = 20;
    private const int SectionScale = 10;

    /// <summary>Largura da tabela de ferros (mm), a da coluna do carimbo.</summary>
    private const double TableWidth = 160;

    /// <summary>Cria a folha do pilar de número <paramref name="bar"/>; abre as próprias transações e, se algo falhar, desfaz todas.</summary>
    /// <param name="titleBlock">Nome do tipo ou da família do carimbo; sem ele, o primeiro carregado.</param>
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
            var id = assembly!.Id;
            var elevation = AssemblyViewUtils.CreateDetailSection(doc, id, AssemblyDetailViewOrientation.ElevationFront);
            var section = AssemblyViewUtils.CreateDetailSection(doc, id, AssemblyDetailViewOrientation.HorizontalDetail);
            var model = AssemblyViewUtils.Create3DOrthographic(doc, id);
            (elevation.Name, section.Name, model.Name) = ($"Pilar {bar} - Elevação", $"Pilar {bar} - Seção", $"Pilar {bar} - 3D");
            (elevation.Scale, section.Scale, model.Scale) = (ElevationScale, SectionScale, ElevationScale);
            foreach (var view in new View[] { elevation, section, model })
                view.DetailLevel = ViewDetailLevel.Fine;
            var shown = rebars.Select(doc.GetElement).Cast<Rebar>().ToList();
            foreach (var r in shown)
            {
                foreach (var view in new View[] { elevation, section, model })
                    r.SetUnobscuredInView(view, true);
            }

            model.DisplayStyle = DisplayStyle.ShadingWithEdges;
            using (var glass = new OverrideGraphicSettings())
                model.SetElementOverrides(column.Id, glass.SetSurfaceTransparency(70));

            // Só a elevação mostra onde a seção corta; nas outras vistas as marcas só esticam o quadro.
            Hide(section, BuiltInCategory.OST_Sections);
            Hide(model, BuiltInCategory.OST_Sections);
            Crop(elevation, [column, .. shown]);
            Crop(section, [column]);
            doc.Regenerate();
            var faces = Faces(column);
            var frame = column.GetTotalTransform();
            Dimension(doc, elevation, column, faces, XYZ.BasisZ, "altura", warnings);
            Dimension(doc, section, column, faces, frame.BasisX, "largura", warnings);
            Dimension(doc, section, column, faces, frame.BasisY, "comprimento", warnings);
            Tags(doc, elevation, column, shown, warnings);
            Tags(doc, section, column, shown, warnings);

            var schedule = Schedule(doc, id, $"Pilar {bar} - Tabela de ferros", warnings);
            sheet = AssemblyViewUtils.CreateSheet(doc, id, block.Id);
            (sheet.SheetNumber, sheet.Name) = (number, $"Armação do pilar {bar}");
            doc.Regenerate();

            // shortcut: margens de 30 e 10 mm e coluna do carimbo de 160 mm à direita, como nas folhas do Dubairro; medir o carimbo quando houver outro.
            var (left, top) = (sheet.Outline.Min.U + Paper(45), sheet.Outline.Max.V - Paper(25));
            var tall = Place(doc, sheet, elevation, left, top);
            var cut = Place(doc, sheet, section, left + tall.Width + Paper(30), top);
            Place(doc, sheet, model, left + tall.Width + Paper(30), top - cut.Height - Paper(35));
            ScheduleSheetInstance.Create(doc, sheet.Id, schedule.Id, new XYZ(sheet.Outline.Max.U - Paper(10 + TableWidth + 3), sheet.Outline.Max.V - Paper(20), 0));
        });

        all.Assimilate();
        return (sheet!, warnings);
    }

    private static void Hide(View view, BuiltInCategory category)
    {
        var id = new ElementId(category);
        if (view.CanCategoryBeHidden(id))
            view.SetCategoryHidden(id, true);
    }

    /// <summary>Recorta a vista em volta dos elementos; cotas e identificadores ficam fora do recorte, visíveis.</summary>
    private static void Crop(View view, IEnumerable<Element> elements)
    {
        var crop = view.CropBox;
        using var toView = crop.Transform.Inverse;
        var corners = elements.Select(e => e.get_BoundingBox(null)).Where(b => b is not null)
            .SelectMany(b => from x in new[] { b.Min.X, b.Max.X } from y in new[] { b.Min.Y, b.Max.Y } from z in new[] { b.Min.Z, b.Max.Z } select toView.OfPoint(new XYZ(x, y, z)))
            .ToList();
        var margin = Paper(4) * view.Scale;
        crop.Min = new XYZ(corners.Min(c => c.X) - margin, corners.Min(c => c.Y) - margin, crop.Min.Z);
        crop.Max = new XYZ(corners.Max(c => c.X) + margin, corners.Max(c => c.Y) + margin, crop.Max.Z);
        view.CropBox = crop;
        (view.CropBoxActive, view.CropBoxVisible) = (true, false);
        view.get_Parameter(BuiltInParameter.VIEWER_ANNOTATION_CROP_ACTIVE)?.Set(0);
    }

    /// <summary>Põe a vista na folha com o canto superior esquerdo no ponto e o título embaixo dela; devolve o tamanho.</summary>
    private static (double Width, double Height) Place(Document doc, ViewSheet sheet, View view, double left, double top)
    {
        var viewport = Viewport.Create(doc, sheet.Id, view.Id, new XYZ(left, top, 0));
        doc.Regenerate();
        using var box = viewport.GetBoxOutline();
        var (width, height) = (box.MaximumPoint.X - box.MinimumPoint.X, box.MaximumPoint.Y - box.MinimumPoint.Y);
        viewport.SetBoxCenter(viewport.GetBoxCenter() + new XYZ(left - box.MinimumPoint.X, top - box.MaximumPoint.Y, 0));
        viewport.LabelOffset = new XYZ(0, -Paper(6), 0);
        viewport.LabelLineLength = Math.Max(width, Paper(40));
        return (width, height);
    }

    /// <summary>
    /// Faces planas do pilar no modelo, com a referência da família, que é a que a cota aceita. As famílias de pilar do
    /// projeto não têm planos de referência esquerda, direita, base e topo.
    /// </summary>
    private static List<(XYZ Normal, XYZ Origin, Reference Reference)> Faces(FamilyInstance column)
    {
        using var options = new Options { ComputeReferences = true, DetailLevel = ViewDetailLevel.Fine };
        var faces = new List<(XYZ, XYZ, Reference)>();
        void Add(GeometryElement geometry, Transform at)
        {
            foreach (var g in geometry)
            {
                if (g is GeometryInstance instance)
                    Add(instance.GetSymbolGeometry(), at.Multiply(instance.Transform));
                else if (g is Solid solid)
                    faces.AddRange(solid.Faces.OfType<PlanarFace>().Where(f => f.Reference is not null).Select(f => (at.OfVector(f.FaceNormal).Normalize(), at.OfPoint(f.Origin), f.Reference)));
            }
        }

        Add(column.get_Geometry(options), Transform.Identity);
        return faces;
    }

    /// <summary>Cota entre as duas faces mais afastadas na direção, à esquerda do pilar ou embaixo dele.</summary>
    private static void Dimension(Document doc, View view, FamilyInstance column, List<(XYZ Normal, XYZ Origin, Reference Reference)> faces, XYZ along, string name, List<string> warnings)
    {
        var across = faces.Where(f => Math.Abs(f.Normal.DotProduct(along)) > 0.9999).OrderBy(f => f.Origin.DotProduct(along)).ToList();
        var side = along.CrossProduct(view.ViewDirection).Normalize();
        if (side.DotProduct(view.RightDirection + view.UpDirection) > 0)
            side = -side;
        var origin = Beside(view, column, side, 12);
        try
        {
            if (across.Count < 2)
                throw new InvalidOperationException("o pilar não tem as duas faces planas nessa direção");
            var references = new ReferenceArray();
            references.Append(across[0].Reference);
            references.Append(across[^1].Reference);
            using var line = Line.CreateBound(origin - along, origin + along);
            doc.Create.NewDimension(view, line, references);
        }
        catch (Exception e) when (e is InvalidOperationException or Autodesk.Revit.Exceptions.ApplicationException)
        {
            warnings.Add($"Cota de {name} em {view.Name}: {e.Message}.");
        }
    }

    /// <summary>Ponto no plano da vista, ao lado do pilar, a <paramref name="paper"/> mm do contorno no papel.</summary>
    private static XYZ Beside(View view, FamilyInstance column, XYZ side, double paper)
    {
        var box = column.get_BoundingBox(null);
        var size = box.Max - box.Min;
        var center = (box.Min + box.Max) / 2;
        var half = (Math.Abs(side.X) * size.X + Math.Abs(side.Y) * size.Y + Math.Abs(side.Z) * size.Z) / 2;
        var point = center + side * (half + Paper(paper) * view.Scale);
        return point - view.ViewDirection * (point - view.Origin).DotProduct(view.ViewDirection);
    }

    /// <summary>Um identificador por posição (N1, N2…), com linha de chamada, em coluna à direita do pilar.</summary>
    private static void Tags(Document doc, View view, FamilyInstance column, List<Rebar> rebars, List<string> warnings)
    {
        var marks = rebars.GroupBy(r => r.get_Parameter(BuiltInParameter.REBAR_ELEM_SCHEDULE_MARK)?.AsString() ?? r.Id.ToString()).OrderByDescending(g => g.Key, StringComparer.Ordinal).ToList();
        var start = Beside(view, column, view.RightDirection, 18);
        for (var row = 0; row < marks.Count; row++)
        {
            var at = start + view.UpDirection * (Paper(10) * view.Scale * (row - (marks.Count - 1) / 2.0));

            // Desde o Revit 2023 o identificador vai numa barra do conjunto, não no conjunto; a do meio é a mais perto do corte.
            var bars = marks[row].First().GetSubelements();
            var error = "o conjunto não tem barras";
            var done = false;
            foreach (var bar in bars.OrderBy(b => Math.Abs(bars.IndexOf(b) - bars.Count / 2)))
            {
                try
                {
                    IndependentTag.Create(doc, view.Id, bar.GetReference(), addLeader: true, TagMode.TM_ADDBY_CATEGORY, TagOrientation.Horizontal, at);
                    done = true;
                    break;
                }
                catch (Autodesk.Revit.Exceptions.ApplicationException e)
                {
                    error = e.Message;
                }
            }

            if (!done)
                warnings.Add($"Identificador {marks[row].Key} em {view.Name}: {error}");
        }
    }

    private static ViewSchedule Schedule(Document doc, ElementId assembly, string name, List<string> warnings)
    {
        var schedule = AssemblyViewUtils.CreateSingleCategorySchedule(doc, assembly, new ElementId(BuiltInCategory.OST_Rebar));
        schedule.Name = name;
        var definition = schedule.Definition;
        definition.ClearFields();
        var available = definition.GetSchedulableFields();
        ScheduleField? Add(BuiltInParameter parameter, string heading, double width)
        {
            if (available.FirstOrDefault(f => f.ParameterId == new ElementId(parameter)) is not { } found)
            {
                warnings.Add($"Tabela de ferros sem a coluna {heading}: o Revit não oferece o campo.");
                return null;
            }

            var field = definition.AddField(found);
            field.ColumnHeading = heading;
            field.SheetColumnWidth = Paper(width);
            return field;
        }

        var position = Add(BuiltInParameter.REBAR_ELEM_SCHEDULE_MARK, "Posição", 24);
        Add(BuiltInParameter.ELEM_TYPE_PARAM, "Aço e bitola", 34);
        var quantity = Add(BuiltInParameter.REBAR_ELEM_QUANTITY_OF_BARS, "Quantidade", 28);
        Add(BuiltInParameter.REBAR_ELEM_LENGTH, "Comprimento", 32);
        var total = Add(BuiltInParameter.REBAR_ELEM_TOTAL_LENGTH, "Comprimento total", TableWidth - 118);
        foreach (var sum in new[] { quantity, total })
        {
            if (sum is not null && sum.CanTotal())
                sum.DisplayType = ScheduleFieldDisplayType.Totals;
        }

        if (position is not null)
            definition.AddSortGroupField(new ScheduleSortGroupField(position.FieldId));
        definition.IsItemized = false;
        return schedule;
    }

    private static FamilySymbol? TitleBlock(Document doc, string name)
    {
        using var collector = new FilteredElementCollector(doc);
        var blocks = collector.OfCategory(BuiltInCategory.OST_TitleBlocks).OfClass(typeof(FamilySymbol)).Cast<FamilySymbol>().ToList();
        if (name.Length == 0)
            return blocks.FirstOrDefault();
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

    /// <summary>Milímetros no papel para pés.</summary>
    private static double Paper(double millimeters) => ModelReader.ToFeet(millimeters / 1000);
}
