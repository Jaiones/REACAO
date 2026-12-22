using Autodesk.Revit.DB;
using Autodesk.Revit.DB.Structure;
using Reacao.Interop.Revit;

namespace Reacao.Revit;

/// <summary>Cria e atualiza no Revit as barras do <see cref="RevitPlan"/>. Precisa de transação aberta; nada é apagado.</summary>
internal sealed class ModelWriter(Document doc, RevitPackage package, IReadOnlyList<LoadedType> types)
{
    private readonly List<string> _warnings = [];
    private readonly SortedSet<string> _materialsMissing = new(StringComparer.Ordinal);
    private List<Level> _levels = [];
    private List<Material> _materials = [];

    public List<string> Apply(RevitPlan plan)
    {
        References();
        _levels = ModelReader.Levels(doc);
        if (_levels.Count == 0)
            _levels = [Level.Create(doc, 0)];
        using (var collector = new FilteredElementCollector(doc))
            _materials = collector.OfClass(typeof(Material)).Cast<Material>().ToList();

        // Cópias trazem o número da original: vale a mais antiga, como na leitura.
        var existing = ModelReader.Bars(doc).Select(b => (Bar: b, Number: BarNumbers.Of(b))).Where(x => x.Number is not null)
            .GroupBy(x => x.Number!.Value).ToDictionary(g => g.Key, g => g.First().Bar);
        foreach (var bar in plan.Create)
        {
            var instance = Create(bar, TypeOf(bar));
            BarNumbers.Set(instance, bar.Id);
            Finish(instance, bar);
        }

        foreach (var bar in plan.Update)
        {
            var instance = existing[bar.Id];
            var type = TypeOf(bar);
            if (instance.Symbol.Id != type.Id)
                instance.ChangeTypeId(type.Id);
            if (Move(instance, bar))
                Finish(instance, bar);
            else
                _warnings.Add($"Barra {bar.Id}: era pilar vertical no Revit e ficou inclinada (ou o contrário); refaça à mão.");
        }

        BarNumbers.RaiseMark(doc, package.LastNumber);
        if (_materialsMissing.Count > 0)
            _warnings.Add($"Materiais que não existem no projeto do Revit; as barras ficaram com o da família: {string.Join(", ", _materialsMissing)}.");
        if (plan.Create.Concat(plan.Update).Any(b => b.ReleasesAtStart is not null || b.ReleasesAtEnd is not null))
            _warnings.Add("As liberações das pontas não foram gravadas no Revit: ficam no modelo analítico, que o add-in ainda não escreve.");
        return _warnings;
    }

    /// <summary>Níveis e eixos que faltam, pelo nome. Os que já existem não mudam de lugar.</summary>
    private void References()
    {
        var levels = ModelReader.Levels(doc).ToDictionary(l => l.Name, StringComparer.OrdinalIgnoreCase);
        foreach (var l in package.Levels)
        {
            if (!levels.TryGetValue(l.Name, out var here))
                Level.Create(doc, ModelReader.ToFeet(l.Elevation)).Name = l.Name;
            else if (Math.Abs(ModelReader.ToMeters(here.ProjectElevation) - l.Elevation) > RevitPlan.Tolerance)
                _warnings.Add($"Nível {l.Name}: {ModelReader.ToMeters(here.ProjectElevation):0.###} m no Revit e {l.Elevation:0.###} m no Reação; mantido o do Revit.");
        }

        using var collector = new FilteredElementCollector(doc);
        var grids = collector.OfClass(typeof(Grid)).Select(g => g.Name).ToHashSet(StringComparer.OrdinalIgnoreCase);
        foreach (var g in package.Grids.Where(g => !grids.Contains(g.Name)))
        {
            using var line = Line.CreateBound(Feet(new(g.StartX, g.StartY, 0)), Feet(new(g.EndX, g.EndY, 0)));
            Grid.Create(doc, line).Name = g.Name;
        }
    }

    private FamilySymbol TypeOf(RevitBar bar)
    {
        var section = package.SectionOf(bar);
        var category = bar.Kind == RevitBarKind.Column ? BuiltInCategory.OST_StructuralColumns : BuiltInCategory.OST_StructuralFraming;
        var symbol = types.FirstOrDefault(t => t.Section.Matches(section) && t.Symbol.Category?.BuiltInCategory == category)?.Symbol
            ?? throw new System.IO.InvalidDataException($"A seção {bar.Section} não tem família de {(bar.Kind == RevitBarKind.Column ? "pilar" : "quadro")} estrutural carregada. Nada foi mudado.");
        if (!symbol.IsActive)
            symbol.Activate();
        return symbol;
    }

    private FamilyInstance Create(RevitBar bar, FamilySymbol type)
    {
        var (start, end) = (Feet(bar.Start), Feet(bar.End));
        if (bar.Kind == RevitBarKind.Column && IsVertical(start, end))
        {
            var column = doc.Create.NewFamilyInstance(start.Z < end.Z ? start : end, type, Nearest(Math.Min(start.Z, end.Z)), StructuralType.Column);
            SetHeights(column, start, end);
            return column;
        }

        using var line = Line.CreateBound(start, end);
        return doc.Create.NewFamilyInstance(line, type, Nearest(start.Z), bar.Kind switch
        {
            RevitBarKind.Column => StructuralType.Column,
            RevitBarKind.Brace => StructuralType.Brace,
            _ => StructuralType.Beam,
        });
    }

    private bool Move(FamilyInstance instance, RevitBar bar)
    {
        var (start, end) = (Feet(bar.Start), Feet(bar.End));
        switch (instance.Location)
        {
            case LocationCurve location:
                using (var line = Line.CreateBound(start, end))
                    location.Curve = line;
                return true;
            case LocationPoint location when IsVertical(start, end):
                location.Point = new XYZ(start.X, start.Y, location.Point.Z);
                SetHeights(instance, start, end);
                return true;
            default:
                return false;
        }
    }

    /// <summary>Material, justificação e giro, depois de a barra estar no lugar.</summary>
    private void Finish(FamilyInstance instance, RevitBar bar)
    {
        var wanted = package.MaterialOf(bar);
        var kind = wanted.Kind;
        var material = _materials.FirstOrDefault(m => new RevitMaterial(m.Name, kind).Matches(wanted));
        if (material is null)
            _materialsMissing.Add(bar.Material);
        else if (instance.get_Parameter(BuiltInParameter.STRUCTURAL_MATERIAL_PARAM) is { IsReadOnly: false } p)
            p.Set(material.Id);

        if (bar.Kind != RevitBarKind.Column && instance.get_Parameter(BuiltInParameter.Z_JUSTIFICATION) is { IsReadOnly: false } z)
        {
            z.Set((int)(bar.Justification switch
            {
                RevitJustification.Top => ZJustification.Top,
                RevitJustification.Bottom => ZJustification.Bottom,
                _ => ZJustification.Center,
            }));
        }

        doc.Regenerate();
        Turn(instance, bar);
    }

    private void Turn(FamilyInstance instance, RevitBar bar)
    {
        if (ModelReader.EndsOf(instance) is not { } ends)
            return;
        var direction = (ends.End - ends.Start).Normalize();
        var wanted = new XYZ(bar.Up.X, bar.Up.Y, bar.Up.Z);
        var up = ModelReader.UpOf(instance, direction);
        var angle = Math.Atan2(direction.DotProduct(up.CrossProduct(wanted)), up.DotProduct(wanted));
        if (Math.Abs(angle) < 1e-4)
            return;
        if (instance.Location is LocationPoint)
        {
            using var axis = Line.CreateBound(ends.Start, ends.End);
            ElementTransformUtils.RotateElement(doc, instance.Id, axis, angle);
            doc.Regenerate();
        }
        else if (instance.get_Parameter(BuiltInParameter.STRUCTURAL_BEND_DIR_ANGLE) is { IsReadOnly: false } rotation)
        {
            // O sentido do giro do Revit é conferido pela leitura: se piorou, vai para o outro lado.
            var before = rotation.AsDouble();
            foreach (var value in new[] { before + angle, before - angle })
            {
                rotation.Set(value);
                doc.Regenerate();
                if (ModelReader.UpOf(instance, direction).DotProduct(wanted) > 0.9999)
                    return;
            }
        }

        if (ModelReader.UpOf(instance, direction).DotProduct(wanted) <= 0.9999)
            _warnings.Add($"Barra {bar.Id}: confira o giro da seção no Revit.");
    }

    private void SetHeights(FamilyInstance column, XYZ a, XYZ b)
    {
        var (bottom, top) = (Math.Min(a.Z, b.Z), Math.Max(a.Z, b.Z));
        var (low, high) = (Nearest(bottom), Nearest(top));
        column.get_Parameter(BuiltInParameter.FAMILY_BASE_LEVEL_PARAM).Set(low.Id);
        column.get_Parameter(BuiltInParameter.FAMILY_TOP_LEVEL_PARAM).Set(high.Id);
        column.get_Parameter(BuiltInParameter.FAMILY_BASE_LEVEL_OFFSET_PARAM).Set(bottom - low.ProjectElevation);
        column.get_Parameter(BuiltInParameter.FAMILY_TOP_LEVEL_OFFSET_PARAM).Set(top - high.ProjectElevation);
    }

    private Level Nearest(double z) => _levels.MinBy(l => Math.Abs(l.ProjectElevation - z))!;

    private static bool IsVertical(XYZ a, XYZ b) => Math.Abs(a.X - b.X) < 1e-3 && Math.Abs(a.Y - b.Y) < 1e-3;

    internal static XYZ Feet(RevitPoint p) => new(ModelReader.ToFeet(p.X), ModelReader.ToFeet(p.Y), ModelReader.ToFeet(p.Z));
}
