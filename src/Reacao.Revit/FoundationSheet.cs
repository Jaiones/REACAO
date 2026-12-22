using Autodesk.Revit.DB;
using Autodesk.Revit.DB.Structure;
using static Reacao.Revit.RebarSheet;

namespace Reacao.Revit;

/// <summary>
/// Folha de uma sapata ou bloco já armado (ADR 0180, 10.1f), pela regra das outras: planta com as malhas anotadas, corte A-A
/// embaixo dela na direção a e corte B-B ao lado na direção b, cada um com as barras que ele mostra em verdadeira grandeza
/// destacadas, e a tabela de ferros.
/// </summary>
public static class FoundationSheet
{
    /// <summary>Papel (mm) entre uma barra destacada e a seguinte, com a etiqueta e os ganchos.</summary>
    private const double Row = 16;

    /// <summary>Número gravado na fundação pelo Reação; nulo se o elemento não é fundação ou não veio dele.</summary>
    internal static int? NumberOf(Element element) => element is Floor floor && ModelReader.IsFoundation(floor) ? BarNumbers.Of(floor) : null;

    /// <summary>Cria a folha da fundação; abre as próprias transações e, se algo falhar, desfaz todas.</summary>
    /// <param name="titleBlock">Nome do tipo ou da família do carimbo; sem ele, o mais usado nas folhas do projeto.</param>
    /// <returns>A folha e o que ficou para conferir.</returns>
    public static (ViewSheet Sheet, IReadOnlyList<string> Warnings) Create(Document doc, int foundation, string number, string titleBlock = "")
    {
        ArgumentNullException.ThrowIfNull(doc);
        var floor = ModelReader.Slabs(doc).Find(f => NumberOf(f) == foundation);
        using var axes = Transform.Identity;
        if (floor is not null)
        {
            // O primeiro lado do contorno é o da direção a.
            using var first = ((Sketch)doc.GetElement(floor.SketchId)).Profile.get_Item(0).get_Item(0);
            axes.BasisX = (first.GetEndPoint(1) - first.GetEndPoint(0)).Normalize();
            (axes.BasisY, axes.Origin) = (XYZ.BasisZ.CrossProduct(axes.BasisX), Middle(Corners(floor)));
        }

        var a = axes.BasisX;
        return Build(doc, "A fundação", "da fundação", floor, foundation, number, titleBlock,
            (sheet, assembly, host, rebars, warnings) => Draw(doc, sheet, assembly, foundation, host, a, rebars, warnings),
            ModelReader.Piles(doc, foundation).Select(p => p.Id), axes);
    }

    /// <returns>O canto da tabela de ferros na folha.</returns>
    private static XYZ Draw(Document doc, ViewSheet sheet, ElementId assembly, int foundation, Element host, XYZ a, List<Rebar> rebars, List<string> warnings)
    {
        const double Left = 70, Between = 60, Margin = 24;
        var b = XYZ.BasisZ.CrossProduct(a);
        var corners = Corners(host);
        var middle = Middle(corners);
        var (sheetWidth, sheetHeight) = (Millimeters(sheet.Outline.Max.U - sheet.Outline.Min.U), Millimeters(sheet.Outline.Max.V - sheet.Outline.Min.V));
        var loops = rebars.Where(IsTransverse).ToList();
        var straight = rebars.Except(loops).ToList();
        // A direção da barra é a do trecho mais comprido; a espera é a que sobe.
        var (alongA, alongB) = (straight.Where(r => Parallel(r, a)).ToList(), straight.Where(r => Parallel(r, b)).ToList());
        var starters = straight.Where(r => Parallel(r, XYZ.BasisZ)).ToList();
        var ends = starters.SelectMany(r => Axis(r)).ToList();
        var (sizeA, sizeB, depth) = (Extent(corners, a), Extent(corners, b), Extent(corners, XYZ.BasisZ));
        var rise = Math.Max(0, ends.Select(p => p.Z).DefaultIfEmpty(0).Max() - corners.Max(p => p.Z));
        var (rowsA, rowsB) = (Marks(alongA).Count, Marks(alongB).Count);

        // Planta e corte B-B lado a lado, com o corte A-A e a tabela embaixo.
        var across = ScaleFor(sizeA * (loops.Count > 0 ? 2 : 1) + sizeB, sheetWidth - Left - 2 * Between - (loops.Count > 0 ? Between : 0), 20, 25, 50, 75, 100);
        var scale = Math.Max(across, ScaleFor(sizeB + depth + rise, sheetHeight - 150 - Row * rowsA, 20, 25, 50, 75, 100));
        var name = $"Fundação {foundation}";
        View Facing(string title, IEnumerable<XYZ> crop, double margin, Func<View, bool> fits, params AssemblyDetailViewOrientation[] options) =>
            RebarSheet.Facing(doc, assembly, name, title, scale, ViewDetailLevel.Fine, host, rebars, crop, margin, fits, options);

        var plan = Facing("Planta", corners, Margin, v => v.ViewDirection.Z > 0.99, AssemblyDetailViewOrientation.HorizontalDetail, AssemblyDetailViewOrientation.ElevationTop);
        AssemblyDetailViewOrientation[] sides = [AssemblyDetailViewOrientation.DetailSectionA, AssemblyDetailViewOrientation.DetailSectionB];
        var sectionA = Facing("Corte A-A", [.. corners, .. ends], 1, v => Math.Abs(v.RightDirection.DotProduct(a)) > 0.99, sides);
        var sectionB = Facing("Corte B-B", [.. corners, .. ends], 1, v => Math.Abs(v.RightDirection.DotProduct(b)) > 0.99, sides);
        var cuts = new ElementId(BuiltInCategory.OST_Sections);
        foreach (var view in new[] { sectionA, sectionB })
        {
            // Só a planta mostra onde passam os cortes.
            if (view.CanCategoryBeHidden(cuts))
                view.SetCategoryHidden(cuts, true);
        }

        // Com as esperas e as estacas, o meio da montagem cai fora do concreto: o plano da planta sobe para cima dele.
        ColumnSheet.Approach(doc, plan, corners, 5, warnings);
        doc.Regenerate();

        double PaperOf(double feet) => Millimeters(feet) / scale;
        var faces = Faces(host);
        var style = DimensionStyle(doc, "Reação cm", 0.1);
        var details = DetailType(doc, warnings);
        var (tag, single) = (TagType(doc, "viga", warnings), TagType(doc, "chamada", warnings));
        var (right, up) = (plan.RightDirection, plan.UpDirection);

        // Uma barra de cada posição, fora da peça; a quantidade só entra na etiqueta quando a posição é um conjunto só.
        void Lay(View view, IGrouping<string, Rebar> mark, XYZ at, XYZ under)
        {
            Bend(doc, view, mark.First(), details, at, warnings);
            Tag(doc, view, mark.First(), mark.Count() == 1 ? tag : single, under, TagOrientation.Horizontal, warnings);
        }

        // Planta, com a largura embaixo, a outra medida à esquerda e a distribuição de cada malha do lado livre.
        var (x, y) = (Left + PaperOf(sizeA) / 2, sheetHeight - 50 - PaperOf(sizeB) / 2);
        Place(doc, sheet, plan, middle, x, y, "1", PaperOf(sizeA) / 2, PaperOf(sizeB) / 2 + 26);
        Dimension(doc, plan, corners, faces, right, -up, 9, style, "lado a", warnings);
        Dimension(doc, plan, corners, faces, up, -right, 9, style, "lado b", warnings);
        Zones(doc, plan, corners, alongA, up, right, 10, style, warnings);
        Zones(doc, plan, corners, alongB, right, up, 10, style, warnings);
        var next = x + PaperOf(sizeA) / 2 + Between;
        foreach (var mark in Marks(loops))
        {
            var at = InPlane(plan, middle) + right * (Paper(next + PaperOf(sizeA) / 2 - x) * scale);
            Lay(plan, mark, at, at - up * (sizeB / 2 + Paper(10) * scale));
            next += PaperOf(sizeA) + Between;
        }

        // Corte na posição pedida da folha, com as barras da direção dele embaixo e as esperas ao lado; devolve o pé do desenho.
        double Section(View view, string letter, double center, double top, double size, List<Rebar> bars, bool withStarters)
        {
            var level = top - PaperOf(rise) - PaperOf(depth) / 2;
            var under = PaperOf(depth) / 2 + 12;
            foreach (var mark in Marks(bars))
            {
                under += Row / 2;
                var at = InPlane(view, middle) - XYZ.BasisZ * (Paper(under) * scale);
                Lay(view, mark, at, at - XYZ.BasisZ * (Paper(6) * scale + Extent(Axis(mark.First()), XYZ.BasisZ) / 2));
                under += Row / 2 + PaperOf(Extent(Axis(mark.First()), XYZ.BasisZ));
            }

            if (withStarters)
            {
                var side = PaperOf(size) / 2 + 24;
                foreach (var mark in Marks(starters))
                {
                    var axis = Axis(mark.First());
                    var at = InPlane(view, middle) + view.RightDirection * (Paper(side) * scale);
                    at += XYZ.BasisZ * ((axis.Min(p => p.Z) + axis.Max(p => p.Z)) / 2 - at.Z);
                    Bend(doc, view, mark.First(), details, at, warnings);
                    Tag(doc, view, mark.First(), single, at + view.RightDirection * (Paper(6) * scale), TagOrientation.Vertical, warnings);
                    side += 24;
                }

                ColumnSheet.Elevations(doc, view, corners, faces, warnings);
            }

            Dimension(doc, view, corners, faces, XYZ.BasisZ, -view.RightDirection, withStarters ? 26 : 9, style, "altura", warnings);
            Place(doc, sheet, view, middle, center, level, letter, PaperOf(size) / 2, under + 4);
            return level - under - 12;
        }

        var foot = Section(sectionA, "A", x, y - PaperOf(sizeB) / 2 - 45, sizeA, alongA, withStarters: true);
        var besides = Section(sectionB, "B", next + PaperOf(sizeB) / 2, sheetHeight - 50, sizeB, alongB, withStarters: false);
        if (next + PaperOf(sizeB) + 20 > sheetWidth || foot < 15)
            warnings.Add("O desenho passa do tamanho da folha: use um carimbo maior.");
        return new XYZ(sheet.Outline.Min.U + Paper(next), sheet.Outline.Min.V + Paper(besides - 10), 0);
    }

    private static List<IGrouping<string, Rebar>> Marks(List<Rebar> rebars) => rebars.GroupBy(MarkOf).OrderBy(g => g.Key, StringComparer.Ordinal).ToList();

    private static bool Parallel(Rebar rebar, XYZ direction)
    {
        var longest = rebar.GetTransformedCenterlineCurves(false, true, true, MultiplanarOption.IncludeOnlyPlanarCurves, 0).MaxBy(c => c.Length)!;
        return Math.Abs((longest.GetEndPoint(1) - longest.GetEndPoint(0)).Normalize().DotProduct(direction)) > 0.99;
    }
}
