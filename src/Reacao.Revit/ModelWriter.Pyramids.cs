using Autodesk.Revit.DB;
using Autodesk.Revit.DB.Structure;
using Reacao.Interop.Revit;

namespace Reacao.Revit;

/// <summary>
/// Sapatas piramidais pela família do próprio Revit ("Sapata distribuída - Cônica"): a laje de fundação não aceita pontos de forma.
/// </summary>
internal sealed partial class ModelWriter
{
    private const string PyramidFamily = "Sapata distribuída - Cônica";

    /// <summary>
    /// Cria e atualiza as sapatas piramidais. Vai na mesma transação das armaduras, para o Revit só conferir as barras depois de
    /// elas acompanharem a forma nova.
    /// </summary>
    public List<string> Pyramids()
    {
        var before = _warnings.Count;
        foreach (var slab in package.Slabs.Where(s => s is { Foundation: true, EdgeThickness: > 0 }))
        {
            var name = NameOf(slab.Number, foundation: true);
            var here = ModelReader.Foundation(doc, slab.Number);
            if (PyramidType(slab) is not { } type)
            {
                _warnings.Add($"{name}: carregue a família \"{PyramidFamily}\" (Fundações estruturais, na biblioteca do Revit) e receba de novo; a sapata ficou de fora.");
                continue;
            }

            if (here is Floor flat)
            {
                doc.Delete(flat.Id);
                _warnings.Add($"{name}: passou de altura constante a piramidal, que é outra família no Revit. Se tinha folha, refaça-a.");
                here = null;
            }

            var outline = slab.Outline.Select(Feet).ToList();
            var center = Center(outline);
            if (Flat(Center(slab.Plateau.Select(Feet).ToList()) - center).GetLength() > ModelReader.ToFeet(0.001))
                _warnings.Add($"{name}: o pilar não está no meio da sapata, e a família do Revit só tem o topo plano centrado. Confira o topo.");
            var footing = here as FamilyInstance;
            if (footing is null)
            {
                footing = doc.Create.NewFamilyInstance(center, type, Nearest(center.Z), StructuralType.Footing);
                BarNumbers.Set(footing, slab.Number);
            }
            else if (footing.Symbol.Id != type.Id)
            {
                footing.ChangeTypeId(type.Id);
            }

            if (footing.get_Parameter(BuiltInParameter.STRUCTURAL_MATERIAL_PARAM) is { IsReadOnly: false } material)
                material.Set(MaterialFor(package.MaterialNamed(slab.Material), doc.GetElement(material.AsElementId()) as Material).Id);
            doc.Regenerate();

            // A família é simétrica: meia-volta não conta.
            var side = Flat(outline[1] - outline[0]).Normalize();
            var hand = Flat(footing.HandOrientation).Normalize();
            var turn = Math.Atan2(hand.CrossProduct(side).Z, hand.DotProduct(side));
            turn -= Math.PI * Math.Round(turn / Math.PI);
            if (Math.Abs(turn) > 1e-6)
            {
                using var axis = Line.CreateUnbound(center, XYZ.BasisZ);
                if (footing.AssemblyInstanceId != ElementId.InvalidElementId)
                    _warnings.Add($"{name}: girou, e as vistas da folha dela não giram junto. Apague a folha e a montagem e faça a folha de novo.");
                // As barras giram junto: sozinhas, as esperas ficam fora do lugar.
                ElementTransformUtils.RotateElements(doc, [footing.Id, .. RebarWriter.Existing(doc, new HashSet<ElementId> { footing.Id })], axis, turn);
                doc.Regenerate();
            }

            // Pelo sólido, e não pelo ponto de inserção: ele pode estar no topo ou no fundo da família.
            var solid = RebarSheet.Corners(footing);
            var middle = RebarSheet.Middle(solid);
            var move = new XYZ(center.X - middle.X, center.Y - middle.Y, center.Z - solid.Max(p => p.Z));
            if (move.GetLength() > 1e-6)
                ElementTransformUtils.MoveElement(doc, footing.Id, move);
        }

        doc.Regenerate();
        return _warnings.Skip(before).ToList();
    }

    /// <summary>Tipo com as medidas da sapata; sem ele, copia outro da família, que vem da biblioteca do Revit se não está no projeto.</summary>
    private FamilySymbol? PyramidType(RevitSlab slab)
    {
        List<FamilySymbol> Loaded()
        {
            using var collector = new FilteredElementCollector(doc);
            return collector.OfCategory(BuiltInCategory.OST_StructuralFoundation).OfClass(typeof(FamilySymbol)).Cast<FamilySymbol>().Where(ModelReader.IsPyramid).ToList();
        }

        var types = Loaded();
        if (types.Count == 0 && PyramidFile() is { } file && doc.LoadFamily(file))
            types = Loaded();
        static double Side(IReadOnlyList<RevitPoint> loop, int from) => ModelReader.ToMeters(Feet(loop[from + 1]).DistanceTo(Feet(loop[from])));
        (string Parameter, double Value)[] wanted =
        [
            ("Largura", Side(slab.Outline, 0)), ("Comprimento", Side(slab.Outline, 1)), ("Espessura da fundação", slab.Thickness),
            ("h1", slab.EdgeThickness), ("L1", Side(slab.Plateau, 0)), ("B1", Side(slab.Plateau, 1)),
        ];
        bool Fits(FamilySymbol type) => wanted.All(w => Math.Abs(ModelReader.ToMeters(type.LookupParameter(w.Parameter).AsDouble()) - w.Value) < 0.0005);
        var ready = types.Find(Fits);
        if (ready is null && types.FirstOrDefault() is { } source)
        {
            var name = $"{wanted[0].Value * 100:0.#} x {wanted[1].Value * 100:0.#} h {slab.EdgeThickness * 100:0.#}-{slab.Thickness * 100:0.#} cm";
            var free = name;
            for (var i = 2; types.Exists(t => t.Name == free); i++)
                free = $"{name} ({i})";
            ready = (FamilySymbol)source.Duplicate(free);
            foreach (var (parameter, value) in wanted)
                ready.LookupParameter(parameter).Set(ModelReader.ToFeet(value));
            doc.Regenerate();
            if (!Fits(ready))
                _warnings.Add($"{NameOf(slab.Number, foundation: true)}: a família \"{source.FamilyName}\" não aceitou todas as medidas; confira o tipo {free}.");
        }

        if (ready is { IsActive: false })
            ready.Activate();
        return ready;
    }

    /// <summary>A família nas pastas de biblioteca deste Revit, primeiro no lugar de sempre.</summary>
    private string? PyramidFile()
    {
        var file = PyramidFamily + ".rfa";
        var options = new EnumerationOptions { IgnoreInaccessible = true, RecurseSubdirectories = true, MaxRecursionDepth = 3 };
        return doc.Application.GetLibraryPaths().Values.Where(Directory.Exists)
            .Select(folder => Path.Combine(folder, "Fundações estruturais", file) is var direct && File.Exists(direct) ? direct : Directory.EnumerateFiles(folder, file, options).FirstOrDefault())
            .FirstOrDefault(found => found is not null);
    }
}
