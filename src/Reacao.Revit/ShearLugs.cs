using System.IO;
using Autodesk.Revit.DB;
using Autodesk.Revit.DB.Structure;
using Reacao.Interop.Revit;

namespace Reacao.Revit;

/// <summary>
/// Dente de cisalhamento da placa de base. A ligação de base do Revit não tem essa peça: ela vai como família própria, embaixo da placa, com marca,
/// medidas, aço, filete e lugar nos parâmetros, para as listas da folha.
/// </summary>
internal static class ShearLugs
{
    private const string Prefix = "Reação - Dente ";

    /// <summary>Cria as famílias e põe os dentes; o que já está certo fica. Sem transação aberta, porque o Revit só carrega família assim.</summary>
    public static void Apply(Document doc, IReadOnlyList<RevitConnection> connections, List<string> warnings)
    {
        var bases = connections.Where(c => c.Type == "Base plate" && c.Bars.Count == 1).ToList();
        var wanted = bases.Where(c => c.Values.ContainsKey("lug.depth")).Select(c => (Base: c, Name: NameOf(c))).ToList();
        var old = All(doc);
        if (wanted.Count == 0 && old.Count == 0)
            return;
        foreach (var kind in wanted.DistinctBy(w => w.Name).Where(w => Symbol(doc, w.Name) is null))
            Load(doc, kind.Base, kind.Name);

        using var transaction = new Transaction(doc, "Dentes de cisalhamento do Reação");
        transaction.Start();
        var columns = ModelReader.Bars(doc).Where(b => BarNumbers.Of(b) is not null).GroupBy(b => BarNumbers.Of(b)!.Value).ToDictionary(g => g.Key, g => g.First());
        doc.Delete(old.ConvertAll(l => l.Id));
        var mark = 0;
        foreach (var kind in wanted.GroupBy(w => w.Name))
        {
            var (symbol, values, texts) = (Symbol(doc, kind.Key)!, kind.First().Base.Values, kind.First().Base.Texts);
            if (!symbol.IsActive)
                symbol.Activate();
            Text(symbol, BuiltInParameter.ALL_MODEL_DESCRIPTION, kind.Key);
            Text(symbol, BuiltInParameter.ALL_MODEL_MODEL, texts.GetValueOrDefault("plate.steel") ?? "");
            Text(symbol, BuiltInParameter.ALL_MODEL_TYPE_COMMENTS, values.TryGetValue("lug.weld", out var leg) ? $"Filete de {leg * 1000:0.#} mm nos dois lados" : "");
            var placed = kind.Where(w => columns.ContainsKey(w.Base.Bars[0])).ToList();
            var where = string.Join(", ", placed.Select(w => Axes(doc, ModelWriter.Feet(w.Base.Point))).Order(StringComparer.Ordinal));
            mark++;
            foreach (var (c, _) in placed)
            {
                var at = ModelWriter.Feet(c.Point) - XYZ.BasisZ * ModelReader.ToFeet(c.Values["plate.thickness"]);
                var lug = doc.Create.NewFamilyInstance(at, symbol, StructuralType.NonStructural);
                doc.Regenerate();
                // O dente fica no plano da alma do pilar, no eixo dela.
                var along = ModelReader.UpOf(columns[c.Bars[0]], XYZ.BasisZ);
                using var axis = Line.CreateBound(at, at + XYZ.BasisZ);
                ElementTransformUtils.RotateElement(doc, lug.Id, axis, Math.Atan2(along.Y, along.X));
                // O nível da vista ativa pode mudar a altura.
                if (lug.Location is LocationPoint { Point: { } now } && now.DistanceTo(at) > ModelReader.ToFeet(0.0001))
                    ElementTransformUtils.MoveElement(doc, lug.Id, at - now);
                BarNumbers.Set(lug, c.Number);
                Text(lug, BuiltInParameter.ALL_MODEL_MARK, $"DC{mark}");
                Text(lug, BuiltInParameter.ALL_MODEL_INSTANCE_COMMENTS, where);
            }

            if (placed.Count < kind.Count())
                warnings.Add($"Dente de cisalhamento {kind.Key}: {kind.Count() - placed.Count} base(s) sem o pilar no Revit.");
        }

        if (transaction.Commit() != TransactionStatus.Committed)
            throw new InvalidOperationException("O Revit não aceitou os dentes de cisalhamento.");
    }

    /// <summary>Dentes do Reação no projeto.</summary>
    public static List<FamilyInstance> All(Document doc)
    {
        using var collector = new FilteredElementCollector(doc);
        return collector.OfClass(typeof(FamilyInstance)).Cast<FamilyInstance>().Where(f => f.Symbol.FamilyName.StartsWith(Prefix, StringComparison.Ordinal)).ToList();
    }

    /// <summary>O dente da base deste pilar; nulo se ela não tem.</summary>
    public static FamilyInstance? Of(IReadOnlyList<FamilyInstance> lugs, FamilyInstance column)
    {
        var (a, z) = ModelReader.EndsOf(column)!.Value;
        var foot = a.Z < z.Z ? a : z;
        return lugs.FirstOrDefault(l => l.Location is LocationPoint { Point: { } at } && at.DistanceTo(foot) < ModelReader.ToFeet(0.2));
    }

    public static string MarkOf(FamilyInstance lug) => lug.get_Parameter(BuiltInParameter.ALL_MODEL_MARK)?.AsString() ?? "";

    private static string NameOf(RevitConnection c) => $"{c.Values["lug.width"] * 1000:0.#} x {c.Values["lug.depth"] * 1000:0.#} x {c.Values["lug.thickness"] * 1000:0.#} mm";

    private static FamilySymbol? Symbol(Document doc, string name)
    {
        using var collector = new FilteredElementCollector(doc);
        return collector.OfClass(typeof(FamilySymbol)).Cast<FamilySymbol>().FirstOrDefault(s => s.FamilyName == Prefix + name);
    }

    /// <summary>Os eixos que passam pelo pilar, como "A2"; sem eixo, as coordenadas em metros.</summary>
    private static string Axes(Document doc, XYZ at)
    {
        using var collector = new FilteredElementCollector(doc);
        var names = collector.OfClass(typeof(Grid)).Cast<Grid>().Where(g => g.Curve is Line line && new XYZ(at.X - line.Origin.X, at.Y - line.Origin.Y, 0).CrossProduct(line.Direction).GetLength() < ModelReader.ToFeet(0.05))
            .Select(g => g.Name).Distinct().OrderBy(n => char.IsDigit(n[0])).ThenBy(n => n, StringComparer.Ordinal).ToList();
        return names.Count > 1 ? string.Concat(names) : $"x = {ModelReader.ToMeters(at.X):0.##}, y = {ModelReader.ToMeters(at.Y):0.##}";
    }

    private static void Text(Element element, BuiltInParameter parameter, string value)
    {
        if (element.get_Parameter(parameter) is { IsReadOnly: false } p)
            p.Set(value);
    }

    private static void Load(Document doc, RevitConnection c, string name)
    {
        var family = doc.Application.NewFamilyDocument(FamilyMaker.Template(doc, ["*modelo genérico métrico*.rft", "*metric generic model*.rft", "*modelo genérico*.rft", "*generic model*.rft"])
            ?? throw new InvalidDataException("Este Revit não tem o modelo de família genérica."));
        try
        {
            using (var transaction = new Transaction(family, "Dente de cisalhamento"))
            {
                transaction.Start();
                var (width, depth, thickness) = (ModelReader.ToFeet(c.Values["lug.width"]), ModelReader.ToFeet(c.Values["lug.depth"]), ModelReader.ToFeet(c.Values["lug.thickness"]));
                family.FamilyManager.NewType(name);
                using var plane = Plane.CreateByNormalAndOrigin(XYZ.BasisZ, XYZ.Zero);
                using var sketch = SketchPlane.Create(family, plane);
                using var profile = new CurveArrArray();
                using var curves = new CurveArray();
                XYZ[] corners = [new(-width / 2, -thickness / 2, 0), new(width / 2, -thickness / 2, 0), new(width / 2, thickness / 2, 0), new(-width / 2, thickness / 2, 0)];
                for (var i = 0; i < 4; i++)
                    curves.Append(Line.CreateBound(corners[i], corners[(i + 1) % 4]));
                profile.Append(curves);
                family.FamilyCreate.NewExtrusion(true, profile, sketch, -depth);
                // Peça de ligação, para não entrar no modelo como viga nem sumir das vistas de aço. O tipo de família que o Revit não deixa mudar fica genérico.
                using (var attempt = new SubTransaction(family))
                {
                    attempt.Start();
                    try
                    {
                        family.OwnerFamily.FamilyCategory = family.Settings.Categories.get_Item(BuiltInCategory.OST_StructConnections);
                        attempt.Commit();
                    }
                    catch (Exception e) when (e is InvalidOperationException or Autodesk.Revit.Exceptions.ApplicationException)
                    {
                        attempt.RollBack();
                    }
                }

                if (transaction.Commit() != TransactionStatus.Committed)
                    throw new InvalidOperationException("O Revit não aceitou a família do dente de cisalhamento.");
            }

            FamilyMaker.Into(doc, family, Prefix + name);
        }
        finally
        {
            family.Close(false);
        }
    }
}
