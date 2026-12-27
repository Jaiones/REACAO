using Autodesk.Revit.DB;
using Autodesk.Revit.DB.Structure;
using Reacao.Interop.Revit;
using static Reacao.Revit.RebarSheet;

namespace Reacao.Revit;

/// <summary>
/// Folha de um lance de pilar já armado (ADR 0180, 10.1f), toda com elementos do Revit ligados ao modelo, para acompanhar
/// a armadura sem o add-in: vistas da montagem (seção em 1:20, Vista H e Vista B em 1:25), detalhe de dobra e etiqueta de
/// cada posição, anotação das faixas de estribo, cotas e cotas de nível. Nada é linha ou texto solto (regra do João).
/// </summary>
public static class ColumnSheet
{
    private const int ElevationScale = 25;

    /// <summary>Número gravado no pilar pelo Reação; nulo se o elemento não é pilar ou não veio dele.</summary>
    internal static int? NumberOf(Element element) =>
        element is FamilyInstance { StructuralType: StructuralType.Column } && !ModelReader.IsPedestal(element) ? BarNumbers.Of(element) : null;

    /// <summary>Cria a folha do pilar de número <paramref name="bar"/>; abre as próprias transações e, se algo falhar, desfaz todas.</summary>
    /// <param name="titleBlock">Nome do tipo ou da família do carimbo; sem ele, o mais usado nas folhas do projeto.</param>
    /// <returns>A folha e o que ficou para conferir.</returns>
    public static (ViewSheet Sheet, IReadOnlyList<string> Warnings) Create(Document doc, int bar, string number, string titleBlock = "") =>
        PieceSheets.CreateOne(doc, Kind(doc), bar, number, titleBlock);

    internal static PieceSheets.Kind Kind(Document doc) => new("P", "O pilar", "do pilar", "dos pilares",
        (sheet, area, assembly, bar, column, rebars, warnings) => Draw(doc, sheet, area, assembly, bar, column, rebars, warnings));

    private static void Draw(Document doc, ViewSheet sheet, RevitSheetArea area, ElementId assembly, int bar, Element column, List<Rebar> rebars, List<string> warnings)
    {
        var faces = Faces(column);
        var edges = WholeCorners(column);
        // Com vigas unidas no topo, as arestas param no fundo delas, mas a face de cima continua lá.
        List<XYZ> corners = [.. edges, .. faces.Where(f => Math.Abs(f.Normal.Z) > 0.9999).Select(f => f.Origin.Z).Distinct().SelectMany(z => edges.Select(p => new XYZ(p.X, p.Y, z)))];
        var (bottom, top) = (corners.Min(p => p.Z), corners.Max(p => p.Z));
        var transverse = rebars.Where(IsTransverse).ToList();
        var longitudinal = rebars.Except(transverse).ToList();
        var ends = longitudinal.SelectMany(r => Axis(r)).ToList();
        var rise = Math.Max(0, ends.Select(p => p.Z).DefaultIfEmpty(top).Max() - top);

        var tall = ScaleFor(top - bottom + rise, area.Height - 80, ElevationScale, 50, 75, 100);
        var name = $"Pilar {bar}";
        // Nas elevações o nível baixo desenha cada vergalhão como uma linha; na seção o fino mostra a bitola.
        var sideH = Detail(doc, assembly, AssemblyDetailViewOrientation.ElevationRight, name, "Vista H", tall, ViewDetailLevel.Coarse, column, rebars, [.. corners, .. ends]);
        var sideB = Detail(doc, assembly, AssemblyDetailViewOrientation.ElevationFront, name, "Vista B", tall, ViewDetailLevel.Coarse, column, rebars, [.. corners, .. ends]);
        Approach(doc, sideH, corners, 18, warnings);
        Approach(doc, sideB, corners, 30, warnings);
        // Só há elementos da montagem na vista: a folga do recorte serve às marcas das Vistas H e B.
        const double SectionMargin = 32;
        var size = Math.Max(Extent(corners, XYZ.BasisX), Extent(corners, XYZ.BasisY));
        var section = Detail(doc, assembly, AssemblyDetailViewOrientation.HorizontalDetail, name, "Seção", ScaleFor(size, 120, SectionScale, 25, 50), ViewDetailLevel.Fine,
            column, rebars, corners, SectionMargin);
        // A seção leva o título do pilar.
        section.get_Parameter(BuiltInParameter.VIEW_DESCRIPTION)?.Set($"P{bar}");
        foreach (var view in new[] { sideH, sideB })
        {
            // Só a seção mostra onde ficam as Vistas H e B.
            var marks = new ElementId(BuiltInCategory.OST_Sections);
            if (view.CanCategoryBeHidden(marks))
                view.SetCategoryHidden(marks, true);
        }

        doc.Regenerate();

        const double Left = 30;
        double PaperOf(double feet, View view) => Millimeters(feet) / view.Scale;
        double Width(View view) => PaperOf(Extent(corners, view.RightDirection), view);
        var up = area.Height - 35 - PaperOf(rise, sideH);
        var down = up - PaperOf(top - bottom, sideH);
        var style = DimensionStyle(doc, "Reação cm", 0.1);
        var details = DetailType(doc, warnings);
        var tag = TagType(doc, "chamada", warnings);

        // Seção com as cotas em cima e à esquerda; embaixo, o detalhe de dobra de cada estribo e grampo.
        var (wide, high) = (Width(section), PaperOf(Extent(corners, section.UpDirection), section));
        var x = Left + 14 + Math.Max(wide, ShapeColumn) / 2;
        Place(doc, sheet, area, section, Middle(corners), x, up - 30 - high / 2, $"P{bar}", wide / 2, high / 2 + SectionMargin + 13);
        Dimension(doc, section, column, corners, faces, section.RightDirection, section.UpDirection, 7, style, "largura", warnings);
        Dimension(doc, section, column, corners, faces, section.UpDirection, -section.RightDirection, 7, style, "comprimento", warnings);
        var (next, under) = (x + Math.Max(wide / 2 + SectionMargin, ShapeColumn / 2) + 2, high / 2 + SectionMargin + 10);
        foreach (var shape in transverse.GroupBy(MarkOf).OrderBy(g => IsTie(g.First())).ThenBy(g => g.Key, StringComparer.Ordinal))
        {
            var axis = Axis(shape.First());
            var half1 = PaperOf(Extent(axis, section.UpDirection), section) / 2;
            var at = InPlane(section, Middle(corners)) - section.UpDirection * (Paper(under + half1) * section.Scale);
            Bend(doc, section, shape.First(), details, at, warnings);
            Tag(doc, section, shape.First(), tag, at - section.UpDirection * (Paper(half1 + 10) * section.Scale), TagOrientation.Horizontal, warnings);
            under += 2 * half1 + 22;
        }

        // Vista H com os níveis à esquerda e as barras longitudinais à direita; Vista B com as faixas de estribo.
        var half = Width(sideH) / 2;
        var center = next + 30 + half;
        var foot = Middle(corners) is var m ? new XYZ(m.X, m.Y, bottom) : XYZ.Zero;
        var placeH = Place(doc, sheet, area, sideH, foot, center, down, $"H{bar}", half + 3, 16);
        Elevations(doc, sideH, corners, column, warnings);
        // Fora do concreto e do gancho que passa dele.
        var hooks = longitudinal.SelectMany(r => r.GetTransformedCenterlineCurves(false, false, true, MultiplanarOption.IncludeOnlyPlanarCurves, 0)).SelectMany(c => c.Tessellate())
            .Select(p => PaperOf((p - Middle(corners)).DotProduct(sideH.RightDirection), sideH));
        next = hooks.Append(half).Max() + 14;
        foreach (var group in longitudinal.GroupBy(MarkOf).OrderBy(g => g.Key, StringComparer.Ordinal))
        {
            var axis = Axis(group.First());
            var at = InPlane(sideH, Middle(corners)) + sideH.RightDirection * (Paper(next) * sideH.Scale);
            at = new XYZ(at.X, at.Y, (axis.Min(p => p.Z) + axis.Max(p => p.Z)) / 2);
            Bend(doc, sideH, group.First(), details, at, warnings);
            // O comprimento do trecho sai de um lado ou do outro da barra, conforme a dobra.
            Tag(doc, sideH, group.First(), tag, at + sideH.RightDirection * (Paper(8) * sideH.Scale), TagOrientation.Vertical, warnings);
            next += 16;
        }

        // Os dois títulos ficam na mesma linha: o da H, com o balão, precisa de uns 50 mm.
        next = Math.Max(next, 55 - half);
        half = Width(sideB) / 2;
        center += next + half;
        var placeB = Place(doc, sheet, area, sideB, foot, center, down, $"B{bar}", half + 3, 16);
        Zones(doc, sideB, corners, transverse.Where(r => !IsTie(r)).ToList(), XYZ.BasisZ, sideB.RightDirection, 8, style, warnings);
        Dimension(doc, sideB, column, corners, faces, XYZ.BasisZ, sideB.RightDirection, 24, style, "altura", warnings);
        // Na vista de montagem só há a montagem: sem recorte ela cresce sozinha com o pilar, e a cota de altura não some.
        (sideH.CropBoxActive, sideB.CropBoxActive) = (false, false);
        doc.Regenerate();
        placeH();
        placeB();
    }

    /// <summary>Cota de nível nativa na base e no topo do concreto, à esquerda da vista.</summary>
    internal static void Elevations(Document doc, View view, List<XYZ> corners, Element host, List<string> warnings)
    {
        using var options = new Options { ComputeReferences = true, DetailLevel = ViewDetailLevel.Fine };
        // O ponto da cota tem de cair na própria face, que as vigas recortam: vale o meio do triângulo dela mais à esquerda.
        var flat = Solids(host, options).SelectMany(s => s.Solid.Faces.OfType<PlanarFace>().Where(f => f.Reference is not null && Math.Abs(s.At.OfVector(f.FaceNormal).Z) > 0.9999).Select(f =>
        {
            using var mesh = f.Triangulate();
            var inside = Enumerable.Range(0, mesh.NumTriangles).Select(mesh.get_Triangle).Select(t => s.At.OfPoint((t.get_Vertex(0) + t.get_Vertex(1) + t.get_Vertex(2)) / 3))
                .MinBy(p => p.DotProduct(view.RightDirection))!;
            return (At: inside, f.Reference);
        })).OrderBy(f => f.At.Z).ToList();
        // A laje e as vigas unidas ao pilar podem levar as faces das pontas: sobram as arestas ou, sem elas, um plano de referência.
        var levels = flat.Count > 1 && host is not FamilyInstance { StructuralType: Autodesk.Revit.DB.Structure.StructuralType.Column } ? [flat[0].At.Z, flat[^1].At.Z]
            : new List<double> { corners.Min(p => p.Z), corners.Max(p => p.Z) };
        var guides = Guides(doc, view, Middle(corners), XYZ.BasisZ, view.RightDirection, levels);
        doc.Regenerate();
        var edges = Edges(host).Where(e => Math.Abs(e.Direction.Z) < 1e-4).ToList();
        XYZ Left(List<XYZ> points, double millimeters) => Middle(points) - view.RightDirection * (Extent(points, view.RightDirection) / 2 + Paper(millimeters) * view.Scale);
        foreach (var (z, plane) in guides)
        {
            bool Here(XYZ at) => Math.Abs(at.Z - z) < ModelReader.ToFeet(0.001);
            var middle = Middle(corners);
            var candidates = flat.Where(f => Here(f.At)).Concat(edges.Where(e => Here(e.At)).Select(e => (e.At, e.Reference)).Take(4))
                .Append((InPlane(view, new XYZ(middle.X, middle.Y, z)), ((ReferencePlane)doc.GetElement(plane)).GetReference()));
            // O Revit escreve do fim da chamada para o pilar: 18 mm deixam o texto fora dele.
            var outside = Left(corners, 17.5);
            var end = new XYZ(outside.X, outside.Y, z);
            List<string> refused = [];
            var onPlane = false;
            var used = candidates.Any(face =>
            {
                refused.Clear();
                Try(refused, $"Cota de nível em {view.Name}", () =>
                {
                    var spot = doc.Create.NewSpotElevation(view, face.Item2, face.Item1, end, end, face.Item1, true);
                    spot.ChangeTypeId(LevelStyle(doc, spot.GetTypeId()));
                });
                onPlane = face.Item2.ElementId == plane;
                return refused.Count == 0;
            });
            if (!used)
                warnings.AddRange(refused);
            if (!used || !onPlane)
                doc.Delete(plane);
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
    internal static void Approach(Document doc, View view, List<XYZ> corners, double away, List<string> warnings) =>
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
}
