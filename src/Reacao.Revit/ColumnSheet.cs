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
    private const int ElevationScale = 25;
    private const int SectionScale = 10;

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
                r.SetUnobscuredInView(elevation, true);
                r.SetUnobscuredInView(section, true);
            }

            doc.Regenerate();
            Dimensions(doc, elevation, column, [(FamilyInstanceReferenceType.Bottom, FamilyInstanceReferenceType.Top)], warnings);
            Dimensions(doc, section, column,
                [(FamilyInstanceReferenceType.Left, FamilyInstanceReferenceType.Right), (FamilyInstanceReferenceType.Front, FamilyInstanceReferenceType.Back)], warnings);
            Tags(doc, elevation, shown, warnings);
            Tags(doc, section, shown, warnings);

            var schedule = Schedule(doc, id, $"Pilar {bar} - Tabela de ferros", warnings);
            sheet = AssemblyViewUtils.CreateSheet(doc, id, block.Id);
            (sheet.SheetNumber, sheet.Name) = (number, $"Armação do pilar {bar}");
            doc.Regenerate();

            // shortcut: posições fixas a partir do canto superior esquerdo da folha; medir a área útil do carimbo quando houver mais pilares por folha.
            var (left, top) = (sheet.Outline.Min.U, sheet.Outline.Max.V);
            Viewport.Create(doc, sheet.Id, elevation.Id, new XYZ(left + Paper(110), top - Paper(130), 0));
            Viewport.Create(doc, sheet.Id, section.Id, new XYZ(left + Paper(220), top - Paper(80), 0));
            Viewport.Create(doc, sheet.Id, model.Id, new XYZ(left + Paper(220), top - Paper(190), 0));
            ScheduleSheetInstance.Create(doc, sheet.Id, schedule.Id, new XYZ(left + Paper(290), top - Paper(40), 0));
        });

        all.Assimilate();
        return (sheet!, warnings);
    }

    /// <summary>Uma cota por par de faces, fora do contorno do pilar.</summary>
    private static void Dimensions(Document doc, View view, FamilyInstance column, (FamilyInstanceReferenceType A, FamilyInstanceReferenceType B)[] pairs, List<string> warnings)
    {
        var box = column.get_BoundingBox(null);
        var center = (box.Min + box.Max) / 2;
        var away = Paper(12) * view.Scale;
        foreach (var (a, b) in pairs)
        {
            var references = new ReferenceArray();
            foreach (var reference in new[] { a, b })
            {
                if (column.GetReferences(reference).FirstOrDefault() is { } found)
                    references.Append(found);
            }

            // Direção da cota: altura na elevação; na seção, os eixos da família, que giram com o pilar.
            var frame = column.GetTotalTransform();
            var along = a == FamilyInstanceReferenceType.Bottom ? XYZ.BasisZ : a == FamilyInstanceReferenceType.Left ? frame.BasisX : frame.BasisY;
            var side = along.CrossProduct(view.ViewDirection).Normalize();
            var half = (Math.Abs(side.X) * (box.Max.X - box.Min.X) + Math.Abs(side.Y) * (box.Max.Y - box.Min.Y)) / 2;
            var origin = center + side * (half + away);
            try
            {
                if (references.Size < 2)
                    throw new InvalidOperationException("a família não tem essas faces de referência");
                using var line = Line.CreateBound(origin - along, origin + along);
                doc.Create.NewDimension(view, line, references);
            }
            catch (Exception e) when (e is InvalidOperationException or Autodesk.Revit.Exceptions.ApplicationException)
            {
                warnings.Add($"Cota {a}–{b} em {view.Name}: {e.Message}.");
            }
        }
    }

    /// <summary>Um identificador por posição (número do vergalhão), com linha de chamada, em coluna à direita do pilar.</summary>
    private static void Tags(Document doc, View view, List<Rebar> rebars, List<string> warnings)
    {
        var row = 0;
        foreach (var r in rebars.DistinctBy(r => r.get_Parameter(BuiltInParameter.REBAR_NUMBER)?.AsString() ?? r.Id.ToString()))
        {
            var box = r.get_BoundingBox(null);
            var at = (box.Min + box.Max) / 2 + view.RightDirection * (Paper(25) * view.Scale) + view.UpDirection * (Paper(8) * view.Scale * row++);
            try
            {
                IndependentTag.Create(doc, view.Id, new Reference(r), addLeader: true, TagMode.TM_ADDBY_CATEGORY, TagOrientation.Horizontal, at);
            }
            catch (Autodesk.Revit.Exceptions.ApplicationException e)
            {
                warnings.Add($"Identificador do vergalhão em {view.Name}: {e.Message}");
            }
        }
    }

    private static ViewSchedule Schedule(Document doc, ElementId assembly, string name, List<string> warnings)
    {
        var schedule = AssemblyViewUtils.CreateSingleCategorySchedule(doc, assembly, new ElementId(BuiltInCategory.OST_Rebar));
        schedule.Name = name;
        var definition = schedule.Definition;
        definition.ClearFields();
        var available = definition.GetSchedulableFields();
        ScheduleField? Add(BuiltInParameter parameter, string heading)
        {
            if (available.FirstOrDefault(f => f.ParameterId == new ElementId(parameter)) is not { } found)
            {
                warnings.Add($"Tabela de ferros sem a coluna {heading}: o Revit não oferece o campo.");
                return null;
            }

            var field = definition.AddField(found);
            field.ColumnHeading = heading;
            return field;
        }

        var position = Add(BuiltInParameter.REBAR_NUMBER, "Posição");
        Add(BuiltInParameter.ELEM_TYPE_PARAM, "Aço e bitola");
        var quantity = Add(BuiltInParameter.REBAR_ELEM_QUANTITY_OF_BARS, "Quantidade");
        Add(BuiltInParameter.REBAR_ELEM_LENGTH, "Comprimento");
        var total = Add(BuiltInParameter.REBAR_ELEM_TOTAL_LENGTH, "Comprimento total");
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
