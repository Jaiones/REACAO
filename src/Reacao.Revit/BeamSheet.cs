using Autodesk.Revit.DB;
using Autodesk.Revit.DB.Structure;
using static Reacao.Revit.RebarSheet;

namespace Reacao.Revit;

/// <summary>
/// Folha de um vão de viga já armado (ADR 0180, 10.1f), pela mesma regra da do pilar e no arranjo que o João escolheu: elevação
/// em 1:50 com as barras de cima destacadas acima dela e as de baixo, abaixo; faixas de estribo cotadas; à direita, a seção no
/// meio do vão em 1:25 com o estribo embaixo; e a tabela de ferros.
/// </summary>
public static class BeamSheet
{
    /// <summary>Papel (mm) entre uma barra destacada e a seguinte, com a etiqueta e os ganchos.</summary>
    private const double Row = 14;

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

        var scale = ScaleFor(Extent(corners, along), sheetWidth - 2 * Left - 80, 50, 75, 100);
        var side = Facing("Elevação", scale, ViewDetailLevel.Coarse, [.. corners, .. ends], 1, v => Math.Abs(v.RightDirection.DotProduct(along)) > 0.99,
            AssemblyDetailViewOrientation.ElevationFront, AssemblyDetailViewOrientation.ElevationRight);
        side.get_Parameter(BuiltInParameter.VIEW_DESCRIPTION)?.Set($"V{bar}");
        along = side.RightDirection;
        var section = Facing("Seção A-A", ScaleFor(Extent(corners, XYZ.BasisZ), 100, 25, 50), ViewDetailLevel.Fine, corners, SectionMargin,
            v => Math.Abs(v.ViewDirection.DotProduct(along)) > 0.99, AssemblyDetailViewOrientation.DetailSectionA, AssemblyDetailViewOrientation.DetailSectionB);
        var cut = new ElementId(BuiltInCategory.OST_Sections);
        if (section.CanCategoryBeHidden(cut))
            section.SetCategoryHidden(cut, true);
        // Só o que passa no corte e o estribo seguinte; sem isso a seção mostra as barras e os ganchos até a ponta da viga.
        section.get_Parameter(BuiltInParameter.VIEWER_BOUND_FAR_CLIPPING)?.Set(1);
        section.get_Parameter(BuiltInParameter.VIEWER_BOUND_OFFSET_FAR)?.Set(ModelReader.ToFeet(0.20));
        // Na elevação, só o primeiro e o último estribo de cada faixa: a cota da faixa sai de um ao outro, e não de um em um.
        foreach (var set in stirrups.Where(r => r.CanApplyPresentationMode(side)))
            set.SetPresentationMode(side, RebarPresentationMode.FirstLast);
        doc.Regenerate();

        double PaperOf(double feet, View view) => Millimeters(feet) / view.Scale;
        var faces = Faces(beam);
        var style = DimensionStyle(doc, "Reação cm", 0.1);
        var details = DetailType(doc, warnings);
        var tag = TagType(doc, "viga", warnings);
        var (length, height) = (PaperOf(Extent(corners, along), side), PaperOf(Extent(corners, XYZ.BasisZ), side));

        (double From, double To) Span(Rebar rebar)
        {
            var at = Axis(rebar).Select(p => p.DotProduct(along)).ToList();
            return (at.Min(), at.Max());
        }

        // A barra mais comprida fica na linha mais longe da viga; as que não se cruzam dividem a mesma linha.
        List<List<Rebar>> Rows(List<Rebar> bars)
        {
            var (rows, gap) = (new List<List<Rebar>>(), Paper(12) * side.Scale);
            foreach (var rebar in bars.OrderByDescending(b => Span(b).To - Span(b).From))
            {
                var (from, to) = Span(rebar);
                if (rows.Find(w => w.TrueForAll(o => Span(o).To + gap < from || Span(o).From - gap > to)) is { } free)
                    free.Add(rebar);
                else
                    rows.Add([rebar]);
            }

            return rows;
        }

        var (upper, lower) = (Rows(above), Rows(below));
        var over = height / 2 + 14 + Row * Math.Max(0, upper.Count - 1);
        var (x, y) = (Left + length / 2, sheetHeight - 60 - over);
        var place = Place(doc, sheet, side, middle, x, y, "1", length / 2, -(over + 12));
        void Lay(Rebar rebar, double up)
        {
            var (from, to) = Span(rebar);
            var at = InPlane(side, middle) + along * ((from + to) / 2 - middle.DotProduct(along)) + XYZ.BasisZ * (Paper(up) * side.Scale);
            Bend(doc, side, rebar, details, at, warnings);
            // O detalhe é centrado com as pernas, e o Revit põe a medida do lado de fora da dobra: a etiqueta vai do outro lado da linha.
            var axis = Axis(rebar);
            var straight = Height(rebar) - (axis.Min(p => p.Z) + axis.Max(p => p.Z)) / 2;
            var legsUp = straight < -ModelReader.ToFeet(0.02);
            Tag(doc, side, rebar, tag, at + XYZ.BasisZ * (straight + Paper(legsUp ? 3.5 : -4.5) * side.Scale), TagOrientation.Horizontal, warnings);
        }

        for (var i = 0; i < upper.Count; i++)
            upper[i].ForEach(b => Lay(b, over - Row * i));
        // Abaixo da seta do corte.
        Dimension(doc, side, corners, faces, along, -XYZ.BasisZ, 17, style, "comprimento", warnings);
        Zones(doc, side, corners, stirrups, along, -XYZ.BasisZ, 25, style, warnings, length: true);
        // A de baixo mais comprida fecha o desenho: as linhas descem da mais curta para ela.
        for (var i = 0; i < lower.Count; i++)
            lower[i].ForEach(b => Lay(b, -(height / 2 + 43 + Row * (lower.Count - 1 - i))));
        side.CropBoxActive = false;
        doc.Regenerate();
        place();

        // À direita, a seção com as cotas e, embaixo dela, o estribo.
        var (wide, high) = (PaperOf(Extent(corners, section.RightDirection), section), PaperOf(Extent(corners, XYZ.BasisZ), section));
        var across = Left + length + 45 + wide / 2;
        var center = sheetHeight - 60 - high / 2;
        Place(doc, sheet, section, middle, across, center, "A", wide / 2, -(high / 2 + 12));
        Dimension(doc, section, corners, faces, section.RightDirection, -XYZ.BasisZ, 7, style, "largura", warnings);
        Dimension(doc, section, corners, faces, XYZ.BasisZ, -section.RightDirection, 7, style, "altura", warnings);
        var next = high / 2 + 18;
        foreach (var group in stirrups.GroupBy(MarkOf).OrderBy(g => g.Key, StringComparer.Ordinal))
        {
            // A faixa que passa no corte: o Revit só desenha a dobra de barra visível na vista.
            var shape = group.MinBy(s => Range(s, along) is var (from, to) && middle.DotProduct(along) is var at ? Math.Max(0, Math.Max(from - at, at - to)) : 0)!;
            var half = PaperOf(Extent(Axis(shape), XYZ.BasisZ), section) / 2;
            var at = InPlane(section, middle) - XYZ.BasisZ * (Paper(next + half) * section.Scale);
            Bend(doc, section, shape, details, at, warnings);
            // Com mais de uma faixa, a quantidade da etiqueta seria só a da primeira; o total está na tabela.
            Tag(doc, section, shape, group.Count() == 1 ? tag : TagType(doc, "chamada", warnings), at - XYZ.BasisZ * (Paper(half + 10) * section.Scale), TagOrientation.Horizontal, warnings);
            next += 2 * half + 24;
        }

        var under = Math.Min(y - height / 2 - 43 - Row * Math.Max(1, lower.Count), center - next);
        return new XYZ(sheet.Outline.Min.U + Paper(Left), sheet.Outline.Min.V + Paper(under - 15), 0);
    }

    /// <summary>Altura do trecho mais comprido da barra, sem contar as pernas dos ganchos.</summary>
    private static double Height(Rebar rebar)
    {
        var longest = rebar.GetTransformedCenterlineCurves(false, true, true, MultiplanarOption.IncludeOnlyPlanarCurves, 0).MaxBy(c => c.Length)!;
        return (longest.GetEndPoint(0).Z + longest.GetEndPoint(1).Z) / 2;
    }
}
