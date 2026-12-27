using Autodesk.Revit.DB;
using Autodesk.Revit.DB.Structure;
using Reacao.Interop.Revit;

namespace Reacao.Revit;

/// <summary>Cria e atualiza no Revit as barras do <see cref="RevitPlan"/> e as fundações do pacote. Precisa de transação aberta; nada é apagado.</summary>
internal sealed partial class ModelWriter(Document doc, RevitPackage package)
{
    private readonly FamilyTypes _types = new(doc, package);
    private readonly List<string> _warnings = [];
    private readonly SortedSet<string> _materialsCreated = new(StringComparer.Ordinal);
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
            var instance = Create(bar, _types.Get(bar, _warnings));
            BarNumbers.Set(instance, bar.Id);
            if (bar.Mark.Length > 0)
                instance.get_Parameter(BuiltInParameter.ALL_MODEL_MARK)?.Set(bar.Mark);
            Finish(instance, bar);
        }

        foreach (var bar in plan.Update)
        {
            var instance = existing[bar.Id];
            var type = _types.Get(bar, _warnings);
            if (instance.Symbol.Id != type.Id)
                instance.ChangeTypeId(type.Id);
            if (Move(instance, bar))
                Finish(instance, bar);
            else
                _warnings.Add($"Barra {bar.Id}: era pilar vertical no Revit e ficou inclinada (ou o contrário); refaça à mão.");
        }

        Slabs();
        Pedestals();
        BarNumbers.RaiseMark(doc, package.LastNumber);
        if (_materialsCreated.Count > 0)
            _warnings.Add($"Materiais criados no projeto, com as propriedades do Reação e a aparência do material da família: {string.Join(", ", _materialsCreated)}.");
        if (plan.Create.Concat(plan.Update).Any(b => b.ReleasesAtStart is not null || b.ReleasesAtEnd is not null))
            _warnings.Add("As liberações das pontas não foram gravadas no Revit: ficam no modelo analítico, que o add-in ainda não escreve.");
        return _warnings;
    }

    /// <summary>Pilaretes das fundações, como pilares de concreto que não contam entre as barras.</summary>
    private void Pedestals()
    {
        foreach (var slab in package.Slabs.Where(s => s.Foundation))
        {
            var here = ModelReader.Pedestal(doc, slab.Number);
            if (slab.Pedestal is not { } wanted)
            {
                if (here is not null)
                    _warnings.Add($"{NameOf(slab.Number, foundation: true)}: não tem mais pilarete no Reação; apague o do Revit.");
                continue;
            }

            if (!_types.Has(wanted))
            {
                _warnings.Add($"{NameOf(slab.Number, foundation: true)}: carregue uma família de pilar retangular de concreto e receba de novo; o pilarete ficou de fora.");
                continue;
            }

            var type = _types.Get(wanted, _warnings);
            if (here is null)
            {
                here = Create(wanted, type);
                BarNumbers.Set(here, wanted.Id);
            }
            else
            {
                if (here.Symbol.Id != type.Id)
                    here.ChangeTypeId(type.Id);
                Move(here, wanted);
            }

            Finish(here, wanted);
        }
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
        var grids = collector.OfClass(typeof(Grid)).Cast<Grid>().GroupBy(g => g.Name, StringComparer.OrdinalIgnoreCase).ToDictionary(g => g.Key, g => g.First(), StringComparer.OrdinalIgnoreCase);
        var strays = package.Grids.Where(g => grids.TryGetValue(g.Name, out var here) && !Follows(here, g)).Select(g => g.Name).ToList();
        if (strays.Count > 0)
            _warnings.Add($"Eixos {string.Join(", ", strays)}: já existem no Revit em outro lugar e ficaram onde estavam, e a estrutura sai sem eles nas folhas. Renomeie os do Revit e receba de novo.");
        foreach (var g in package.Grids.Where(g => !grids.ContainsKey(g.Name)))
        {
            using var line = Line.CreateBound(Feet(new(g.StartX, g.StartY, 0)), Feet(new(g.EndX, g.EndY, 0)));
            using var grid = Grid.Create(doc, line);
            grid.Name = g.Name;
            // O eixo nasce com a altura do primeiro pavimento, e só aparece nas plantas que ele atravessa.
            if (package.Levels.Count > 0)
                grid.SetVerticalExtents(ModelReader.ToFeet(package.Levels.Min(l => l.Elevation) - 2), ModelReader.ToFeet(package.Levels.Max(l => l.Elevation) + 2));
        }
    }

    /// <summary>Se o eixo do Revit passa pelas duas pontas do eixo do pacote.</summary>
    private static bool Follows(Grid here, RevitGrid grid) => here.Curve is not Line line || new[] { (grid.StartX, grid.StartY), (grid.EndX, grid.EndY) }
        .All(p => (Feet(new(p.Item1, p.Item2, 0)) - new XYZ(line.Origin.X, line.Origin.Y, 0)).CrossProduct(line.Direction).GetLength() < ModelReader.ToFeet(RevitPlan.Tolerance));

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
        // A barra do tipo Brace o Revit gruda na peça em que ela encosta e tira do lugar: a diagonal vai como viga com uso de contraventamento.
        var instance = doc.Create.NewFamilyInstance(line, type, Nearest(start.Z), bar.Kind == RevitBarKind.Column ? StructuralType.Column : StructuralType.Beam);
        if (bar.Kind == RevitBarKind.Brace)
        {
            // Sem o recuo que o Revit dá à viga que chega noutra: quem corta a diagonal é a ligação.
            foreach (var tip in new[] { 0, 1 })
                StructuralFramingUtils.DisallowJoinAtEnd(instance, tip);
        }

        return instance;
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

    private Material MaterialFor(RevitMaterial wanted, Material? look) =>
        _materials.FirstOrDefault(m => new RevitMaterial(m.Name, wanted.Kind).Matches(wanted)) ?? CreateMaterial(wanted, look);

    /// <summary>Cria o material com as propriedades do Reação; a aparência e as hachuras vêm do material da família.</summary>
    private Material CreateMaterial(RevitMaterial wanted, Material? look)
    {
        var material = look?.Duplicate(wanted.Name) ?? (Material)doc.GetElement(Material.Create(doc, wanted.Name));
        // As propriedades mecânicas do outro material não valem para este.
        material.ClearMaterialAspect(MaterialAspect.Structural);
        if (wanted.ElasticModulus > 0 || wanted.Fck > 0)
        {
            using var collector = new FilteredElementCollector(doc);
            var used = collector.OfClass(typeof(PropertySetElement)).Select(e => e.Name).ToHashSet(StringComparer.OrdinalIgnoreCase);
            var name = wanted.Name;
            for (var i = 2; used.Contains(name); i++)
                name = $"{wanted.Name} ({i})";
            using var asset = new StructuralAsset(name, wanted.Kind switch
            {
                RevitMaterialKind.Concrete or RevitMaterialKind.PrecastConcrete => StructuralAssetClass.Concrete,
                RevitMaterialKind.Steel or RevitMaterialKind.Aluminum => StructuralAssetClass.Metal,
                RevitMaterialKind.Timber => StructuralAssetClass.Wood,
                _ => StructuralAssetClass.Generic,
            });
            static double Stress(double v) => UnitUtils.ConvertToInternalUnits(v, UnitTypeId.KilonewtonsPerSquareMeter);
            asset.Behavior = StructuralBehavior.Isotropic;
            if (wanted.ElasticModulus > 0)
                asset.SetYoungModulus(Stress(wanted.ElasticModulus));
            if (wanted.ShearModulus > 0)
                asset.SetShearModulus(Stress(wanted.ShearModulus));
            if (wanted.ElasticModulus > 0 && wanted.ShearModulus > 0 && wanted.ElasticModulus / (2 * wanted.ShearModulus) - 1 is > 0 and < 0.5 and var poisson)
                asset.SetPoissonRatio(poisson);
            if (wanted.UnitWeight > 0)
                asset.Density = UnitUtils.ConvertToInternalUnits(wanted.UnitWeight * 1000 / 9.80665, UnitTypeId.KilogramsPerCubicMeter);
            if (wanted.ThermalExpansion > 0)
                asset.SetThermalExpansionCoefficient(wanted.ThermalExpansion);
            if (wanted.Fck > 0 && asset.StructuralAssetClass == StructuralAssetClass.Concrete)
                asset.ConcreteCompression = Stress(wanted.Fck * 1000);
            if (asset.StructuralAssetClass == StructuralAssetClass.Metal)
                (asset.MinimumYieldStress, asset.MinimumTensileStrength) = (Stress(wanted.Fy), Stress(wanted.Fu));
            if (wanted.Kind == RevitMaterialKind.Steel && wanted.Fy <= 0)
                _warnings.Add($"Material {wanted.Name}: o pacote não traz o escoamento nem a ruptura do aço; complete no Revit antes de calcular nele.");
            if (wanted.ElasticModulus <= 0)
                _warnings.Add($"Material {wanted.Name}: o pacote não traz o módulo de elasticidade; complete no Revit antes de calcular nele.");
            material.SetMaterialAspectByPropertySet(MaterialAspect.Structural, PropertySetElement.Create(doc, asset).Id);
        }
        // O que fica sob a capa da laje aliviada é só o nome do sistema, não um material para calcular.
        else if (package.Slabs.All(l => l.LowerMaterial != wanted.Name))
        {
            _warnings.Add($"Material {wanted.Name}: o pacote não traz as propriedades mecânicas; complete no Revit antes de calcular nele.");
        }

        _materials.Add(material);
        _materialsCreated.Add(wanted.Name);
        return material;
    }

    /// <summary>Material, justificação e giro, depois de a barra estar no lugar.</summary>
    private void Finish(FamilyInstance instance, RevitBar bar)
    {
        var material = MaterialFor(package.MaterialOf(bar), ModelReader.MaterialElementOf(doc, instance));
        if (instance.get_Parameter(BuiltInParameter.STRUCTURAL_MATERIAL_PARAM) is { IsReadOnly: false } p)
            p.Set(material.Id);

        var turned = ModelReader.IsTurned(instance);
        if (bar.Kind != RevitBarKind.Column && instance.get_Parameter(BuiltInParameter.Z_JUSTIFICATION) is { IsReadOnly: false } z)
        {
            z.Set((int)(bar.Justification switch
            {
                RevitJustification.Top => turned ? ZJustification.Bottom : ZJustification.Top,
                RevitJustification.Bottom => turned ? ZJustification.Top : ZJustification.Bottom,
                _ => ZJustification.Center,
            }));
        }

        if (bar.Kind != RevitBarKind.Column)
        {
            // Os afastamentos do Revit acompanham o giro da seção.
            foreach (var (value, parameter) in new[] { (bar.Offset, BuiltInParameter.Z_OFFSET_VALUE), (bar.Side, BuiltInParameter.Y_OFFSET_VALUE) })
            {
                if (instance.get_Parameter(parameter) is { IsReadOnly: false } offset && (value != 0 || Math.Abs(offset.AsDouble()) > 1e-9))
                    offset.Set(ModelReader.ToFeet(turned ? -value : value));
            }
        }

        foreach (var (tip, cut, parameter) in new[] { (0, bar.CutAtStart, BuiltInParameter.START_EXTENSION), (1, bar.CutAtEnd, BuiltInParameter.END_EXTENSION) })
        {
            if (cut == 0 || instance.StructuralType == StructuralType.Column)
                continue;
            // A ponta unida a outra peça não aceita o recuo.
            StructuralFramingUtils.DisallowJoinAtEnd(instance, tip);
            doc.Regenerate();
            if (instance.get_Parameter(parameter) is { IsReadOnly: false } extension)
                extension.Set(-ModelReader.ToFeet(cut));
        }

        // Na viga o Revit só aceita o contraventamento horizontal; os outros dois viram "Outro".
        if ((bar.Purlin || bar.Kind == RevitBarKind.Brace) && instance.get_Parameter(BuiltInParameter.INSTANCE_STRUCT_USAGE_PARAM) is { IsReadOnly: false } usage)
            usage.Set((int)(bar.Purlin ? StructuralInstanceUsage.Purlin : StructuralInstanceUsage.HorizontalBracing));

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
                // O Revit recusa giro de mais de uma volta.
                rotation.Set(Math.IEEERemainder(value, 2 * Math.PI));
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
