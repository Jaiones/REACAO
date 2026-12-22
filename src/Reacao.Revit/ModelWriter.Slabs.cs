using Autodesk.Revit.DB;
using Autodesk.Revit.DB.Structure;
using Reacao.Interop.Revit;

namespace Reacao.Revit;

/// <summary>
/// Lajes maciças como piso e sapatas e blocos como laje de fundação do Revit: serve a qualquer tamanho sem depender de família carregada, e o contorno
/// se edita como o de qualquer laje. As estacas usam a família de estaca do projeto.
/// </summary>
internal sealed partial class ModelWriter
{
    private readonly List<(Floor Floor, List<List<XYZ>> Loops)> _reshape = [];

    /// <summary>Cria e atualiza as lajes e fundações do pacote; o contorno que mudou fica para <see cref="Reshape"/>.</summary>
    private void Slabs()
    {
        var existing = ModelReader.Slabs(doc);
        var noType = new List<string>();
        foreach (var slab in package.Slabs)
        {
            var loops = slab.Openings.Prepend(slab.Outline).Select(l => l.Select(Feet).ToList()).ToList();
            var top = loops[0][0].Z;
            var here = existing.FirstOrDefault(f => BarNumbers.Of(f) == slab.Number && ModelReader.IsFoundation(f) == slab.Foundation);
            if (SlabType(slab, here) is not { } type)
            {
                noType.Add(NameOf(slab.Number, slab.Foundation));
                continue;
            }

            if (here is null)
            {
                try
                {
                    here = Floor.Create(doc, loops.Select(l => CurveLoop.Create(Edges(l))).ToList(), type.Id, Nearest(top).Id);
                }
                catch (Autodesk.Revit.Exceptions.ApplicationException e)
                {
                    // Contorno que o Revit recusa, como abertura encostada na borda: as outras peças seguem.
                    _warnings.Add($"{NameOf(slab.Number, slab.Foundation)}: o Revit não aceitou o contorno ({e.Message}).");
                    continue;
                }

                BarNumbers.Set(here, slab.Number);
                // A marca é o nome que a etiqueta de piso mostra na planta.
                if (!slab.Foundation)
                    here.get_Parameter(BuiltInParameter.ALL_MODEL_MARK)?.Set($"L{slab.Number}");
            }
            else
            {
                if (here.GetTypeId() != type.Id)
                    here.ChangeTypeId(type.Id);
                var old = LoopsOf(here);
                if (old.Count != loops.Count || !Pair(old, loops).All(p => Same(p.Old, p.Wanted)))
                    _reshape.Add((here, loops));
            }

            // Nasce como arquitetônica, e o Revit só aceita vergalhão na estrutural.
            here.get_Parameter(BuiltInParameter.FLOOR_PARAM_IS_STRUCTURAL).Set(1);
            var level = (Level)doc.GetElement(here.LevelId);
            here.get_Parameter(BuiltInParameter.FLOOR_HEIGHTABOVELEVEL_PARAM).Set(top - level.ProjectElevation);
            if (slab.Piles.Count > 0)
                Piles(slab, here);
        }

        if (noType.Count > 0)
            _warnings.Add($"{string.Join(", ", noType)}: o projeto não tem tipo de piso ou de laje de fundação para copiar. Carregue um e receba de novo.");
    }

    /// <summary>
    /// Leva o contorno e as aberturas das lajes e fundações que mudaram de tamanho ou de lugar às linhas do próprio esboço, para as cotas continuarem
    /// presas às faces. O Revit só abre o esboço fora de transação.
    /// </summary>
    public List<string> Reshape()
    {
        var warnings = new List<string>();
        foreach (var (floor, wanted) in _reshape)
        {
            var name = NameOf(BarNumbers.Of(floor) ?? 0, ModelReader.IsFoundation(floor));
            using var scope = new SketchEditScope(doc, name);
            try
            {
                var loops = LoopsOf(floor);
                if (loops.Count != wanted.Count)
                    throw new InvalidOperationException("o número de aberturas mudou");
                var pairs = Pair(loops, wanted);
                if (pairs.Any(p => p.Old.Count != p.Wanted.Count))
                    throw new InvalidOperationException("o número de lados mudou");
                scope.Start(floor.SketchId);
                using (var transaction = new Transaction(doc, name))
                {
                    transaction.Start();
                    var sketch = (Sketch)doc.GetElement(floor.SketchId);
                    var lines = sketch.GetAllElements().Select(doc.GetElement).OfType<ModelCurve>().ToList();
                    // Todas as linhas achadas antes de mover a primeira, que muda as vizinhas.
                    var moves = pairs.SelectMany(p =>
                    {
                        var target = Match(p.Old, p.Wanted).Select(q => new XYZ(q.X, q.Y, p.Old[0].Z)).ToList();
                        return p.Old.Select((from, i) => (Line: lines.First(l => Joins(l.GeometryCurve, from, p.Old[(i + 1) % p.Old.Count])), From: target[i], To: target[(i + 1) % target.Count]));
                    }).ToList();
                    foreach (var (line, from, to) in moves)
                    {
                        using var edge = Line.CreateBound(from, to);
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

    /// <summary>
    /// Dá a forma das sapatas piramidais com os pontos da própria laje: o topo plano fica, e os cantos da base descem à altura da
    /// borda. Vai depois do contorno, numa transação própria.
    /// </summary>
    public List<string> Slope()
    {
        var warnings = new List<string>();
        var floors = ModelReader.Slabs(doc);
        foreach (var slab in package.Slabs)
        {
            if (floors.Find(f => BarNumbers.Of(f) == slab.Number && ModelReader.IsFoundation(f) == slab.Foundation) is not { } floor)
                continue;
            var editor = floor.GetSlabShapeEditor();
            var plateau = slab.Plateau.Select(Feet).ToList();
            var drop = ModelReader.ToFeet(slab.Thickness - slab.EdgeThickness);
            var wanted = plateau.Concat(slab.Outline.Select(Feet).Select(p => p - XYZ.BasisZ * drop)).ToList();
            var here = editor.IsEnabled ? editor.SlabShapeVertices.Cast<SlabShapeVertex>().Select(v => v.Position).ToList() : [];
            if (plateau.Count == 0 ? !editor.IsEnabled : here.Count == wanted.Count && wanted.All(w => here.Exists(h => h.DistanceTo(w) < ModelReader.ToFeet(0.001))))
                continue;
            try
            {
                if (editor.IsEnabled)
                    editor.ResetSlabShape();
                if (plateau.Count == 0)
                    continue;
                doc.Regenerate();
                editor.Enable();
                // Só depois de regenerar a laje aceita pontos.
                doc.Regenerate();
                editor = floor.GetSlabShapeEditor();
                var top = editor.AddPoints(plateau).ToList();
                doc.Regenerate();
                for (var i = 0; i < top.Count; i++)
                    editor.AddSplitLine(top[i], top[(i + 1) % top.Count]);
                foreach (var corner in editor.SlabShapeVertices.Cast<SlabShapeVertex>().Where(v => v.VertexType == SlabShapeVertexType.Corner).ToList())
                {
                    editor.AddSplitLine(corner, editor.SlabShapeVertices.Cast<SlabShapeVertex>().Where(v => v.VertexType == SlabShapeVertexType.Interior).MinBy(v => Flat(v.Position - corner.Position).GetLength())!);
                    editor.ModifySubElement(corner, -drop);
                }
            }
            catch (Autodesk.Revit.Exceptions.ApplicationException e)
            {
                warnings.Add($"{NameOf(slab.Number, slab.Foundation)}: o Revit não deu a forma piramidal ({e.Message}).");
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
            return layers is { LayerCount: 1 } && layers.VariableLayerIndex == (slab.EdgeThickness > 0 ? 0 : -1) && Math.Abs(layers.GetWidth() - thickness) < ModelReader.ToFeet(0.0005)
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
        var name = $"{(slab.Foundation ? "Fundação" : "Laje")} {slab.Thickness * 1000:0} mm {slab.Material}{(slab.EdgeThickness > 0 ? " piramidal" : "")}";
        var free = name;
        for (var i = 2; types.Exists(t => t.Name == free); i++)
            free = $"{name} ({i})";
        var type = (FloorType)source.Duplicate(free);
        using var structure = CompoundStructure.CreateSingleLayerCompoundStructure(MaterialFunctionAssignment.Structure, thickness, material.Id);
        // Laje só aceita camada sem acabamento de borda, e a estrutura nova vem com o das paredes.
        structure.EndCap = EndCapCondition.NoEndCap;
        structure.StructuralMaterialIndex = 0;
        // Camada variável: o topo desce nas bordas e o fundo continua plano.
        if (slab.EdgeThickness > 0)
            structure.VariableLayerIndex = 0;
        type.SetCompoundStructure(structure);
        return type;
    }

    /// <summary>Estacas do bloco, com o topo na face de baixo dele. As que sobram ficam, com aviso.</summary>
    private void Piles(RevitSlab slab, Floor cap)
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
            Embed(pile, cap);
        }

        if (here.Count > slab.Piles.Count)
            _warnings.Add($"Fundação {slab.Number}: há {here.Count - slab.Piles.Count} estaca(s) a mais no Revit; apague as que não servem.");
    }

    /// <summary>A cabeça da estaca recorta o bloco: aparece nos cortes, e o concreto não conta duas vezes.</summary>
    private void Embed(FamilyInstance pile, Floor cap)
    {
        try
        {
            doc.Regenerate();
            if (!JoinGeometryUtils.AreElementsJoined(doc, pile, cap))
                JoinGeometryUtils.JoinGeometry(doc, pile, cap);
            if (!JoinGeometryUtils.IsCuttingElementInJoin(doc, pile, cap))
                JoinGeometryUtils.SwitchJoinOrder(doc, pile, cap);
        }
        catch (Autodesk.Revit.Exceptions.ApplicationException e)
        {
            _warnings.Add($"{NameOf(BarNumbers.Of(cap) ?? 0, foundation: true)}: a estaca não recorta o bloco ({e.Message}).");
        }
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

    private static string NameOf(int number, bool foundation) => $"{(foundation ? "Fundação" : "Laje")} {number}";

    /// <summary>O contorno e depois as aberturas: o Revit não garante a ordem no esboço.</summary>
    private List<List<XYZ>> LoopsOf(Floor floor)
    {
        static double Size(List<XYZ> loop) => (loop.Max(p => p.X) - loop.Min(p => p.X)) * (loop.Max(p => p.Y) - loop.Min(p => p.Y));
        return ((Sketch)doc.GetElement(floor.SketchId)).Profile.Cast<CurveArray>().Select(l => l.Cast<Curve>().Select(c => c.GetEndPoint(0)).ToList())
            .OrderByDescending(Size).ToList();
    }

    /// <summary>Contorno com contorno e cada abertura com a mais perto dela; as listas têm o mesmo tamanho.</summary>
    private static List<(List<XYZ> Old, List<XYZ> Wanted)> Pair(List<List<XYZ>> old, List<List<XYZ>> wanted)
    {
        var (pairs, left) = (new List<(List<XYZ>, List<XYZ>)> { (old[0], wanted[0]) }, old.Skip(1).ToList());
        foreach (var opening in wanted.Skip(1))
        {
            var nearest = left.MinBy(o => Flat(Center(o) - Center(opening)).GetLength())!;
            left.Remove(nearest);
            pairs.Add((nearest, opening));
        }

        return pairs;
    }

    private static XYZ Center(List<XYZ> points) => points.Aggregate(XYZ.Zero, (a, b) => a + b) / points.Count;

    private static bool Same(List<XYZ> old, List<XYZ> wanted) =>
        old.Count == wanted.Count && old.Zip(Match(old, wanted)).All(p => Flat(p.First - p.Second).GetLength() < ModelReader.ToFeet(0.0005));

    /// <summary>Os cantos pedidos na ordem dos que existem: o Revit pode começar por outro canto ou correr ao contrário.</summary>
    private static List<XYZ> Match(List<XYZ> old, List<XYZ> wanted)
    {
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
