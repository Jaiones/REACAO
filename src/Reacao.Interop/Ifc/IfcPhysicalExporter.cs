using System.Globalization;
using GeometryGym.Ifc;
using Reacao.Core.Model;

namespace Reacao.Interop.Ifc;

/// <summary>Laço do contorno da seção, em metros, centrado no centroide: u no y local da barra e v no z local.</summary>
public sealed record SectionLoop(IReadOnlyList<(double U, double V)> Points, bool IsHole);

/// <summary>
/// IFC físico, para compatibilizar com arquitetura e instalações (arquivo separado do modelo analítico): barras como
/// <c>IfcColumn</c>, <c>IfcBeam</c> ou <c>IfcMember</c> extrudadas com o contorno real do perfil, lajes e paredes
/// (<c>IfcSlab</c>, <c>IfcWall</c>) extrudadas na espessura com as aberturas, e fundações (<c>IfcFooting</c>) como caixa
/// a × b × h sob os pilares. Cada peça leva nome, a seção ou espessura e o material. Nada de cálculo vai neste arquivo.
/// </summary>
public static class IfcPhysicalExporter
{
    /// <param name="model">O modelo.</param>
    /// <param name="outline">Contorno de cada seção (o catálogo, pelo Editor); nulo = retângulo pelos limites da seção.</param>
    /// <param name="name">Nome do projeto no arquivo.</param>
    public static IfcExportResult Export(StructuralModel model, Func<Section, IReadOnlyList<SectionLoop>?> outline, string name = "Reação")
    {
        ArgumentNullException.ThrowIfNull(model);
        ArgumentNullException.ThrowIfNull(outline);
        var warnings = new List<string>();
        var db = new DatabaseIfc(GeometryGym.Ifc.ModelView.Ifc4NotAssigned);
        var building = new IfcBuilding(db, name);
        _ = new IfcProject(building, name, IfcUnitAssignment.Length.Metre);
        var storey = new IfcBuildingStorey(building, "Estrutura", 0);
        var byMaterial = new Dictionary<Material, (IfcMaterial Ifc, List<IfcDefinitionSelect> Elements)>();

        void Add(IfcProduct element, Material m)
        {
            if (!byMaterial.TryGetValue(m, out var entry))
                byMaterial[m] = entry = (new IfcMaterial(db, m.Name) { Category = Category(m.Kind) }, []);
            entry.Elements.Add(element);
        }

        IfcLocalPlacement Place(Vector3 at, Vector3 z, Vector3 x) =>
            new(storey.ObjectPlacement, new IfcAxis2Placement3D(Point(db, at), Direction(db, z), Direction(db, x)));

        IfcProductDefinitionShape Extrusion(IfcProfileDef profile, double depth) =>
            new(new IfcShapeRepresentation(new IfcExtrudedAreaSolid(profile, new IfcAxis2Placement3D(new IfcCartesianPoint(db, 0, 0, 0)), depth)));

        var missing = 0;
        foreach (var m in model.Members.OrderBy(m => m.Id))
        {
            var loops = outline(m.Section) ?? Rectangle(m.Section);
            if (loops is null)
            {
                missing++;
                continue;
            }

            var a = m.LocalAxes();
            var x = new Vector3(a[0, 0], a[0, 1], a[0, 2]);
            var y = new Vector3(a[1, 0], a[1, 1], a[1, 2]);
            // Placement: z ao longo da barra (direção da extrusão), x no y local; o v do perfil cai então no z local.
            var placement = Place(new Vector3(m.Start.X, m.Start.Y, m.Start.Z), x, y);
            // Peça física de nó a nó (trechos rígidos fazem parte dela).
            var length = Math.Sqrt(Math.Pow(m.End.X - m.Start.X, 2) + Math.Pow(m.End.Y - m.Start.Y, 2) + Math.Pow(m.End.Z - m.Start.Z, 2));
            var shape = Extrusion(Profile(db, m.Section.Name, loops), length);
            IfcBuiltElement element = Math.Abs(x.Z) > 0.999 ? new IfcColumn(storey, placement, shape)
                : Math.Abs(x.Z) < 1e-3 ? new IfcBeam(storey, placement, shape)
                : new IfcMember(storey, placement, shape);
            element.Name = $"Barra {m.Id}";
            element.ObjectType = m.Section.Name;
            Add(element, m.Material);
        }

        if (missing > 0)
            warnings.Add($"{missing} barra(s) sem contorno da seção nem limites: não exportadas.");

        foreach (var p in model.Plates.OrderBy(p => p.Id))
        {
            var o = p.Outline[0];
            var z = PlaneGeometry.Normal(p.Outline);
            var x = p.Outline[1] - o;
            x = (x - z * Vector3.Dot(x, z)).Normalized();
            var y = Vector3.Cross(z, x);
            List<(double, double)> Flat(IReadOnlyList<Vector3> polygon) => polygon.Select(v => (Vector3.Dot(v - o, x), Vector3.Dot(v - o, y))).ToList();
            var loops = new List<SectionLoop> { new(Flat(p.Outline), false) };
            loops.AddRange((p.Openings ?? []).Select(h => new SectionLoop(Flat(h), true)));
            // A placa do modelo é o plano médio: o sólido começa meia espessura abaixo.
            var placement = Place(o - z * (p.Thickness / 2), z, x);
            var shape = Extrusion(Profile(db, $"{p.Thickness * 100:0.#} cm", loops), p.Thickness);
            IfcBuiltElement element = p.Kind == PlateKind.Wall ? new IfcWall(storey, placement, shape) : new IfcSlab(storey, placement, shape);
            element.Name = p.Name ?? $"{(p.Kind == PlateKind.Wall ? "Parede" : "Laje")} {p.Id}";
            element.ObjectType = $"{p.Thickness * 100:0.#} cm";
            Add(element, p.Material);
            if (p.System is not null || p.Regions is { Count: > 0 })
                warnings.Add($"Placa {p.Id}: sólido maciço na espessura (nervuras, vigotas e regiões não são desenhadas).");
        }

        foreach (var f in model.Foundations.OrderBy(f => f.Id))
        {
            var nodes = f.Columns.Select(c => model.FindNode(c.Node)).Where(n => n is not null).ToList();
            if (nodes.Count == 0)
                continue;
            var c = new Vector3(nodes.Average(n => n!.X) + f.OffsetX, nodes.Average(n => n!.Y) + f.OffsetY, nodes.Min(n => n!.Z) - f.H);
            var x = new Vector3(Math.Cos(f.Rotation), Math.Sin(f.Rotation), 0);
            var box = new List<SectionLoop> { new([(-f.A / 2, -f.B / 2), (f.A / 2, -f.B / 2), (f.A / 2, f.B / 2), (-f.A / 2, f.B / 2)], false) };
            var footing = new IfcFooting(storey, Place(c, new Vector3(0, 0, 1), x), Extrusion(Profile(db, $"{f.A:0.##} x {f.B:0.##} x {f.H:0.##}", box), f.H))
            {
                Name = $"Fundação {f.Id}",
                PredefinedType = f.Kind == FoundationKind.PileCap ? IfcFootingTypeEnum.PILE_CAP
                    : f.Kind == FoundationKind.CombinedFooting ? IfcFootingTypeEnum.FOOTING_BEAM : IfcFootingTypeEnum.PAD_FOOTING,
            };
            Add(footing, new Material($"C{f.Fck / 1000:0}", 0) { Kind = MaterialKind.CastInPlaceConcrete });
        }

        foreach (var (ifc, elements) in byMaterial.Values)
            _ = new IfcRelAssociatesMaterial(ifc, elements);
        return new IfcExportResult(db.ToString(FormatIfcSerialization.STEP), warnings);
    }

    private static string Category(MaterialKind kind) => kind switch
    {
        MaterialKind.Steel => "steel",
        MaterialKind.CastInPlaceConcrete or MaterialKind.PrecastConcrete => "concrete",
        MaterialKind.Timber => "wood",
        MaterialKind.Aluminum => "aluminium",
        MaterialKind.Masonry => "masonry",
        _ => "",
    };

    // Sem contorno: retângulo pelos limites da seção, centrado no centroide (u no y local, v no z local).
    private static IReadOnlyList<SectionLoop>? Rectangle(Section s) =>
        s.Bounds is { } b && b.YMax > b.YMin && b.ZMax > b.ZMin
            ? [new([(b.YMin, b.ZMin), (b.YMax, b.ZMin), (b.YMax, b.ZMax), (b.YMin, b.ZMax)], false)]
            : null;

    private static IfcProfileDef Profile(DatabaseIfc db, string name, IReadOnlyList<SectionLoop> loops)
    {
        IfcPolyline Closed(IReadOnlyList<(double U, double V)> pts) =>
            new(db, pts.Append(pts[0]).Select(p => Tuple.Create(p.U, p.V)));
        var outer = loops.First(l => !l.IsHole);
        var holes = loops.Where(l => l.IsHole).Select(l => (IfcCurve)Closed(l.Points)).ToList();
        return holes.Count == 0
            ? new IfcArbitraryClosedProfileDef(name, Closed(outer.Points))
            : new IfcArbitraryProfileDefWithVoids(name, Closed(outer.Points), holes);
    }

    private static IfcCartesianPoint Point(DatabaseIfc db, Vector3 v) => new(db, v.X, v.Y, v.Z);

    private static IfcDirection Direction(DatabaseIfc db, Vector3 v) => new(db, v.X, v.Y, v.Z);
}
