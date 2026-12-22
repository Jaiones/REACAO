using Autodesk.Revit.DB;

namespace Reacao.Revit;

/// <summary>Linhas e textos na folha, em mm de papel a partir do canto inferior esquerdo. Precisa de transação aberta.</summary>
internal sealed class SheetDrawing(Document doc, ViewSheet sheet)
{
    public const string Outline = "Reação Contorno";
    public const string Steel = "Reação Armadura";
    public const string Level = "Reação Nível";

    private readonly Dictionary<string, GraphicsStyle> _styles = [];

    /// <summary>Linha quebrada pelos pontos; trechos menores que a menor linha do Revit se juntam ao seguinte.</summary>
    public void Line(string style, params (double X, double Y)[] points)
    {
        var from = At(points[0].X, points[0].Y);
        foreach (var (x, y) in points.Skip(1))
        {
            var to = At(x, y);
            if (from.DistanceTo(to) <= doc.Application.ShortCurveTolerance)
                continue;
            using var line = Autodesk.Revit.DB.Line.CreateBound(from, to);
            doc.Create.NewDetailCurve(sheet, line).LineStyle = StyleOf(style);
            from = to;
        }
    }

    public TextNote Text(string text, double x, double y, HorizontalTextAlignment horizontal, VerticalTextAlignment alignment = VerticalTextAlignment.Top,
        bool vertical = false, double height = 2.5)
    {
        using var options = new TextNoteOptions(TypeOf(height)) { HorizontalAlignment = horizontal, VerticalAlignment = alignment, Rotation = vertical ? Math.PI / 2 : 0 };
        return TextNote.Create(doc, sheet.Id, At(x, y), text, options);
    }

    /// <summary>Título sublinhado com a escala embaixo, centrado e com o topo no ponto.</summary>
    public void Title(string name, int scale, double x, double y)
    {
        var note = Text($"{name}\rESC 1:{scale}", x, y, HorizontalTextAlignment.Center);
        using var formatted = note.GetFormattedText();
        using var range = new TextRange(0, name.Length);
        formatted.SetUnderlineStatus(range, true);
        note.SetFormattedText(formatted);
    }

    private XYZ At(double x, double y) => new(sheet.Outline.Min.U + ColumnSheet.Paper(x), sheet.Outline.Min.V + ColumnSheet.Paper(y), 0);

    /// <summary>O tipo de texto do projeto com a altura mais perto da pedida, em mm.</summary>
    private ElementId TypeOf(double height)
    {
        using var collector = new FilteredElementCollector(doc);
        return collector.OfClass(typeof(TextNoteType)).MinBy(t => Math.Abs((t.get_Parameter(BuiltInParameter.TEXT_SIZE)?.AsDouble() ?? 1) - ColumnSheet.Paper(height)))?.Id
            ?? doc.GetDefaultElementTypeId(ElementTypeGroup.TextNoteType);
    }

    /// <summary>Estilo de linha do projeto pelo nome; cria na primeira vez e depois respeita o que o usuário mudar nele.</summary>
    private GraphicsStyle StyleOf(string name)
    {
        if (_styles.TryGetValue(name, out var ready))
            return ready;
        var lines = doc.Settings.Categories.get_Item(BuiltInCategory.OST_Lines);
        // O mapa de subcategorias não se atualiza depois de criar: usa o que a criação devolve.
        var existing = lines.SubCategories.Contains(name);
        var category = existing ? lines.SubCategories.get_Item(name) : doc.Settings.Categories.NewSubcategory(lines, name);
        if (!existing)
        {
            category.LineColor = name switch { Steel => new Color(0, 0, 255), Level => new Color(128, 128, 128), _ => new Color(0, 0, 0) };
            category.SetLineWeight(1, GraphicsStyleType.Projection);
            if (name == Level)
                category.SetLinePatternId(Dashed(), GraphicsStyleType.Projection);
        }

        return _styles[name] = category.GetGraphicsStyle(GraphicsStyleType.Projection);
    }

    private ElementId Dashed()
    {
        const string Name = "Reação Tracejado";
        if (LinePatternElement.GetLinePatternElementByName(doc, Name) is { } ready)
            return ready.Id;
        using var pattern = new LinePattern(Name);
        pattern.SetSegments([new LinePatternSegment(LinePatternSegmentType.Dash, ColumnSheet.Paper(1.5)), new LinePatternSegment(LinePatternSegmentType.Space, ColumnSheet.Paper(1))]);
        return LinePatternElement.Create(doc, pattern).Id;
    }
}
