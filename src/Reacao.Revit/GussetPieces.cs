using Autodesk.Revit.DB;
using Autodesk.Revit.DB.Steel;
using Reacao.Interop.Revit;

namespace Reacao.Revit;

/// <summary>
/// Cartela que nenhuma ligação padrão do Revit monta (<see cref="RevitGusset"/>): chapa, parafusos, solda e corte da ponta da diagonal, como peças de aço
/// do Revit. Elas ficam soltas, com o número da diagonal: a ligação personalizada, que as juntaria, perde o lugar quando se cria outra na mesma barra
/// (visto no Revit 2026).
/// </summary>
// shortcut: as peças não acompanham a barra que for movida; é apagar e receber de novo, até a ligação personalizada servir.
internal static class GussetPieces
{
    private static readonly BuiltInCategory[] Categories = [BuiltInCategory.OST_StructConnectionPlates, BuiltInCategory.OST_StructConnectionBolts, BuiltInCategory.OST_StructConnectionWelds];

    /// <summary>Peças de aço soltas do projeto, do Reação ou não.</summary>
    public static List<Element> All(Document doc)
    {
        using var filter = new ElementMulticategoryFilter(Categories);
        using var collector = new FilteredElementCollector(doc);
        return collector.WherePasses(filter).WhereElementIsNotElementType().ToList();
    }

    public static bool IsPiece(Element element) => element.Category is { } c && Array.IndexOf(Categories, c.BuiltInCategory) >= 0;

    /// <summary>A cartela desta ligação já está no projeto: tem o número da diagonal e, na que tem cartela nas duas pontas, fica perto do nó.</summary>
    public static bool Exists(Document doc, IReadOnlyList<Element> pieces, RevitConnection c)
    {
        var at = ModelWriter.Feet(c.Point);
        using var collector = new FilteredElementCollector(doc);
        var view = collector.OfClass(typeof(View3D)).Cast<View3D>().FirstOrDefault(v => !v.IsTemplate);
        // A peça solta só tem caixa numa vista (visto no Revit 2026). Sem caixa, vale o número: repetir a cartela é pior que deixar de criar uma.
        return pieces.Any(p => p.Category.BuiltInCategory == BuiltInCategory.OST_StructConnectionPlates && BarNumbers.Of(p) == c.Bars[1]
            && (p.get_BoundingBox(view) is not { } box || ((box.Min + box.Max) / 2).DistanceTo(at) < ModelReader.ToFeet(0.5)));
    }

    /// <summary>Cria as cartelas, com o Revit parado e nenhuma transação aberta; devolve o que aconteceu.</summary>
    public static List<string> Create(Document doc, IReadOnlyList<RevitConnection> gussets)
    {
        var (report, made) = (new List<string>(), new List<(RevitConnection Gusset, List<ElementId> Pieces)>());
        var numbers = gussets.SelectMany(c => c.Bars).ToHashSet();
        using var collector = new FilteredElementCollector(doc);
        var bars = collector.OfClass(typeof(FamilyInstance)).Where(e => BarNumbers.Of(e) is { } n && numbers.Contains(n)).GroupBy(e => BarNumbers.Of(e)!.Value).ToDictionary(g => g.Key, g => g.First());
        using (var steel = new Transaction(doc, "Barras das cartelas no aço do Revit"))
        {
            steel.Start();
            SteelElementProperties.AddFabricationInformationForRevitElements(doc, bars.Values.Select(e => e.Id).ToList());
            steel.Commit();
        }

        var before = All(doc).Select(e => e.Id).ToHashSet();
        foreach (var c in gussets)
        {
            try
            {
                using (var transaction = ConnectionSizer.Begin(doc, "Cartela do Reação"))
                {
                    if (ConnectionSizer.Open(doc, bars[c.Bars[0]]) is not { } support || ConnectionSizer.Open(doc, bars[c.Bars[1]]) is not { } brace)
                        throw new InvalidOperationException("o Revit não abriu as barras dela");
                    Build(c, support, brace);
                    ((dynamic)transaction).Commit();
                }

                var here = All(doc).Select(e => e.Id).Where(id => !before.Contains(id)).ToList();
                before.UnionWith(here);
                if (here.Count > 0)
                    made.Add((c, here));
                else
                    report.Add($"Ligação {c.Number}: o Revit não criou as peças da cartela; detalhe à mão.");
            }
            catch (Exception e) when (ConnectionSizer.IsSteelFailure(e))
            {
                report.Add($"Ligação {c.Number}: a cartela não foi criada; detalhe à mão. {(e as System.Reflection.TargetInvocationException)?.InnerException?.Message ?? e.Message}");
            }
        }

        using var named = new Transaction(doc, "Marca e aço das cartelas");
        named.Start();
        foreach (var (c, pieces) in made)
        {
            var material = c.Texts.TryGetValue("plate.steel", out var grade) ? ConnectionSizer.MaterialOf(doc, grade) : null;
            foreach (var piece in pieces.ConvertAll(doc.GetElement))
            {
                BarNumbers.Set(piece, c.Bars[1]);
                if (piece.get_Parameter(BuiltInParameter.ALL_MODEL_MARK) is { IsReadOnly: false } mark)
                    mark.Set(piece.Category.BuiltInCategory == BuiltInCategory.OST_StructConnectionBolts ? RevitConnectionSizes.BoltName(c) : RevitConnectionSizes.NameOf(c.Type));
                if (material is not null && piece.Category.BuiltInCategory == BuiltInCategory.OST_StructConnectionPlates && piece.get_Parameter(BuiltInParameter.STRUCTURAL_MATERIAL_PARAM) is { IsReadOnly: false } p)
                    p.Set(material);
            }
        }

        named.Commit();
        if (made.Count > 0)
            report.Add($"{made.Count} cartela(s) dentro do U com chapa, parafusos e solda do Revit, fora das ligações padrão: se mover a barra, apague as peças e receba de novo.");
        return report;
    }

    private static void Build(RevitConnection c, dynamic support, dynamic brace)
    {
        static dynamic Point(RevitPoint p) => ConnectionSizer.Make("Point3d", p.X * 1000, p.Y * 1000, p.Z * 1000);
        static dynamic Vector(RevitPoint p) => ConnectionSizer.Make("Vector3d", p.X, p.Y, p.Z);
        static RevitPoint Sum(RevitPoint a, RevitPoint d, double by) => new(a.X + d.X * by, a.Y + d.Y * by, a.Z + d.Z * by);
        static double Dot(RevitPoint a, RevitPoint b) => a.X * b.X + a.Y * b.Y + a.Z * b.Z;
        static dynamic Row(string type, params object[] items)
        {
            var row = Array.CreateInstance(ConnectionSizer.Find(type), items.Length);
            items.CopyTo(row, 0);
            return row;
        }

        static dynamic New(string type, params object[] with) => Activator.CreateInstance(ConnectionSizer.Find($"Autodesk.AdvanceSteel.{type}"), with)!;
        const string PointType = "Autodesk.AdvanceSteel.Geometry.Point3d", Filer = "Autodesk.AdvanceSteel.CADAccess.FilerObject";
        var (g, v) = (c.Gusset!, c.Values);
        var (n, along, thickness) = (g.Normal, new RevitPoint(v["brace.x"], v["brace.y"], v["brace.z"]), v["plate.thickness"]);
        var across = new RevitPoint(n.Y * along.Z - n.Z * along.Y, n.Z * along.X - n.X * along.Z, n.X * along.Y - n.Y * along.X);
        var place = ConnectionSizer.Find("Autodesk.AdvanceSteel.ConstructionTypes.AtomicElement+eAssemblyLocation");

        dynamic plate = New("Modelling.Plate", New("Geometry.Plane", Point(g.Contour[0]), Vector(n)), Row(PointType, [.. g.Contour.Select(p => (object)Point(p))]), thickness * 1000);
        plate.WriteToDb();
        // O contorno está no meio da espessura.
        plate.Portioning = 0.5;

        if (g.Cut > 0)
        {
            dynamic cut = New("Modelling.BeamShortening");
            brace.AddFeature(cut);
            cut.Set(Point(Sum(c.Point, along, g.Cut)), Vector(new RevitPoint(-along.X, -along.Y, -along.Z)));
        }

        // Na face em que a chapa encosta na aba.
        var off = Dot(g.Contour[0], n) - Dot(g.Bolts, n);
        var center = Sum(g.Bolts, n, off - Math.Sign(off) * thickness / 2);
        var (length, width) = ((v["bolt.columns"] - 1) * v["bolt.gauge"], (v["bolt.rows"] - 1) * v["bolt.pitch"]);
        dynamic bolts = New("Modelling.FinitRectScrewBoltPattern", Point(Sum(Sum(center, along, -length / 2), across, -width / 2)), Point(Sum(Sum(center, along, length / 2), across, width / 2)), Vector(along), Vector(across));
        (bolts.Standard, bolts.Grade, bolts.BoltAssembly, bolts.ScrewDiameter) = ("ASTM A325M", "10.9", "Mu2S", v["bolt.diameter"] * 1000);
        (bolts.Nx, bolts.Ny, bolts.Dx, bolts.Dy) = ((int)v["bolt.columns"], (int)v["bolt.rows"], v["bolt.gauge"] * 1000, v["bolt.pitch"] * 1000);
        bolts.WriteToDb();
        bolts.Connect(Row(Filer, plate, brace), (dynamic)Enum.Parse(place, "kOnSite"));

        var edge = g.WeldStart.DistanceTo(g.WeldEnd);
        dynamic weld = New("Modelling.WeldLine", Row(PointType, Point(g.WeldStart), Point(g.WeldEnd)),
            Vector(new((g.WeldEnd.X - g.WeldStart.X) / edge, (g.WeldEnd.Y - g.WeldStart.Y) / edge, (g.WeldEnd.Z - g.WeldStart.Z) / edge)), Vector(n));
        weld.WriteToDb();
        weld.Thickness = v["weld.leg"] * 1000;
        weld.Connect(Row(Filer, plate, support), (dynamic)Enum.Parse(place, "kInShop"));
    }
}
