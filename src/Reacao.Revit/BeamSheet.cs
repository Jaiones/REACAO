using Autodesk.Revit.DB;
using Autodesk.Revit.DB.Structure;
using static Reacao.Revit.RebarSheet;

namespace Reacao.Revit;

/// <summary>
/// Folha de um vão de viga já armado (ADR 0180, 10.1f), pela mesma regra da do pilar: elevação em 1:25 com as barras de cima
/// destacadas acima dela e as de baixo, abaixo; seção no meio do vão em 1:20 com o estribo; faixas, cotas e tabela de ferros.
/// </summary>
public static class BeamSheet
{
    /// <summary>Papel (mm) entre uma barra destacada e a seguinte, com a etiqueta e os ganchos.</summary>
    private const double Row = 18;

    /// <summary>Número gravado na viga pelo Reação; nulo se o elemento não é viga ou não veio dele.</summary>
    internal static int? NumberOf(Element element) =>
        element is FamilyInstance { StructuralType: StructuralType.Beam } ? BarNumbers.Of(element) : null;

    /// <summary>Cria a folha da viga de número <paramref name="bar"/>; abre as próprias transações e, se algo falhar, desfaz todas.</summary>
    /// <param name="titleBlock">Nome do tipo ou da família do carimbo; sem ele, o mais usado nas folhas do projeto.</param>
    /// <returns>A folha e o que ficou para conferir.</returns>
    public static (ViewSheet Sheet, IReadOnlyList<string> Warnings) Create(Document doc, int bar, string number, string titleBlock = "") =>
        Build(doc, "A viga", "da viga", bar, number, titleBlock, (sheet, assembly, beam, rebars, warnings) => Draw(doc, sheet, assembly, bar, beam, rebars, warnings));

    /// <returns>O canto da tabela de ferros na folha.</returns>
    private static XYZ Draw(Document doc, ViewSheet sheet, ElementId assembly, int bar, FamilyInstance beam, List<Rebar> rebars, List<string> warnings)
    {
        if (beam.Location is not LocationCurve { Curve: Line line } || Math.Abs(line.Direction.Z) > 1e-3)
            throw new InvalidOperationException($"A viga {bar} não é reta e horizontal: a folha ainda não atende esse caso.");
        const double Left = 55, SectionMargin = 8;
        var corners = Corners(beam);
        var (sheetWidth, sheetHeight) = (Millimeters(sheet.Outline.Max.U - sheet.Outline.Min.U), Millimeters(sheet.Outline.Max.V - sheet.Outline.Min.V));
        var stirrups = rebars.Where(IsTransverse).ToList();
        var middle = Middle(corners);
        var marks = rebars.Except(stirrups).GroupBy(MarkOf).OrderBy(g => g.Key, StringComparer.Ordinal).Select(g => g.First()).ToList();
        var above = marks.Where(r => Height(r) > middle.Z).ToList();
        var below = marks.Except(above).ToList();
        var ends = marks.SelectMany(r => Axis(r)).ToList();
        var name = $"Viga {bar}";
        var along = line.Direction;
        View Facing(string title, int scale, ViewDetailLevel level, IEnumerable<XYZ> crop, double margin, Func<View, bool> fits, params AssemblyDetailViewOrientation[] options)
        {
            // A orientação da montagem depende da família e do giro da viga: fica a primeira vista que olha para o lado certo.
            foreach (var option in options)
            {
                var probe = AssemblyViewUtils.CreateDetailSection(doc, assembly, option);
                doc.Regenerate();
                var good = fits(probe);
                doc.Delete(probe.Id);
                if (good)
                    return RebarSheet.Detail(doc, assembly, option, name, title, scale, level, beam, rebars, crop, margin);
            }

            throw new InvalidOperationException($"O Revit não criou a vista {title} da viga {bar}.");
        }

        var scale = ScaleFor(Extent(corners, along), sheetWidth - 2 * Left, 25, 50, 75, 100);
        var side = Facing("Elevação", scale, ViewDetailLevel.Coarse, [.. corners, .. ends], 1, v => Math.Abs(v.RightDirection.DotProduct(along)) > 0.99,
            AssemblyDetailViewOrientation.ElevationFront, AssemblyDetailViewOrientation.ElevationRight);
        along = side.RightDirection;
        var section = Facing("Seção", ScaleFor(Extent(corners, XYZ.BasisZ), 100, SectionScale, 25, 50), ViewDetailLevel.Fine, corners, SectionMargin,
            v => Math.Abs(v.ViewDirection.DotProduct(along)) > 0.99, AssemblyDetailViewOrientation.DetailSectionA, AssemblyDetailViewOrientation.DetailSectionB);
        var cut = new ElementId(BuiltInCategory.OST_Sections);
        if (section.CanCategoryBeHidden(cut))
            section.SetCategoryHidden(cut, true);
        // Só o que passa no corte e o estribo seguinte; sem isso a seção mostra as barras e os ganchos até a ponta da viga.
        section.get_Parameter(BuiltInParameter.VIEWER_BOUND_FAR_CLIPPING)?.Set(1);
        section.get_Parameter(BuiltInParameter.VIEWER_BOUND_OFFSET_FAR)?.Set(ModelReader.ToFeet(0.20));
        doc.Regenerate();

        double PaperOf(double feet, View view) => Millimeters(feet) / view.Scale;
        var faces = Faces(beam);
        var style = DimensionStyle(doc, "Reação cm", 0.1);
        var details = DetailType(doc, warnings);
        var tag = TagType(doc, "chamada", warnings);
        var (length, height) = (PaperOf(Extent(corners, along), side), PaperOf(Extent(corners, XYZ.BasisZ), side));
        var (x, y) = (Left + length / 2, sheetHeight - 49 - Row * above.Count - height / 2);

        // Elevação: barras de cima para cima, na ordem da tabela; faixa de estribos, cota do vão e barras de baixo para baixo.
        var under = height / 2 + 40 + Row * below.Count;
        var place = Place(doc, sheet, side, middle, x, y, "A", length / 2, under + 6);
        void Lay(Rebar rebar, double up)
        {
            var axis = Axis(rebar);
            var center = (axis.Max(p => p.DotProduct(along)) + axis.Min(p => p.DotProduct(along))) / 2;
            var at = InPlane(side, middle) + along * (center - middle.DotProduct(along)) + XYZ.BasisZ * (Paper(up) * side.Scale);
            Bend(doc, side, rebar, details, at, warnings);
            Tag(doc, side, rebar, tag, at - XYZ.BasisZ * (Paper(6) * side.Scale), TagOrientation.Horizontal, warnings);
        }

        for (var i = 0; i < above.Count; i++)
            Lay(above[i], height / 2 + 4 + Row * (above.Count - i));
        Zones(doc, side, corners, stirrups, along, -XYZ.BasisZ, 16, style, warnings);
        Dimension(doc, side, corners, faces, along, -XYZ.BasisZ, 32, style, "comprimento", warnings);
        for (var i = 0; i < below.Count; i++)
            Lay(below[i], -(height / 2 + 30 + Row * (i + 1)));
        side.CropBoxActive = false;
        doc.Regenerate();
        place();

        // Embaixo, a seção com as cotas, o estribo e a tabela de ferros.
        var (wide, high) = (PaperOf(Extent(corners, section.RightDirection), section), PaperOf(Extent(corners, XYZ.BasisZ), section));
        var floor = y - under - 40;
        var across = Left + 14 + wide / 2;
        Place(doc, sheet, section, middle, across, floor - high / 2, "B", wide / 2, high / 2 + 13);
        Dimension(doc, section, corners, faces, section.RightDirection, XYZ.BasisZ, 7, style, "largura", warnings);
        Dimension(doc, section, corners, faces, XYZ.BasisZ, -section.RightDirection, 7, style, "altura", warnings);
        var next = across + wide / 2 + SectionMargin;
        foreach (var shape in stirrups.GroupBy(MarkOf).OrderBy(g => g.Key, StringComparer.Ordinal).Select(g => g.First()))
        {
            var axis = Axis(shape);
            var room = Math.Max(ShapeColumn, PaperOf(Extent(axis, section.RightDirection), section) + 16);
            var at = InPlane(section, middle) + section.RightDirection * (Paper(next + room / 2 - across) * section.Scale);
            Bend(doc, section, shape, details, at, warnings);
            Tag(doc, section, shape, tag, at - XYZ.BasisZ * (Extent(axis, XYZ.BasisZ) / 2 + Paper(13) * section.Scale), TagOrientation.Horizontal, warnings);
            next += room;
        }

        return new XYZ(sheet.Outline.Min.U + Paper(next + 20), sheet.Outline.Min.V + Paper(floor), 0);
    }

    /// <summary>Altura do trecho mais comprido da barra, sem contar as pernas dos ganchos.</summary>
    private static double Height(Rebar rebar)
    {
        var longest = rebar.GetTransformedCenterlineCurves(false, true, true, MultiplanarOption.IncludeOnlyPlanarCurves, 0).MaxBy(c => c.Length)!;
        return (longest.GetEndPoint(0).Z + longest.GetEndPoint(1).Z) / 2;
    }
}
