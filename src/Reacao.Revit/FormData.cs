using Autodesk.Revit.DB;
using Autodesk.Revit.DB.Structure;
using Reacao.Interop.Revit;
using static Reacao.Revit.RebarSheet;

namespace Reacao.Revit;

/// <summary>
/// O que a planta de forma mostra e o Revit não calcula: se o pilar nasce, passa ou morre no pavimento e a área de forma de cada peça. Fica
/// em parâmetros de projeto, que as tabelas leem, e no preenchimento do pilar na planta.
/// </summary>
internal static class FormData
{
    internal const string Born = "Nasce (vazio)", Passes = "Passa (hachura)", Dies = "Morre (cheio)";
    private const string FromBelow = "Vem de baixo", Hatch = "Reação pilar que passa";
    internal static readonly Guid Top = new("5b1f7c0e-92a5-4a0c-9d1b-3f6a4c7e2d10"), Base = new("a2c94d6b-0c7f-4b53-8f0d-71e5b8d3f6a4"), Area = new("e83d5a17-6f4e-4c29-b6a8-0d92c1f7b35e"),
        Section = new("4d0e9c52-71b8-4f36-8a95-c2e6b30f7d18"), Height = new("9b7a3f64-25dc-4e81-b0c9-168f5ea2d743"), Above = new("c61d2e08-4a7f-4d95-a3be-5f0b97c4182d"),
        Share = new("7e2b9d41-3c58-4fa6-9b07-d4a1c86e5f32"), Concrete = new("1f8c6a25-e07d-4b39-8d52-a93f0b7e64c1");

    internal static Color Green => new(0, 150, 60);
    internal static Color Orange => new(230, 120, 0);
    internal static Color Tan => new(255, 214, 150);

    /// <summary>O parâmetro no projeto, para as tabelas.</summary>
    internal static ElementId IdOf(Document doc, Guid parameter) => SharedParameterElement.Lookup(doc, parameter)?.Id ?? ElementId.InvalidElementId;

    /// <summary>Cria o parâmetro da parte de concreto da laje, que o recebimento grava; precisa de transação aberta.</summary>
    internal static void BindShare(Document doc) => SharedParameter.Bind(doc, Share, "Parte de concreto",
        "Concreto sobre o volume do piso: menor que 1 na laje nervurada. Gravada pelo Reação ao receber o modelo.", SpecTypeId.Number, BuiltInCategory.OST_Floors);

    /// <summary>Grava os parâmetros das peças e o preenchimento dos pilares da planta; precisa de transação aberta.</summary>
    /// <param name="all">Todos os pilares da mesma estrutura, de todos os níveis.</param>
    /// <returns>Se algum pilar nasce no pavimento.</returns>
    internal static bool Write(View view, Level level, List<FamilyInstance> beams, List<FamilyInstance> columns, List<Floor> floors, List<FamilyInstance> all, List<string> warnings)
    {
        var doc = view.Document;
        SharedParameter.Bind(doc, Top, "Topo do pilar", "Se o pilar passa ou morre no pavimento em que chega. Gravado pelo Reação na planta de forma.", SpecTypeId.String.Text, BuiltInCategory.OST_StructuralColumns);
        SharedParameter.Bind(doc, Base, "Base do pilar", "Se o pilar nasce no pavimento de que sai. Gravado pelo Reação na planta de forma.", SpecTypeId.String.Text, BuiltInCategory.OST_StructuralColumns);
        SharedParameter.Bind(doc, Area, "Área de forma", "Área de forma da peça. Gravada pelo Reação na planta de forma.", SpecTypeId.Area, BuiltInCategory.OST_StructuralColumns,
            BuiltInCategory.OST_StructuralFraming, BuiltInCategory.OST_Floors);
        SharedParameter.Bind(doc, Section, "Seção (cm)", "Largura x altura em centímetros. Gravada pelo Reação na planta de forma.", SpecTypeId.String.Text, BuiltInCategory.OST_StructuralColumns,
            BuiltInCategory.OST_StructuralFraming);
        SharedParameter.Bind(doc, Height, "Nível do topo", "Altura do topo da peça no projeto. Gravada pelo Reação na planta de forma.", SpecTypeId.Length, BuiltInCategory.OST_StructuralColumns,
            BuiltInCategory.OST_StructuralFraming, BuiltInCategory.OST_Floors);
        SharedParameter.Bind(doc, Above, "Elevação do topo", "Altura do topo da peça em relação ao nível dela. Gravada pelo Reação na planta de forma.", SpecTypeId.Length,
            BuiltInCategory.OST_StructuralColumns, BuiltInCategory.OST_StructuralFraming, BuiltInCategory.OST_Floors);

        SharedParameter.Bind(doc, Concrete, "Volume de concreto", "Volume de concreto da laje, sem os vazios da nervurada. Gravado pelo Reação na planta de forma.", SpecTypeId.Volume, BuiltInCategory.OST_Floors);

        var born = false;
        var runs = all.ToDictionary(c => c.Id, RunOf);
        foreach (var column in columns)
        {
            var (starts, ends) = RevitFormPieces.Ends(runs[column.Id], runs.Values);
            column.get_Parameter(Top)?.Set(ends ? Dies : Passes);
            column.get_Parameter(Base)?.Set(starts ? Born : FromBelow);
            var here = FormSheet.LevelOf(column)?.Id == level.Id;
            born |= !here && starts;
            using var look = Look(doc, here ? ends ? Dies : Passes : Born);
            view.SetElementOverrides(column.Id, look);
            // O plano da planta corta o lance de cima, que cobre o que chega.
            foreach (var next in runs.Where(r => here && RevitFormPieces.Follows(r.Value, runs[column.Id])))
                view.SetElementOverrides(next.Key, look);
        }

        beams.ForEach(b => Whole(doc, b, warnings));
        doc.Regenerate();
        var sides = floors.SelectMany(SidesOf).ToList();
        foreach (var piece in columns.Concat<Element>(floors.Where(IsCast)))
            piece.get_Parameter(Area)?.Set(FormOf(piece));
        var unknown = new List<string>();
        foreach (var floor in floors)
        {
            // O piso desenhado no Revit não tem a parte gravada: a maciça é toda de concreto.
            var share = floor.get_Parameter(Share) is { HasValue: true } written ? written.AsDouble() : IsCast(floor) ? 1 : 0;
            if (share == 0)
                unknown.Add(floor.get_Parameter(BuiltInParameter.ALL_MODEL_MARK)?.AsString() ?? floor.Name);
            floor.get_Parameter(Concrete)?.Set(share * (floor.get_Parameter(BuiltInParameter.HOST_VOLUME_COMPUTED)?.AsDouble() ?? 0));
        }

        if (unknown.Count > 0)
            warnings.Add($"Volume de concreto sai zero na tabela de lajes: {string.Join(", ", unknown)}. O modelo não diz quanto da laje aliviada é concreto; confira pelo fabricante.");
        var whole = all.ConvertAll(Original);
        foreach (var beam in beams)
            beam.get_Parameter(Area)?.Set(FormOf(beam) - Covered(beam, sides) - Resting(beam, whole));
        foreach (var bar in columns.Concat(beams))
        {
            var section = RevitFormPieces.SectionText(ModelReader.SectionOf(bar.Symbol)) ?? bar.Symbol.Name;
            bar.get_Parameter(Section)?.Set(section);
            MarkType(bar);
        }

        foreach (var piece in columns.Concat<Element>(beams).Concat(floors))
        {
            var above = AboveLevel(piece, level);
            piece.get_Parameter(Above)?.Set(above);
            piece.get_Parameter(Height)?.Set(level.Elevation + above);
        }

        return born;
    }

    /// <summary>Seção na marca de tipo, que a etiqueta lê porque qualquer família tem; a que o projetista já deu fica.</summary>
    internal static void MarkType(FamilyInstance bar)
    {
        if (bar.Symbol.get_Parameter(BuiltInParameter.ALL_MODEL_TYPE_MARK) is { IsReadOnly: false } mark && string.IsNullOrWhiteSpace(mark.AsString()))
            mark.Set(RevitFormPieces.SectionText(ModelReader.SectionOf(bar.Symbol)) ?? bar.Symbol.Name);
    }

    /// <summary>Do nível ao topo da peça inteira, sem o recorte das unidas a ela; no pilar que nasce no nível, ao pé dele.</summary>
    private static double AboveLevel(Element piece, Level level) => piece switch
    {
        Floor floor => floor.get_Parameter(BuiltInParameter.FLOOR_HEIGHTABOVELEVEL_PARAM).AsDouble(),
        FamilyInstance { StructuralType: StructuralType.Column } column => column.get_Parameter(FormSheet.LevelOf(column)?.Id == level.Id
            ? BuiltInParameter.FAMILY_TOP_LEVEL_OFFSET_PARAM : BuiltInParameter.FAMILY_BASE_LEVEL_OFFSET_PARAM)?.AsDouble() ?? 0,
        FamilyInstance beam when ModelReader.EndsOf(beam) is var (from, to) => WholeCorners(beam, (to - from).Normalize()).Max(p => p.Z) - level.ProjectElevation,
        _ => Corners(piece).Max(p => p.Z) - level.ProjectElevation,
    };

    internal static RevitColumnRun RunOf(FamilyInstance column)
    {
        using var box = column.get_BoundingBox(null);
        double At(double feet) => ModelReader.ToMeters(feet);
        // O pilar inclinado vai com o retângulo em volta dele, que cobre os dois pés.
        return new(new(At(box.Min.X), At(box.Min.Y), At(box.Max.X - box.Min.X), At(box.Max.Y - box.Min.Y)), At(box.Min.Z), At(box.Max.Z));
    }

    /// <summary>Cores das peças na planta e no corte, como na folha do João: a viga de contorno vermelho e fundo claro, o pilar de contorno laranja grosso.</summary>
    internal static void Paint(View view)
    {
        var solid = PatternOf(view.Document, true);
        using Color red = new(200, 0, 0), tan = Tan, orange = Orange;
        using OverrideGraphicSettings beam = new(), column = new(), floor = new();
        // A laje transparente deixa as vigas em linha cheia embaixo dela, e sai lisa, sem o desenho do concreto; no corte, da cor da viga.
        view.SetCategoryOverrides(new ElementId(BuiltInCategory.OST_Floors), floor.SetSurfaceTransparency(view is ViewPlan ? 100 : 0).SetSurfaceForegroundPatternVisible(false).SetSurfaceBackgroundPatternVisible(false)
            .SetCutForegroundPatternId(solid).SetCutForegroundPatternColor(tan));
        view.SetCategoryOverrides(new ElementId(BuiltInCategory.OST_StructuralFraming), beam.SetProjectionLineColor(red).SetCutLineColor(red).SetProjectionLineWeight(3).SetCutLineWeight(4)
            .SetSurfaceForegroundPatternId(solid).SetSurfaceForegroundPatternColor(tan).SetCutForegroundPatternId(solid).SetCutForegroundPatternColor(tan));
        view.SetCategoryOverrides(new ElementId(BuiltInCategory.OST_StructuralColumns), Outline(column, orange));
    }

    private static OverrideGraphicSettings Outline(OverrideGraphicSettings look, Color color) =>
        look.SetProjectionLineColor(color).SetCutLineColor(color).SetProjectionLineWeight(6).SetCutLineWeight(6);

    /// <summary>Preenchimento da legenda do João: cheio no que morre, hachura no que passa; o que nasce fica vazio.</summary>
    private static OverrideGraphicSettings Look(Document doc, string state)
    {
        using var orange = Orange;
        var look = Outline(new OverrideGraphicSettings(), orange);
        if (state == Born)
            return look.SetCutForegroundPatternVisible(false).SetCutBackgroundPatternVisible(false).SetSurfaceForegroundPatternVisible(false).SetSurfaceBackgroundPatternVisible(false);
        using var color = state == Dies ? Green : Orange;
        var pattern = PatternOf(doc, state == Dies);
        // O fundo branco da hachura cobre as linhas da viga que passa embaixo dela na folha.
        using var white = new Color(255, 255, 255);
        var solid = PatternOf(doc, true);
        return look.SetCutForegroundPatternId(pattern).SetCutForegroundPatternColor(color).SetSurfaceForegroundPatternId(pattern).SetSurfaceForegroundPatternColor(color)
            .SetCutBackgroundPatternId(solid).SetCutBackgroundPatternColor(white).SetSurfaceBackgroundPatternId(solid).SetSurfaceBackgroundPatternColor(white);
    }

    private static ElementId PatternOf(Document doc, bool solid)
    {
        using var collector = new FilteredElementCollector(doc);
        var ready = collector.OfClass(typeof(FillPatternElement)).Cast<FillPatternElement>().FirstOrDefault(p => solid ? p.GetFillPattern().IsSolidFill : p.Name == Hatch);
        if (ready is not null)
            return ready.Id;
        if (solid)
            throw new InvalidOperationException("o projeto não tem o preenchimento sólido");
        using var pattern = new FillPattern(Hatch, FillPatternTarget.Drafting, FillPatternHostOrientation.ToView, Math.PI / 4, Paper(1));
        return FillPatternElement.Create(doc, pattern).Id;
    }

    /// <summary>Laje moldada no local de uma camada: a de camadas é a treliçada, a nervurada ou a steel deck, que não leva forma no fundo todo.</summary>
    internal static bool IsCast(Floor floor) => floor.FloorType.GetCompoundStructure() is not { LayerCount: > 1 }
        && !new[] { "treli", "nervur", "alveolar", "deck", "pré" }.Any(w => floor.FloorType.Name.Contains(w, StringComparison.OrdinalIgnoreCase));

    /// <summary>Faces que levam forma, em pés quadrados: os lados e o fundo da viga, sem as pontas; os lados do pilar; o fundo da laje.</summary>
    private static double FormOf(Element piece)
    {
        var ends = piece is FamilyInstance { StructuralType: StructuralType.Beam } beam && ModelReader.EndsOf(beam) is var (from, to) ? (to - from).Normalize() : null;
        using var options = new Options { DetailLevel = ViewDetailLevel.Fine };
        var total = 0.0;
        foreach (var (solid, at) in Solids(piece, options))
        {
            foreach (var face in solid.Faces.Cast<Face>())
            {
                using var middle = face.GetBoundingBox();
                var normal = at.OfVector(face.ComputeNormal((middle.Min + middle.Max) / 2));
                var counts = piece switch
                {
                    Floor => normal.Z < -0.9,
                    FamilyInstance { StructuralType: StructuralType.Column } => Math.Abs(normal.Z) < 0.7,
                    _ => normal.Z < 0.1 && (ends is null || Math.Abs(normal.DotProduct(ends)) < 0.7),
                };
                if (counts)
                    total += face.Area;
            }
        }

        return total;
    }

    private static List<XYZ> PointsOf(Face face, Transform at) => [.. face.GetEdgesAsCurveLoops().SelectMany(l => l).SelectMany(c => c.Tessellate()).Select(at.OfPoint)];

    private static double Common(List<XYZ> a, List<XYZ> b, XYZ axis) =>
        Math.Max(0, Math.Min(a.Max(p => p.DotProduct(axis)), b.Max(p => p.DotProduct(axis))) - Math.Max(a.Min(p => p.DotProduct(axis)), b.Min(p => p.DotProduct(axis))));

    /// <summary>Cantos do pilar sem os recortes da junção: a viga unida baixa o topo dele, e nem sempre desce até lá.</summary>
    private static List<XYZ> Original(FamilyInstance column)
    {
        using var options = new Options { DetailLevel = ViewDetailLevel.Fine };
        return [.. Solids(column.GetOriginalGeometry(options), column.GetTransform()).SelectMany(s => s.Solid.Edges.Cast<Edge>().SelectMany(e => e.Tessellate()).Select(s.At.OfPoint))];
    }

    /// <summary>Área em planta da viga em cima dos pilares que terminam na altura dela. O que a atravessa já recorta o fundo.</summary>
    private static double Resting(FamilyInstance beam, List<List<XYZ>> columns)
    {
        if (ModelReader.EndsOf(beam) is not var (from, to))
            return 0;
        var (along, slack) = (new XYZ(to.X - from.X, to.Y - from.Y, 0).Normalize(), ModelReader.ToFeet(0.002));
        var points = Corners(beam);
        var (low, high) = (points.Min(p => p.Z), points.Max(p => p.Z));
        return columns.Where(c => c.Count > 0 && c.Min(p => p.Z) < low && c.Max(p => p.Z) is var top && top > low - slack && top < high - slack)
            .Sum(c => Common(points, c, along) * Common(points, c, along.CrossProduct(XYZ.BasisZ)));
    }

    /// <summary>Vértices e área de cada lado em pé da laje, com a direção para fora dela.</summary>
    private static List<(XYZ Normal, List<XYZ> Points, double Area)> SidesOf(Floor floor)
    {
        using var options = new Options { DetailLevel = ViewDetailLevel.Fine };
        return [.. Solids(floor, options).SelectMany(s => s.Solid.Faces.OfType<PlanarFace>().Select(f => (s.At.OfVector(f.FaceNormal), PointsOf(f, s.At), f.Area)))
            .Where(f => Math.Abs(f.Item1.Z) < 0.1)];
    }

    /// <summary>Área do lado da viga em que a laje encosta, que não leva forma. Com a viga inteira na junção, a laje para na face dela.</summary>
    private static double Covered(FamilyInstance beam, List<(XYZ Normal, List<XYZ> Points, double Area)> sides)
    {
        if (ModelReader.EndsOf(beam) is not var (from, to))
            return 0;
        var along = new XYZ(to.X - from.X, to.Y - from.Y, 0).Normalize();
        var corners = Corners(beam);
        return sides.Where(s => Math.Abs(s.Normal.DotProduct(along)) < 0.01 && Math.Abs(s.Points[0].DotProduct(s.Normal) - corners.Min(p => p.DotProduct(s.Normal))) < ModelReader.ToFeet(0.002))
            // Onde outra viga cruza, a face da laje falha: vale a área dela, e não o retângulo.
            .Sum(s => Math.Min(s.Area, Common(s.Points, corners, along) * Common(s.Points, corners, XYZ.BasisZ)));
    }
}
