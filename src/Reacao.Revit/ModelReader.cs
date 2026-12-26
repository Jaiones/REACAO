using Autodesk.Revit.DB;
using Autodesk.Revit.DB.Structure;
using Autodesk.Revit.DB.Structure.StructuralSections;
using Reacao.Interop.Revit;

namespace Reacao.Revit;

/// <summary>Tipo de família carregado, com a seção como vai no pacote.</summary>
internal sealed record LoadedType(FamilySymbol Symbol, RevitSection Section);

/// <summary>Lê pilares, vigas, contraventamentos, níveis, eixos e apoios do projeto do Revit para o pacote.</summary>
internal static class ModelReader
{
    private static readonly BuiltInCategory[] Categories = [BuiltInCategory.OST_StructuralColumns, BuiltInCategory.OST_StructuralFraming];

    /// <summary>Barras do projeto, da mais antiga para a mais nova, sem os pilaretes, que são da fundação.</summary>
    public static List<FamilyInstance> Bars(Document doc)
    {
        using var collector = new FilteredElementCollector(doc);
        return collector.WherePasses(new ElementMulticategoryFilter(Categories)).OfClass(typeof(FamilyInstance)).Cast<FamilyInstance>().Where(b => !IsPedestal(b))
            .OrderBy(b => b.Id.Value).ToList();
    }

    /// <summary>Pilarete que o Reação criou entre a sapata e a placa de base: leva o número da fundação com sinal negativo.</summary>
    public static bool IsPedestal(Element element) => element is FamilyInstance { StructuralType: StructuralType.Column } && BarNumbers.Of(element) < 0;

    public static List<FamilyInstance> Pedestals(Document doc)
    {
        using var collector = new FilteredElementCollector(doc);
        return collector.OfCategory(BuiltInCategory.OST_StructuralColumns).OfClass(typeof(FamilyInstance)).Cast<FamilyInstance>().Where(IsPedestal).OrderBy(b => b.Id.Value).ToList();
    }

    public static FamilyInstance? Pedestal(Document doc, int foundation) => Pedestals(doc).Find(p => BarNumbers.Of(p) == -foundation);

    /// <summary>Lajes de fundação e pisos que vieram do Reação, do mais antigo para o mais novo.</summary>
    public static List<Floor> Slabs(Document doc)
    {
        using var collector = new FilteredElementCollector(doc);
        return collector.OfClass(typeof(Floor)).Cast<Floor>().Where(f => BarNumbers.Of(f) is not null).OrderBy(f => f.Id.Value).ToList();
    }

    public static bool IsFoundation(Element element) => element.Category?.BuiltInCategory == BuiltInCategory.OST_StructuralFoundation;

    /// <summary>Estacas que o Reação criou para a fundação.</summary>
    public static List<FamilyInstance> Piles(Document doc, int foundation)
    {
        using var collector = new FilteredElementCollector(doc);
        return collector.OfCategory(BuiltInCategory.OST_StructuralFoundation).OfClass(typeof(FamilyInstance)).Cast<FamilyInstance>()
            .Where(p => BarNumbers.Of(p) == foundation && !IsPyramid(p.Symbol)).OrderBy(p => p.Id.Value).ToList();
    }

    /// <summary>A fundação do Reação com este número: laje de fundação ou, na piramidal, a família da sapata.</summary>
    public static Element? Foundation(Document doc, int number)
    {
        using var collector = new FilteredElementCollector(doc);
        return (Element?)Slabs(doc).Find(f => IsFoundation(f) && BarNumbers.Of(f) == number)
            ?? collector.OfCategory(BuiltInCategory.OST_StructuralFoundation).OfClass(typeof(FamilyInstance)).Cast<FamilyInstance>()
                .Where(f => BarNumbers.Of(f) == number && IsPyramid(f.Symbol)).MinBy(f => f.Id.Value);
    }

    /// <summary>Família de sapata com altura na borda e topo plano, como a cônica da biblioteca do Revit.</summary>
    public static bool IsPyramid(FamilySymbol type) => new[] { "Largura", "Comprimento", "Espessura da fundação", "h1", "L1", "B1" }
        .All(p => type.LookupParameter(p) is { StorageType: StorageType.Double, IsReadOnly: false });

    public static List<LoadedType> LoadedTypes(Document doc)
    {
        using var collector = new FilteredElementCollector(doc);
        return collector.WherePasses(new ElementMulticategoryFilter(Categories)).OfClass(typeof(FamilySymbol)).Cast<FamilySymbol>()
            .Select(s => new LoadedType(s, SectionOf(s))).ToList();
    }

    /// <summary>O pacote com as barras já numeradas; as sem número só entram depois de <see cref="BarNumbers.AssignAll"/>.</summary>
    public static RevitPackage Read(Document doc)
    {
        var warnings = new List<string>();
        var (bars, sections, materials) = (new List<RevitBar>(), new Dictionary<string, RevitSection>(), new Dictionary<string, RevitMaterial>());
        var (curved, sideways, seen) = (0, 0, new HashSet<int>());
        var clashes = new HashSet<(string, string)>();
        using var associations = AnalyticalToPhysicalAssociationManager.GetAnalyticalToPhysicalAssociationManager(doc);
        foreach (var bar in Bars(doc))
        {
            // Cópia feita depois da última numeração traz o número da original.
            if (BarNumbers.Of(bar) is not { } number || !seen.Add(number))
                continue;
            if (EndsOf(bar) is not { } ends)
            {
                curved++;
                continue;
            }

            var direction = (ends.End - ends.Start).Normalize();
            var section = SectionOf(bar.Symbol);
            var material = MaterialOf(doc, bar);
            if (!sections.TryAdd(section.Name, section) && sections[section.Name] is var first && first.Family != section.Family
                && (Math.Abs(first.Width - section.Width) > 0.0005 || Math.Abs(first.Height - section.Height) > 0.0005) && clashes.Add((section.Name, section.Family)))
                warnings.Add($"O tipo {section.Name} existe nas famílias {first.Family} e {section.Family} com medidas diferentes: as barras vão com as da primeira. Troque o nome de um deles no Revit.");
            materials.TryAdd(material.Name, material);
            var analytical = associations?.HasAssociation(bar.Id) == true ? doc.GetElement(associations.GetAssociatedElementId(bar.Id)) as AnalyticalMember : null;
            var (atStart, atEnd) = analytical is null ? (null, null) : Releases(analytical, ends.Start);
            if (bar.StructuralType != StructuralType.Column && bar.get_Parameter(BuiltInParameter.Y_JUSTIFICATION)?.AsInteger() is (int)YJustification.Left or (int)YJustification.Right)
                sideways++;
            double Cut(BuiltInParameter end) => bar.StructuralType == StructuralType.Column ? 0 : -ToMeters(bar.get_Parameter(end)?.AsDouble() ?? 0);
            double Shift(BuiltInParameter offset) => bar.StructuralType == StructuralType.Column ? 0 : (IsTurned(bar) ? -1 : 1) * ToMeters(bar.get_Parameter(offset)?.AsDouble() ?? 0);
            bars.Add(new RevitBar(number, KindOf(bar), Meters(ends.Start), Meters(ends.End), Unit(UpOf(bar, direction)), section.Name, material.Name)
            {
                Justification = bar.StructuralType == StructuralType.Column ? RevitJustification.Centroid : (ZJustification?)bar.get_Parameter(BuiltInParameter.Z_JUSTIFICATION)?.AsInteger() switch
                {
                    ZJustification.Top => IsTurned(bar) ? RevitJustification.Bottom : RevitJustification.Top,
                    ZJustification.Center => RevitJustification.Center,
                    ZJustification.Bottom => IsTurned(bar) ? RevitJustification.Top : RevitJustification.Bottom,
                    _ => RevitJustification.Centroid,
                },
                Purlin = bar.StructuralUsage == StructuralInstanceUsage.Purlin,
                Offset = Shift(BuiltInParameter.Z_OFFSET_VALUE),
                Side = Shift(BuiltInParameter.Y_OFFSET_VALUE),
                CutAtStart = Cut(BuiltInParameter.START_EXTENSION),
                CutAtEnd = Cut(BuiltInParameter.END_EXTENSION),
                ReleasesAtStart = atStart,
                ReleasesAtEnd = atEnd,
            });
        }

        if (curved > 0)
            warnings.Add($"{curved} barra(s) curva(s) ou sem linha de locação ficaram de fora.");
        if (sideways > 0)
            warnings.Add($"{sideways} viga(s) com justificação à esquerda ou à direita vão centradas na linha de locação.");

        return new RevitPackage
        {
            Project = doc.ProjectInformation?.Name ?? "",
            Levels = Levels(doc).Select(l => new RevitLevel(l.Name, ToMeters(l.ProjectElevation))).ToList(),
            Grids = Grids(doc, warnings),
            Sections = sections.Values.ToList(),
            Materials = materials.Values.ToList(),
            Bars = bars,
            Supports = Supports(doc, warnings),
            Connections = Connections(doc),
            Warnings = warnings,
            LastNumber = seen.Count > 0 ? seen.Max() : 0,
        };
    }

    /// <summary>
    /// Ligações padrão do Revit entre barras numeradas, com o número do Reação ou zero na que ele ainda não conhece. As genéricas,
    /// sem peças, ficam de fora.
    /// </summary>
    private static List<RevitConnection> Connections(Document doc)
    {
        using var collector = new FilteredElementCollector(doc);
        return collector.OfClass(typeof(StructuralConnectionHandler)).Cast<StructuralConnectionHandler>()
            .Select(c => (Handler: c, Type: doc.GetElement(c.GetTypeId()) as StructuralConnectionHandlerType, Bars: c.GetConnectedElementIds().Select(id => BarNumbers.Of(doc.GetElement(id))).ToList()))
            .Where(c => c.Type is not null && c.Type.ConnectionGuid != Guid.Empty && c.Bars.Count > 0 && c.Bars.TrueForAll(b => b is not null))
            .Select(c => new RevitConnection(BarNumbers.Of(c.Handler) ?? 0, c.Type!.Name, c.Bars.ConvertAll(b => b!.Value), Meters(c.Handler.GetOrigin()), new Dictionary<string, double>(), new Dictionary<string, string>())
            {
                TypeId = c.Type.ConnectionGuid,
            }).ToList();
    }

    public static List<Level> Levels(Document doc)
    {
        using var collector = new FilteredElementCollector(doc);
        return collector.OfClass(typeof(Level)).Cast<Level>().OrderBy(l => l.ProjectElevation).ToList();
    }

    /// <summary>Pontas da barra em pés; nulo se ela é curva ou não tem linha.</summary>
    public static (XYZ Start, XYZ End)? EndsOf(FamilyInstance bar)
    {
        switch (bar.Location)
        {
            case LocationCurve { Curve: Line line }:
                return (line.GetEndPoint(0), line.GetEndPoint(1));
            case LocationPoint point when bar.StructuralType == StructuralType.Column:
                var bottom = Height(bar, BuiltInParameter.FAMILY_BASE_LEVEL_PARAM, BuiltInParameter.FAMILY_BASE_LEVEL_OFFSET_PARAM);
                var top = Height(bar, BuiltInParameter.FAMILY_TOP_LEVEL_PARAM, BuiltInParameter.FAMILY_TOP_LEVEL_OFFSET_PARAM);
                return bottom is { } b && top is { } t && t - b > 1e-3 ? (new XYZ(point.Point.X, point.Point.Y, b), new XYZ(point.Point.X, point.Point.Y, t)) : null;
            default:
                return null;
        }
    }

    private static double? Height(FamilyInstance bar, BuiltInParameter level, BuiltInParameter offset) =>
        bar.get_Parameter(level) is { } p && bar.Document.GetElement(p.AsElementId()) is Level l ? l.ProjectElevation + (bar.get_Parameter(offset)?.AsDouble() ?? 0) : null;

    /// <summary>A seção da família está de costas para a do Reação (<see cref="RevitSection.IsTurned"/>).</summary>
    public static bool IsTurned(FamilyInstance bar) => bar.StructuralType != StructuralType.Column && RevitSection.IsTurned(bar.Symbol.FamilyName);

    /// <summary>
    /// Direção da altura da seção no Reação, perpendicular ao eixo. Nas famílias de pilar a altura é o Y da família; nas de
    /// quadro, o Z, ao contrário nas que abrem para o outro lado.
    /// </summary>
    public static XYZ UpOf(FamilyInstance bar, XYZ direction) => IsTurned(bar) ? -FamilyUp(bar, direction) : FamilyUp(bar, direction);

    private static XYZ FamilyUp(FamilyInstance bar, XYZ direction)
    {
        using var transform = bar.GetTransform();
        var column = bar.StructuralType == StructuralType.Column;
        var up = Across(column ? transform.BasisY : transform.BasisZ, direction);
        if (column)
            return up;

        // A rotação da seção pode não entrar na transformação da viga: se ela veio sem giro, gira aqui.
        var angle = bar.get_Parameter(BuiltInParameter.STRUCTURAL_BEND_DIR_ANGLE)?.AsDouble() ?? 0;
        return Math.Abs(angle) > 1e-6 && Math.Abs(direction.Z) < 0.9999 && up.DotProduct(Across(XYZ.BasisZ, direction)) > 0.99999
            ? Rotate(up, direction, angle)
            : up;
    }

    public static XYZ Rotate(XYZ v, XYZ axis, double angle)
    {
        using var rotation = Transform.CreateRotation(axis, angle);
        return rotation.OfVector(v);
    }

    private static XYZ Across(XYZ v, XYZ direction)
    {
        var across = v - v.DotProduct(direction) * direction;
        if (across.GetLength() < 1e-6)
            across = Math.Abs(direction.Z) > 0.9 ? XYZ.BasisY - direction.Y * direction : XYZ.BasisZ - direction.Z * direction;
        return across.Normalize();
    }

    internal static RevitBarKind KindOf(FamilyInstance bar) => bar.StructuralType switch
    {
        StructuralType.Column => RevitBarKind.Column,
        StructuralType.Brace => RevitBarKind.Brace,
        StructuralType.Beam when bar.StructuralUsage is StructuralInstanceUsage.Brace or StructuralInstanceUsage.KickerBracing or StructuralInstanceUsage.HorizontalBracing => RevitBarKind.Brace,
        _ => RevitBarKind.Beam,
    };

    private static (bool[]? AtStart, bool[]? AtEnd) Releases(AnalyticalMember member, XYZ start)
    {
        bool[]? first = null, second = null;
        foreach (var r in member.GetReleaseConditions())
        {
            bool[] values = [r.Fx, r.Fy, r.Fz, r.Mx, r.My, r.Mz];
            if (!values.Contains(true))
                continue;
            if (r.Start)
                first = values;
            else
                second = values;
        }

        // A barra analítica pode correr no sentido contrário ao da física.
        using var curve = member.GetCurve();
        return curve.GetEndPoint(0).DistanceTo(start) <= curve.GetEndPoint(1).DistanceTo(start) ? (first, second) : (second, first);
    }

    /// <summary>Cotas de tipo que identificam a seção nas famílias de concreto e nas do template (RevitTypeRecipe).</summary>
    private static readonly string[] DimensionNames = ["b", "h", "d", "t", "B", "D", "H", "OD"];

    private static readonly string[] RoundNames = ["redond", "circular", "round"];

    internal static RevitSection SectionOf(FamilySymbol symbol)
    {
        double Get(BuiltInParameter id, ForgeTypeId unit) =>
            symbol.get_Parameter(id) is { StorageType: StorageType.Double } p ? UnitUtils.ConvertFromInternalUnits(p.AsDouble(), unit) : 0;
        double Named(string name) => symbol.LookupParameter(name) is { StorageType: StorageType.Double } p ? ToMeters(p.AsDouble()) : 0;
        double First(params double[] values) => values.FirstOrDefault(v => v > 0);

        using var section = symbol.GetStructuralSection();
        var shape = section?.StructuralSectionShape switch
        {
            StructuralSectionShape.ConcreteRectangle or StructuralSectionShape.RectangularBar or StructuralSectionShape.RectangleParameterized => RevitShape.Rectangle,
            StructuralSectionShape.ConcreteRound or StructuralSectionShape.RoundBar => RevitShape.Round,
            _ => RevitShape.Other,
        };

        // Família de concreto sem forma de seção definida ("Concreto-Quadrado-Coluna"): retângulo, ou círculo se o nome diz, pois os dois usam "b".
        if (shape == RevitShape.Other && Named("b") > 0
            && symbol.Family.StructuralMaterialType is StructuralMaterialType.Concrete or StructuralMaterialType.PrecastConcrete)
            shape = RoundNames.Any(n => symbol.FamilyName.Contains(n, StringComparison.OrdinalIgnoreCase)) ? RevitShape.Round : RevitShape.Rectangle;
        var height = shape == RevitShape.Round
            ? First(Get(BuiltInParameter.STRUCTURAL_SECTION_COMMON_DIAMETER, UnitTypeId.Meters), Named("b"), Named("d"))
            : First(Get(BuiltInParameter.STRUCTURAL_SECTION_COMMON_HEIGHT, UnitTypeId.Meters), Named("h"), Named("D"), Named("H"), Named("d"), Named("OD"), shape == RevitShape.Rectangle ? Named("b") : 0);
        return new RevitSection(symbol.Name, symbol.FamilyName, shape,
            shape == RevitShape.Round ? height : First(Get(BuiltInParameter.STRUCTURAL_SECTION_COMMON_WIDTH, UnitTypeId.Meters), Named("b"), Named("B"), Named("OD")),
            height,
            Get(BuiltInParameter.STRUCTURAL_SECTION_AREA, UnitTypeId.SquareMeters),
            Get(BuiltInParameter.STRUCTURAL_SECTION_COMMON_MOMENT_OF_INERTIA_STRONG_AXIS, UnitTypeId.MetersToTheFourthPower),
            Get(BuiltInParameter.STRUCTURAL_SECTION_COMMON_MOMENT_OF_INERTIA_WEAK_AXIS, UnitTypeId.MetersToTheFourthPower),
            Get(BuiltInParameter.STRUCTURAL_SECTION_COMMON_TORSIONAL_MOMENT_OF_INERTIA, UnitTypeId.MetersToTheFourthPower),
            Get(BuiltInParameter.STRUCTURAL_SECTION_COMMON_WARPING_CONSTANT, UnitTypeId.MetersToTheSixthPower))
        {
            FlangeThickness = Get(BuiltInParameter.STRUCTURAL_SECTION_ISHAPE_FLANGETHICKNESS, UnitTypeId.Meters),
            WebThickness = Get(BuiltInParameter.STRUCTURAL_SECTION_ISHAPE_WEBTHICKNESS, UnitTypeId.Meters),
            Parameters = DimensionNames.Select(n => (Name: n, Value: Named(n))).Where(p => p.Value > 0).ToDictionary(p => p.Name, p => p.Value),
        };
    }

    private static RevitMaterial MaterialOf(Document doc, FamilyInstance bar)
    {
        var kind = bar.StructuralMaterialType switch
        {
            StructuralMaterialType.Steel => RevitMaterialKind.Steel,
            StructuralMaterialType.Concrete => RevitMaterialKind.Concrete,
            StructuralMaterialType.PrecastConcrete => RevitMaterialKind.PrecastConcrete,
            StructuralMaterialType.Wood => RevitMaterialKind.Timber,
            StructuralMaterialType.Aluminum => RevitMaterialKind.Aluminum,
            _ => RevitMaterialKind.Other,
        };
        if (MaterialElementOf(doc, bar) is not { } material)
            return new RevitMaterial($"Sem material ({bar.Symbol.FamilyName})", kind);
        if (doc.GetElement(material.StructuralAssetId) is not PropertySetElement properties)
            return new RevitMaterial(material.Name, kind);
        using var asset = properties.GetStructuralAsset();
        double Stress(double v) => UnitUtils.ConvertFromInternalUnits(v, UnitTypeId.KilonewtonsPerSquareMeter);
        return new RevitMaterial(material.Name, kind, Stress(asset.YoungModulus.X), Stress(asset.ShearModulus.X),
            UnitUtils.ConvertFromInternalUnits(asset.Density, UnitTypeId.KilogramsPerCubicMeter) * 9.80665 / 1000,
            asset.ThermalExpansionCoefficient.X,
            asset.StructuralAssetClass == StructuralAssetClass.Concrete ? Stress(asset.ConcreteCompression) / 1000 : 0);
    }

    /// <summary>
    /// Material da barra. O "Por categoria" vem vazio na instância: vale o do tipo, depois o único da geometria e, por fim,
    /// o da categoria.
    /// </summary>
    internal static Material? MaterialElementOf(Document doc, FamilyInstance bar)
    {
        ElementId?[] ids = [bar.StructuralMaterialId, bar.Symbol.get_Parameter(BuiltInParameter.STRUCTURAL_MATERIAL_PARAM)?.AsElementId()];
        return ids.Select(id => id is null ? null : doc.GetElement(id) as Material).FirstOrDefault(m => m is not null)
            ?? (bar.GetMaterialIds(false) is { Count: 1 } used ? doc.GetElement(used.First()) as Material : null)
            ?? bar.Category?.Material;
    }

    private static List<RevitGrid> Grids(Document doc, List<string> warnings)
    {
        using var collector = new FilteredElementCollector(doc);
        var grids = collector.OfClass(typeof(Grid)).Cast<Grid>().ToList();
        var straight = new List<RevitGrid>();
        foreach (var g in grids)
        {
            if (g.Curve is not Line line)
                continue;
            var (a, b) = (Meters(line.GetEndPoint(0)), Meters(line.GetEndPoint(1)));
            straight.Add(new RevitGrid(g.Name, a.X, a.Y, b.X, b.Y));
        }

        if (straight.Count < grids.Count)
            warnings.Add($"{grids.Count - straight.Count} eixo(s) curvo(s) ficaram de fora.");
        return straight;
    }

    /// <summary>Apoios do modelo analítico; sem nenhum, engaste no pé dos pilares que nascem numa fundação, com aviso.</summary>
    private static List<RevitSupport> Supports(Document doc, List<string> warnings)
    {
        if (Conditions(doc) is { Count: > 0 } conditions)
            return conditions;

        using var collector = new FilteredElementCollector(doc);
        var boxes = collector.OfCategory(BuiltInCategory.OST_StructuralFoundation).WhereElementIsNotElementType().Concat(Pedestals(doc))
            .Select(f => f.get_BoundingBox(null)).Where(b => b is not null).ToList();
        var gap = ToFeet(0.10);
        var feet = Bars(doc).Where(b => b.StructuralType == StructuralType.Column).Select(EndsOf).OfType<(XYZ Start, XYZ End)>()
            .Select(e => e.Start.Z <= e.End.Z ? e.Start : e.End)
            .Where(p => boxes.Any(b => p.X > b.Min.X && p.X < b.Max.X && p.Y > b.Min.Y && p.Y < b.Max.Y && p.Z > b.Min.Z - gap && p.Z < b.Max.Z + gap))
            .Select(p => new RevitSupport(Meters(p), [true, true, true, true, true, true])).ToList();
        if (feet.Count > 0)
            warnings.Add($"{feet.Count} pé(s) de pilar sobre fundação foram engastados, porque o modelo não tem apoios analíticos. Confira os apoios antes de calcular.");
        return feet;
    }

    /// <summary>Condições de contorno pontuais do modelo analítico; mola conta como solta, porque o pacote só leva fixo ou solto.</summary>
    private static List<RevitSupport> Conditions(Document doc)
    {
        BuiltInParameter[] directions =
        [
            BuiltInParameter.BOUNDARY_DIRECTION_X, BuiltInParameter.BOUNDARY_DIRECTION_Y, BuiltInParameter.BOUNDARY_DIRECTION_Z,
            BuiltInParameter.BOUNDARY_DIRECTION_ROT_X, BuiltInParameter.BOUNDARY_DIRECTION_ROT_Y, BuiltInParameter.BOUNDARY_DIRECTION_ROT_Z,
        ];
        using var collector = new FilteredElementCollector(doc);
        return collector.OfClass(typeof(BoundaryConditions)).Cast<BoundaryConditions>()
            .Where(b => b.GetBoundaryConditionsType() == BoundaryConditionsType.Point)
            .Select(b => new RevitSupport(Meters(b.Point), directions.Select(d => b.get_Parameter(d)?.AsInteger() == (int)TranslationRotationValue.Fixed).ToArray()))
            .ToList();
    }

    public static double ToMeters(double feet) => UnitUtils.ConvertFromInternalUnits(feet, UnitTypeId.Meters);

    public static double ToFeet(double meters) => UnitUtils.ConvertToInternalUnits(meters, UnitTypeId.Meters);

    internal static RevitPoint Meters(XYZ p) => new(ToMeters(p.X), ToMeters(p.Y), ToMeters(p.Z));

    private static RevitPoint Unit(XYZ v) => new(v.X, v.Y, v.Z);
}
