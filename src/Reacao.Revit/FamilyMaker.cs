using System.IO;
using Autodesk.Revit.DB;
using Autodesk.Revit.DB.Structure;
using Autodesk.Revit.DB.Structure.StructuralSections;
using Reacao.Interop.Revit;

namespace Reacao.Revit;

/// <summary>
/// Família de quadro estrutural pelo contorno da seção, para o perfil que nenhuma família do template faz (dois Ue costas com costas). Sai do modelo
/// de família de vigas do próprio Revit: a extrusão dele é trocada pela da seção, com as pontas presas nos mesmos planos.
/// </summary>
internal static class FamilyMaker
{
    /// <summary>O modelo de família de vigas e contraventamentos deste Revit; o nome segue o idioma da instalação.</summary>
    public static string? Template(Document doc) => Template(doc, ["*vigas e contraventamentos*.rft", "*beams and braces*.rft"]);

    /// <summary>O primeiro modelo de família com um destes nomes, de preferência o métrico e o de nome mais curto: "adaptativo" e "com base em padrão" não aceitam extrusão.</summary>
    internal static string? Template(Document doc, string[] names)
    {
        var root = doc.Application.FamilyTemplatePath;
        if (!Directory.Exists(root))
            return null;
        var options = new EnumerationOptions { IgnoreInaccessible = true, RecurseSubdirectories = true, MaxRecursionDepth = 3 };
        return names.SelectMany(p => Directory.EnumerateFiles(root, p, options))
            .OrderBy(f => !Path.GetFileName(f).Contains("métric", StringComparison.OrdinalIgnoreCase) && !Path.GetFileName(f).Contains("metric", StringComparison.OrdinalIgnoreCase))
            .ThenBy(f => Path.GetFileName(f).Length)
            .FirstOrDefault();
    }

    /// <summary>Cria a família e a carrega no projeto, que não pode ter transação aberta.</summary>
    public static void Load(Document doc, RevitSection section)
    {
        var family = doc.Application.NewFamilyDocument(Template(doc) ?? throw new InvalidDataException("Este Revit não tem o modelo de família de vigas e contraventamentos."));
        try
        {
            using (var transaction = new Transaction(family, "Seção do Reação"))
            {
                transaction.Start();
                Draw(family, section);
                if (transaction.Commit() != TransactionStatus.Committed)
                    throw new InvalidOperationException($"O Revit não aceitou a família da seção {section.Name}.");
            }

            Into(doc, family, $"Reação - {FileName(section.Name)}");
        }
        finally
        {
            family.Close(false);
        }
    }

    /// <summary>O arquivo de família nas pastas de biblioteca deste Revit; nulo se a biblioteca não foi instalada.</summary>
    internal static string? InLibrary(Document doc, params string[] files)
    {
        var options = new EnumerationOptions { IgnoreInaccessible = true, RecurseSubdirectories = true, MaxRecursionDepth = 3 };
        return doc.Application.GetLibraryPaths().Values.Where(Directory.Exists)
            .SelectMany(folder => files.SelectMany(file => Directory.EnumerateFiles(folder, file, options))).FirstOrDefault();
    }

    /// <summary>Carrega no projeto a família aberta; o nome dela é o do arquivo.</summary>
    internal static void Into(Document doc, Document family, string name)
    {
        var folder = Directory.CreateTempSubdirectory("reacao");
        var file = Path.Combine(folder.FullName, $"{name}.rfa");
        family.SaveAs(file);
        Load(doc, file);
    }

    /// <summary>Carrega no projeto a família do arquivo; o projeto não pode ter transação aberta.</summary>
    internal static void Load(Document doc, string file)
    {
        using var transaction = new Transaction(doc, "Família do Reação");
        transaction.Start();
        if (!doc.LoadFamily(file))
            throw new InvalidOperationException($"O Revit não carregou a família {Path.GetFileNameWithoutExtension(file)}.");
        transaction.Commit();
    }

    private static void Draw(Document family, RevitSection section)
    {
        using var collector = new FilteredElementCollector(family);
        var old = collector.OfClass(typeof(Extrusion)).Cast<Extrusion>().Where(e => e.IsSolid).ToList();
        if (old.Count == 0)
            throw new InvalidOperationException("O modelo de família de vigas do Revit veio sem a extrusão de exemplo.");
        var box = old[0].get_BoundingBox(null);
        var (left, right) = (box.Min.X, box.Max.X);
        using var planes = new FilteredElementCollector(family);
        var ends = planes.OfClass(typeof(ReferencePlane)).Cast<ReferencePlane>().Where(p => Math.Abs(p.Normal.X) > 0.999).ToList();
        ReferencePlane At(double x) => ends.Find(p => Math.Abs(p.BubbleEnd.X - x) < 1e-6)
            ?? throw new InvalidOperationException("O modelo de família de vigas do Revit não tem os planos das pontas da barra.");
        var (first, last) = (At(left), At(right));
        using var views = new FilteredElementCollector(family);
        var plan = views.OfClass(typeof(ViewPlan)).Cast<ViewPlan>().First(v => !v.IsTemplate);
        family.Delete(old.ConvertAll(e => e.Id));

        var manager = family.FamilyManager;
        manager.NewType(section.Name);
        family.OwnerFamily.get_Parameter(BuiltInParameter.FAMILY_STRUCT_MATERIAL_TYPE)?.Set((int)StructuralMaterialType.Steel);
        using var plane = Plane.CreateByNormalAndOrigin(XYZ.BasisX, new XYZ(left, 0, 0));
        using var sketch = SketchPlane.Create(family, plane);
        var solids = new List<Extrusion>();
        var joined = RevitContour.Join(section.Contour);
        foreach (var loop in joined)
        {
            using var profile = new CurveArrArray();
            using var curves = Closed(loop, left, family.Application.ShortCurveTolerance);
            profile.Append(curves);

            // Furo (laço no sentido horário) é uma extrusão de vazio.
            var solid = family.FamilyCreate.NewExtrusion(!IsHole(loop), profile, sketch, right - left);
            family.Regenerate();
            foreach (var (x, end) in new[] { (left, first), (right, last) })
                family.FamilyCreate.NewAlignment(plan, end.GetReference(), FaceAt(solid, x));
            solids.Add(solid);
        }

        family.Regenerate();
        if (section.Contour.Count == 2 && joined.Count == 1)
            Attempt(() => AsI(family, section, RevitContour.IShape(joined[0])));
        if (manager.get_Parameter(BuiltInParameter.STRUCTURAL_MATERIAL_PARAM) is not { } material)
            return;
        // O tipo novo nasce sem material, e o Revit não liga o do sólido a um parâmetro vazio. Se ainda recusar, a barra só perde a cor do material: o
        // material estrutural dela vai na instância.
        using var materials = new FilteredElementCollector(family);
        if (materials.OfClass(typeof(Material)).FirstElementId() is { } any && any != ElementId.InvalidElementId)
            Attempt(() => manager.Set(material, any));
        foreach (var solid in solids)
            Attempt(() => manager.AssociateElementParameterToFamilyParameter(solid.get_Parameter(BuiltInParameter.MATERIAL_ID_PARAM), material));

        void Attempt(Action change)
        {
            using var attempt = new SubTransaction(family);
            attempt.Start();
            try
            {
                change();
                family.Regenerate();
                attempt.Commit();
            }
            catch (Exception e) when (e is InvalidOperationException or Autodesk.Revit.Exceptions.ApplicationException)
            {
                attempt.RollBack();
            }
        }
    }

    /// <summary>Peso específico do aço (kN/m³).</summary>
    private const double SteelWeight = 77;

    /// <summary>Diz ao Revit que a seção é um I, com as medidas dela: sem a forma da seção ele não põe ligação na barra ("formato do elemento conectado desconhecido"), nem com medida faltando ("parâmetros StructuralSection incompletos").</summary>
    private static void AsI(Document family, RevitSection section, RevitIShape shape)
    {
        family.OwnerFamily.StructuralSectionShape = StructuralSectionShape.IParallelFlange;
        family.Regenerate();
        var manager = family.FamilyManager;
        void Set(BuiltInParameter id, double value, ForgeTypeId unit)
        {
            if (manager.get_Parameter(id) is { IsReadOnly: false, IsDeterminedByFormula: false } p)
                manager.Set(p, UnitUtils.ConvertToInternalUnits(value, unit));
        }

        Set(BuiltInParameter.STRUCTURAL_SECTION_COMMON_HEIGHT, section.Height, UnitTypeId.Meters);
        Set(BuiltInParameter.STRUCTURAL_SECTION_COMMON_WIDTH, section.Width, UnitTypeId.Meters);
        Set(BuiltInParameter.STRUCTURAL_SECTION_ISHAPE_FLANGETHICKNESS, shape.Flange, UnitTypeId.Meters);
        Set(BuiltInParameter.STRUCTURAL_SECTION_ISHAPE_WEBTHICKNESS, shape.Web, UnitTypeId.Meters);
        Set(BuiltInParameter.STRUCTURAL_SECTION_COMMON_CENTROID_HORIZ, section.Width / 2, UnitTypeId.Meters);
        Set(BuiltInParameter.STRUCTURAL_SECTION_COMMON_CENTROID_VERTICAL, section.Height / 2, UnitTypeId.Meters);
        Set(BuiltInParameter.STRUCTURAL_SECTION_AREA, section.Area, UnitTypeId.SquareMeters);
        Set(BuiltInParameter.STRUCTURAL_SECTION_COMMON_MOMENT_OF_INERTIA_STRONG_AXIS, section.StrongInertia, UnitTypeId.MetersToTheFourthPower);
        Set(BuiltInParameter.STRUCTURAL_SECTION_COMMON_MOMENT_OF_INERTIA_WEAK_AXIS, section.WeakInertia, UnitTypeId.MetersToTheFourthPower);
        Set(BuiltInParameter.STRUCTURAL_SECTION_COMMON_TORSIONAL_MOMENT_OF_INERTIA, section.Torsion, UnitTypeId.MetersToTheFourthPower);
        Set(BuiltInParameter.STRUCTURAL_SECTION_COMMON_WARPING_CONSTANT, section.Warping, UnitTypeId.MetersToTheSixthPower);
        Set(BuiltInParameter.STRUCTURAL_SECTION_COMMON_ELASTIC_MODULUS_STRONG_AXIS, section.StrongInertia / (section.Height / 2), UnitTypeId.CubicMeters);
        Set(BuiltInParameter.STRUCTURAL_SECTION_COMMON_ELASTIC_MODULUS_WEAK_AXIS, section.WeakInertia / (section.Width / 2), UnitTypeId.CubicMeters);
        Set(BuiltInParameter.STRUCTURAL_SECTION_COMMON_PLASTIC_MODULUS_STRONG_AXIS, shape.StrongPlastic, UnitTypeId.CubicMeters);
        Set(BuiltInParameter.STRUCTURAL_SECTION_COMMON_PLASTIC_MODULUS_WEAK_AXIS, shape.WeakPlastic, UnitTypeId.CubicMeters);
        Set(BuiltInParameter.STRUCTURAL_SECTION_COMMON_TORSIONAL_MODULUS, section.Torsion / Math.Max(shape.Web, shape.Flange), UnitTypeId.CubicMeters);
        Set(BuiltInParameter.STRUCTURAL_SECTION_COMMON_SHEAR_AREA_STRONG_AXIS, section.Height * shape.Web, UnitTypeId.SquareMeters);
        Set(BuiltInParameter.STRUCTURAL_SECTION_COMMON_SHEAR_AREA_WEAK_AXIS, 2 * section.Width * shape.Flange, UnitTypeId.SquareMeters);
        Set(BuiltInParameter.STRUCTURAL_SECTION_COMMON_PERIMETER, shape.Perimeter, UnitTypeId.Meters);
        Set(BuiltInParameter.STRUCTURAL_SECTION_COMMON_NOMINAL_WEIGHT, section.Area * SteelWeight, UnitTypeId.KilonewtonsPerMeter);
        Set(BuiltInParameter.STRUCTURAL_SECTION_ISHAPE_WEBFILLET, shape.Fillet, UnitTypeId.Meters);
        Set(BuiltInParameter.STRUCTURAL_SECTION_ISHAPE_WEB_TOE_OF_FILLET, shape.Flange + shape.Fillet, UnitTypeId.Meters);
        Set(BuiltInParameter.STRUCTURAL_SECTION_ISHAPE_FLANGE_TOE_OF_FILLET, shape.Web / 2 + shape.Fillet, UnitTypeId.Meters);
        Set(BuiltInParameter.STRUCTURAL_SECTION_ISHAPE_CLEAR_WEB_HEIGHT, section.Height - 2 * (shape.Flange + shape.Fillet), UnitTypeId.Meters);
        // Um furo no meio de cada aba.
        Set(BuiltInParameter.STRUCTURAL_SECTION_ISHAPE_BOLT_SPACING, section.Width / 2, UnitTypeId.Meters);
    }

    private static Reference FaceAt(Extrusion solid, double x)
    {
        using var options = new Options { ComputeReferences = true };
        return solid.get_Geometry(options).OfType<Solid>().SelectMany(s => s.Faces.Cast<Face>()).OfType<PlanarFace>()
            .First(f => Math.Abs(f.FaceNormal.X) > 0.999 && Math.Abs(f.Origin.X - x) < 1e-6).Reference;
    }

    /// <summary>O laço no plano da ponta. Os arcos vêm em trechos menores que o mínimo do Revit: vértice perto demais do anterior sai.</summary>
    private static CurveArray Closed(IReadOnlyList<double> loop, double x, double shortest)
    {
        var points = new List<XYZ>();
        for (var i = 0; i + 1 < loop.Count; i += 2)
        {
            var p = new XYZ(x, ModelReader.ToFeet(loop[i]), ModelReader.ToFeet(loop[i + 1]));
            if (points.Count == 0 || points[^1].DistanceTo(p) > 1.1 * shortest)
                points.Add(p);
        }

        while (points.Count > 3 && points[^1].DistanceTo(points[0]) <= 1.1 * shortest)
            points.RemoveAt(points.Count - 1);
        var curves = new CurveArray();
        for (var i = 0; i < points.Count; i++)
            curves.Append(Line.CreateBound(points[i], points[(i + 1) % points.Count]));
        return curves;
    }

    private static bool IsHole(IReadOnlyList<double> loop)
    {
        var area = 0.0;
        for (var i = 0; i < loop.Count; i += 2)
        {
            var j = (i + 2) % loop.Count;
            area += loop[i] * loop[j + 1] - loop[j] * loop[i + 1];
        }

        return area < 0;
    }

    private static string FileName(string name) => string.Concat(name.Select(c => Path.GetInvalidFileNameChars().Contains(c) || c == ';' ? '-' : c)).Trim();
}
