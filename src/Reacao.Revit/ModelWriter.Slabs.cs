using Autodesk.Revit.DB;
using Autodesk.Revit.DB.Structure;
using Reacao.Interop.Revit;

namespace Reacao.Revit;

/// <summary>
/// Sapatas e blocos como laje de fundação do Revit: serve a qualquer tamanho sem depender de família carregada, e o contorno
/// se edita como o de qualquer laje. As estacas usam a família de estaca do projeto.
/// </summary>
internal sealed partial class ModelWriter
{
    private readonly List<(Floor Floor, List<XYZ> Outline)> _reshape = [];

    /// <summary>Cria e atualiza as fundações do pacote; o contorno que mudou fica para <see cref="Reshape"/>.</summary>
    private void Slabs()
    {
        var existing = ModelReader.Slabs(doc);
        var noType = new List<int>();
        foreach (var slab in package.Slabs)
        {
            var outline = slab.Outline.Select(Feet).ToList();
            var here = existing.FirstOrDefault(f => BarNumbers.Of(f) == slab.Number && ModelReader.IsFoundation(f) == slab.Foundation);
            if (SlabType(slab, here) is not { } type)
            {
                noType.Add(slab.Number);
                continue;
            }

            if (here is null)
            {
                using var loop = CurveLoop.Create(Edges(outline));
                here = Floor.Create(doc, [loop], type.Id, Nearest(outline[0].Z).Id);
                BarNumbers.Set(here, slab.Number);
            }
            else
            {
                if (here.GetTypeId() != type.Id)
                    here.ChangeTypeId(type.Id);
                if (!Same(CornersOf(here), outline))
                    _reshape.Add((here, outline));
            }

            // Nasce como arquitetônica, e o Revit só aceita vergalhão na estrutural.
            here.get_Parameter(BuiltInParameter.FLOOR_PARAM_IS_STRUCTURAL).Set(1);
            var level = (Level)doc.GetElement(here.LevelId);
            here.get_Parameter(BuiltInParameter.FLOOR_HEIGHTABOVELEVEL_PARAM).Set(outline[0].Z - level.ProjectElevation);
            if (slab.Piles.Count > 0)
                Piles(slab);
        }

        if (noType.Count > 0)
            _warnings.Add($"Fundações {string.Join(", ", noType)}: o projeto não tem tipo de laje de fundação para copiar. Carregue um e receba de novo.");
    }

    /// <summary>
    /// Leva o contorno das fundações que mudaram de tamanho ou de lugar às linhas do próprio esboço, para as cotas continuarem
    /// presas às faces. O Revit só abre o esboço fora de transação.
    /// </summary>
    public List<string> Reshape()
    {
        var warnings = new List<string>();
        foreach (var (floor, wanted) in _reshape)
        {
            var name = $"Fundação {BarNumbers.Of(floor)}";
            using var scope = new SketchEditScope(doc, name);
            try
            {
                var old = CornersOf(floor);
                if (old.Count != wanted.Count)
                    throw new InvalidOperationException("o número de lados mudou");
                scope.Start(floor.SketchId);
                using (var transaction = new Transaction(doc, name))
                {
                    transaction.Start();
                    var sketch = (Sketch)doc.GetElement(floor.SketchId);
                    var lines = sketch.GetAllElements().Select(doc.GetElement).OfType<ModelCurve>().ToList();
                    var target = Match(old, wanted).Select(p => new XYZ(p.X, p.Y, old[0].Z)).ToList();
                    var moves = old.Select((from, i) => (Line: lines.First(l => Joins(l.GeometryCurve, from, old[(i + 1) % old.Count])), Edge: i)).ToList();
                    foreach (var (line, i) in moves)
                    {
                        using var edge = Line.CreateBound(target[i], target[(i + 1) % target.Count]);
                        line.SetGeometryCurve(edge, overrideJoins: true);
                    }

                    if (transaction.Commit() != TransactionStatus.Committed)
                        throw new InvalidOperationException("o Revit não aceitou o contorno novo");
                }

                scope.Commit(new KeepFailures());
            }
            catch (Exception e) when (e is InvalidOperationException or Autodesk.Revit.Exceptions.ApplicationException)
            {
                if (scope.IsActive)
                    scope.Cancel();
                warnings.Add($"{name}: o contorno não mudou no Revit ({e.Message}). Edite o contorno à mão.");
            }
        }

        return warnings;
    }

    /// <summary>Tipo de uma camada só, com a espessura e o material pedidos; sem ele, copia o do elemento ou outro do projeto.</summary>
    private FloorType? SlabType(RevitSlab slab, Floor? here)
    {
        using var collector = new FilteredElementCollector(doc);
        var types = collector.OfClass(typeof(FloorType)).Cast<FloorType>().Where(t => t.IsFoundationSlab == slab.Foundation).ToList();
        var wanted = package.MaterialNamed(slab.Material);
        var thickness = ModelReader.ToFeet(slab.Thickness);
        bool Fits(FloorType type)
        {
            using var layers = type.GetCompoundStructure();
            return layers is { LayerCount: 1 } && Math.Abs(layers.GetWidth() - thickness) < ModelReader.ToFeet(0.0005)
                && doc.GetElement(layers.GetMaterialId(0)) is Material m && new RevitMaterial(m.Name, wanted.Kind).Matches(wanted);
        }

        var current = types.Find(t => t.Id == here?.GetTypeId());
        if (current is not null && Fits(current))
            return current;
        if (types.Find(Fits) is { } ready)
            return ready;
        var source = current ?? types.FirstOrDefault();
        if (source is null)
            return null;
        using var before = source.GetCompoundStructure();
        var material = MaterialFor(wanted, before is { LayerCount: > 0 } ? doc.GetElement(before.GetMaterialId(Math.Max(0, before.StructuralMaterialIndex))) as Material : null);
        var name = $"{(slab.Foundation ? "Fundação" : "Laje")} {slab.Thickness * 1000:0} mm {slab.Material}";
        var free = name;
        for (var i = 2; types.Exists(t => t.Name == free); i++)
            free = $"{name} ({i})";
        var type = (FloorType)source.Duplicate(free);
        using var structure = CompoundStructure.CreateSingleLayerCompoundStructure(MaterialFunctionAssignment.Structure, thickness, material.Id);
        // Laje só aceita camada sem acabamento de borda, e a estrutura nova vem com o das paredes.
        structure.EndCap = EndCapCondition.NoEndCap;
        structure.StructuralMaterialIndex = 0;
        type.SetCompoundStructure(structure);
        return type;
    }

    /// <summary>Estacas do bloco, com o topo na face de baixo dele. As que sobram ficam, com aviso.</summary>
    private void Piles(RevitSlab slab)
    {
        if (PileType(slab.PileDiameter) is not { } type)
        {
            _warnings.Add($"Fundação {slab.Number}: o projeto não tem família de estaca com o parâmetro de tipo Diâmetro; as estacas ficaram de fora.");
            return;
        }

        var here = ModelReader.Piles(doc, slab.Number);
        for (var i = 0; i < slab.Piles.Count; i++)
        {
            var at = Feet(slab.Piles[i]);
            var pile = i < here.Count ? here[i] : doc.Create.NewFamilyInstance(at, type, Nearest(at.Z), StructuralType.Footing);
            if (pile.GetTypeId() != type.Id)
                pile.ChangeTypeId(type.Id);
            BarNumbers.Set(pile, slab.Number);
            doc.Regenerate();
            // O Revit soma a altura do ponto à do nível: o lugar final vem da leitura.
            if (pile.Location is LocationPoint location && at - location.Point is var move && move.GetLength() > 1e-6)
                ElementTransformUtils.MoveElement(doc, pile.Id, move);
        }

        if (here.Count > slab.Piles.Count)
            _warnings.Add($"Fundação {slab.Number}: há {here.Count - slab.Piles.Count} estaca(s) a mais no Revit; apague as que não servem.");
    }

    private FamilySymbol? PileType(double diameter)
    {
        static Parameter? Diameter(FamilySymbol type) => type.LookupParameter("Diâmetro") ?? type.LookupParameter("Diameter");
        using var collector = new FilteredElementCollector(doc);
        var types = collector.OfCategory(BuiltInCategory.OST_StructuralFoundation).OfClass(typeof(FamilySymbol)).Cast<FamilySymbol>()
            .Where(t => t.Family.FamilyPlacementType == FamilyPlacementType.OneLevelBased && Diameter(t) is { StorageType: StorageType.Double, IsReadOnly: false }
                && (t.FamilyName.StartsWith("Estaca", StringComparison.OrdinalIgnoreCase) || t.FamilyName.Contains("Pile", StringComparison.OrdinalIgnoreCase))
                && !t.FamilyName.Contains("Cap", StringComparison.OrdinalIgnoreCase))
            .ToList();
        var type = types.Find(t => Math.Abs(ModelReader.ToMeters(Diameter(t)!.AsDouble()) - diameter) < 0.0005);
        if (type is null && types.FirstOrDefault() is { } source)
        {
            type = (FamilySymbol)source.Duplicate($"{diameter * 1000:0} mm");
            Diameter(type)!.Set(ModelReader.ToFeet(diameter));
        }

        if (type is { IsActive: false })
            type.Activate();
        return type;
    }

    private static List<Curve> Edges(List<XYZ> outline) =>
        outline.Select((p, i) => (Curve)Line.CreateBound(p, outline[(i + 1) % outline.Count])).ToList();

    private List<XYZ> CornersOf(Floor floor)
    {
        var profile = ((Sketch)doc.GetElement(floor.SketchId)).Profile;
        return profile.Cast<CurveArray>().First().Cast<Curve>().Select(c => c.GetEndPoint(0)).ToList();
    }

    private static bool Same(List<XYZ> old, List<XYZ> wanted) =>
        old.Count == wanted.Count && old.Zip(Match(old, wanted)).All(p => Flat(p.First - p.Second).GetLength() < ModelReader.ToFeet(0.0005));

    /// <summary>Os cantos pedidos na ordem dos que existem: o Revit pode começar por outro canto ou correr ao contrário.</summary>
    private static List<XYZ> Match(List<XYZ> old, List<XYZ> wanted)
    {
        static XYZ Center(List<XYZ> points) => points.Aggregate(XYZ.Zero, (a, b) => a + b) / points.Count;
        var (from, to, n) = (Center(old), Center(wanted), wanted.Count);
        return Enumerable.Range(0, n).SelectMany(shift => new[] { 1, -1 }.Select(turn => Enumerable.Range(0, n).Select(i => wanted[(shift + turn * i + n) % n]).ToList()))
            .MinBy(order => order.Zip(old).Sum(p => Flat(p.First - to - (p.Second - from)).GetLength()))!;
    }

    private static bool Joins(Curve curve, XYZ a, XYZ b)
    {
        var (start, end) = (curve.GetEndPoint(0), curve.GetEndPoint(1));
        bool Near(XYZ p, XYZ q) => Flat(p - q).GetLength() < 1e-4;
        return (Near(start, a) && Near(end, b)) || (Near(start, b) && Near(end, a));
    }

    private static XYZ Flat(XYZ v) => new(v.X, v.Y, 0);

    /// <summary>O esboço pede um tratador de falhas ao gravar: este deixa os avisos com o Revit.</summary>
    private sealed class KeepFailures : IFailuresPreprocessor
    {
        public FailureProcessingResult PreprocessFailures(FailuresAccessor failuresAccessor) => FailureProcessingResult.Continue;
    }
}
