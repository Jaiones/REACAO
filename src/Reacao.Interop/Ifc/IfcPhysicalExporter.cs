using GeometryGym.Ifc;
using Reacao.Core.Model;

namespace Reacao.Interop.Ifc;

/// <summary>Laço do contorno da seção, em metros, centrado no centroide: u no y local da barra e v no z local.</summary>
public sealed record SectionLoop(IReadOnlyList<(double U, double V)> Points, bool IsHole);

/// <summary>Tipo da peça de ligação no IFC físico.</summary>
public enum PhysicalPieceKind
{
    /// <summary>Chapa ou enrijecedor (<c>IfcPlate</c>).</summary>
    Plate,

    /// <summary>Perfil adicional, como mísula ou console (<c>IfcMember</c>).</summary>
    Profile,

    /// <summary>Grupo de parafusos (<c>IfcMechanicalFastener</c> BOLT).</summary>
    Bolt,

    /// <summary>Grupo de chumbadores (<c>IfcMechanicalFastener</c> ANCHORBOLT).</summary>
    AnchorBolt,

    /// <summary>Cordão de solda (<c>IfcFastener</c> WELD).</summary>
    Weld,
}

/// <summary>Peça de ligação como faces planas em coordenadas globais (m), cada face com os vértices em ordem.</summary>
public sealed record PhysicalPiece(PhysicalPieceKind Kind, string Name, string Material, IReadOnlyList<Vector3[]> Faces);

/// <summary>
/// Ligação no IFC físico: as peças e o corte de cada barra no nó da ligação (m ao longo da barra a partir do nó; negativo =
/// a barra passa do nó, como no prolongamento).
/// </summary>
public sealed record PhysicalConnection(int Id, int Node, IReadOnlyList<PhysicalPiece> Pieces, IReadOnlyList<(int Member, double Cut)> Cuts);

/// <summary>
/// IFC físico, para compatibilizar com arquitetura e instalações (arquivo separado do modelo analítico): barras como
/// <c>IfcColumn</c>, <c>IfcBeam</c> ou <c>IfcMember</c> extrudadas com o contorno real do perfil e cortadas nas ligações,
/// lajes e paredes (<c>IfcSlab</c>, <c>IfcWall</c>) extrudadas na espessura com aberturas, nervuras, capitéis e rebaixos,
/// fundações (<c>IfcFooting</c>) como caixa a × b × h sob os pilares, com as estacas (<c>IfcPile</c>), e cada ligação como
/// <c>IfcElementAssembly</c> com chapas, parafusos e soldas. Cada peça leva nome e material. Nada de cálculo vai neste arquivo.
/// </summary>
public static class IfcPhysicalExporter
{
    /// <summary>Trecho de estaca desenhado sob o bloco (m): o modelo não guarda o comprimento da estaca.</summary>
    public const double PileStub = 1.0;

    /// <param name="model">O modelo.</param>
    /// <param name="outline">Contorno de cada seção (o catálogo, pelo Editor); nulo = retângulo pelos limites da seção.</param>
    /// <param name="name">Nome do projeto no arquivo.</param>
    /// <param name="connections">Peças das ligações (a geometria vem do projeto de ligações, pela tela); nulo = sem ligações.</param>
    /// <param name="rebars">
    /// Armaduras com posição (as do pacote do Revit, <c>RevitRebars</c>: detalhamento do Concreto ou armadura gravada), desenhadas
    /// como <c>IfcReinforcingBar</c> dentro do elemento; nulo = só o texto da armadura adotada.
    /// </param>
    public static IfcExportResult Export(StructuralModel model, Func<Section, IReadOnlyList<SectionLoop>?> outline, string name = "Reação",
        IReadOnlyList<PhysicalConnection>? connections = null, Revit.RevitPackage? rebars = null)
    {
        ArgumentNullException.ThrowIfNull(model);
        ArgumentNullException.ThrowIfNull(outline);
        var warnings = new List<string>();
        var db = new DatabaseIfc(GeometryGym.Ifc.ModelView.Ifc4NotAssigned);
        var building = new IfcBuilding(db, name);
        _ = new IfcProject(building, name, IfcUnitAssignment.Length.Metre);
        var storey = new IfcBuildingStorey(building, "Estrutura", 0);
        var byMaterial = new Dictionary<(string, MaterialKind), (IfcMaterial Ifc, List<IfcDefinitionSelect> Elements)>();

        void Add(IfcProduct element, string material, MaterialKind kind)
        {
            if (!byMaterial.TryGetValue((material, kind), out var entry))
                byMaterial[(material, kind)] = entry = (new IfcMaterial(db, material) { Category = Category(kind) }, []);
            entry.Elements.Add(element);
        }

        IfcLocalPlacement Place(Vector3 at, Vector3 z, Vector3 x) =>
            new(storey.ObjectPlacement, new IfcAxis2Placement3D(Point(db, at), Direction(db, z), Direction(db, x)));

        IfcProductDefinitionShape Extrusion(IfcProfileDef profile, double depth, double from = 0) =>
            new(new IfcShapeRepresentation(new IfcExtrudedAreaSolid(profile, new IfcAxis2Placement3D(new IfcCartesianPoint(db, 0, 0, from)), depth)));

        // Corte de cada barra em cada ponta (m a partir do nó).
        var cuts = new Dictionary<(int Member, int Node), double>();
        foreach (var c in connections ?? [])
        foreach (var (member, cut) in c.Cuts)
            cuts[(member, c.Node)] = cut;

        var missing = 0;
        var drawn = new Dictionary<(bool Plate, int Id), IfcBuiltElement>();
        var footings = new Dictionary<int, IfcFooting>();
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
            var start = cuts.GetValueOrDefault((m.Id, m.Start.Id));
            var end = cuts.GetValueOrDefault((m.Id, m.End.Id));
            // Peça física de nó a nó (trechos rígidos fazem parte dela), menos os cortes das ligações.
            var length = (new Vector3(m.End.X, m.End.Y, m.End.Z) - new Vector3(m.Start.X, m.Start.Y, m.Start.Z)).Length - start - end;
            if (length <= 0)
                continue;
            // Placement: z ao longo da barra (direção da extrusão), x no y local; o v do perfil cai então no z local.
            // Disposição da seção (ponto de inserção, deslocamentos): a peça vai para onde ela está de fato, como no Revit (viga
            // com o topo no nível da laje). shortcut: deslocamento da ponta inicial nas duas pontas; o eixo inclinado por
            // deslocamentos diferentes nas pontas fica paralelo à linha dos nós.
            var shift = m.Placement is { IsNeutral: false } sp && (sp.Point == InsertionPoint.Centroid || m.Section.Bounds is not null)
                ? sp.AxisOffsets(m, m.Section.Bounds).Start : Vector3.Zero;
            var placement = Place(new Vector3(m.Start.X, m.Start.Y, m.Start.Z) + shift + x * start, x, y);
            var shape = Extrusion(Profile(db, m.Section.Name, loops), length);
            // Classe pela função da barra; sem função, pela direção (vertical = pilar, horizontal = viga).
            var role = m.Design?.Role ?? MemberRole.Generic;
            IfcBuiltElement element = role switch
            {
                MemberRole.Column => new IfcColumn(storey, placement, shape) { PredefinedType = IfcColumnTypeEnum.COLUMN },
                MemberRole.Beam => new IfcBeam(storey, placement, shape) { PredefinedType = IfcBeamTypeEnum.BEAM },
                MemberRole.Brace or MemberRole.Tie => new IfcMember(storey, placement, shape) { PredefinedType = IfcMemberTypeEnum.BRACE },
                MemberRole.Purlin => new IfcMember(storey, placement, shape) { PredefinedType = IfcMemberTypeEnum.PURLIN },
                _ when Math.Abs(x.Z) > 0.999 => new IfcColumn(storey, placement, shape) { PredefinedType = IfcColumnTypeEnum.COLUMN },
                _ when Math.Abs(x.Z) < 1e-3 => new IfcBeam(storey, placement, shape) { PredefinedType = IfcBeamTypeEnum.BEAM },
                _ => new IfcMember(storey, placement, shape) { PredefinedType = IfcMemberTypeEnum.MEMBER },
            };
            element.Name = $"Barra {m.Id}";
            element.ObjectType = m.Section.Name;
            Add(element, m.Material.Name, m.Material.Kind);
            // Furos na alma: abertura extrudada no y local, que atravessa só a alma (o furo fica entre as mesas). A posição conta
            // do início da barra deformável; shortcut: trecho rígido inicial tomado como ao longo do eixo.
            var through = m.Section.Bounds is { } b ? 2 * (b.YMax - b.YMin) + 0.1 : 2.0;
            foreach (var o in m.WebOpenings)
            {
                IfcProfileDef hole = o.Shape == WebOpeningShape.Circle ? new IfcCircleProfileDef(db, "Furo", o.Width / 2)
                    : o.CornerRadius > 0 ? new IfcRoundedRectangleProfileDef(db, "Furo", o.Width, o.Height, o.CornerRadius)
                    : new IfcRectangleProfileDef(db, "Furo", o.Width, o.Height);
                var at = new IfcAxis2Placement3D(new IfcCartesianPoint(db, -through / 2, o.Offset, o.Position + m.OffsetAtStart.Length - start),
                    new IfcDirection(db, 1, 0, 0), new IfcDirection(db, 0, 0, 1));
                // Perfil do furo: x ao longo da barra, y = −z local (o furo é simétrico, o centro já está no deslocamento).
                var solid = new IfcExtrudedAreaSolid(hole, at, new IfcDirection(db, 0, 0, 1), through);
                _ = new IfcOpeningElement(element, new IfcLocalPlacement(placement, new IfcAxis2Placement3D(new IfcCartesianPoint(db, 0, 0, 0))),
                    new IfcProductDefinitionShape(new IfcShapeRepresentation(solid))) { Name = "Furo na alma" };
            }
            drawn[(false, m.Id)] = element;
        }

        if (missing > 0)
            warnings.Add($"{missing} barra(s) sem contorno da seção nem limites: não exportadas.");

        foreach (var p in model.Plates.OrderBy(p => p.Id))
            Plate(p);

        foreach (var f in model.Foundations.OrderBy(f => f.Id))
            Footing(f);

        foreach (var c in connections ?? [])
            Connection(c);

        var withBars = Bars();
        Reinforcement();

        foreach (var (ifc, elements) in byMaterial.Values)
            _ = new IfcRelAssociatesMaterial(ifc, elements);
        return new IfcExportResult(db.ToString(FormatIfcSerialization.STEP), warnings);

        // Barras com posição (pacote do Revit): uma IfcReinforcingBar por posição (mesma marca, bitola e forma), com um tubo
        // (IfcSweptDiskSolid) por barra repetida, dentro do elemento que ela arma. Devolve os elementos que ganharam barras.
        HashSet<(bool Plate, int Id)> Bars()
        {
            var done = new HashSet<(bool, int)>();
            if (rebars is null)
                return done;
            // Barra (false, id), laje (true, id) ou fundação (nula, id).
            var sets = rebars.Rebars.Select(r => (Plate: (bool?)false, Id: r.Bar, Rebar: r))
                .Concat(rebars.Slabs.SelectMany(s => s.Rebars.Select(r => (Plate: s.Foundation ? null : (bool?)true, Id: s.Number, Rebar: r)))).ToList();
            var lost = 0;
            foreach (var (plate, id, r) in sets)
            {
                IfcElement? host = plate is { } p ? drawn.GetValueOrDefault((p, id)) : footings.GetValueOrDefault(id);
                if (host is null)
                {
                    lost++;
                    continue;
                }

                var items = Paths(r).Select(path => new IfcSweptDiskSolid(Polyline(db, path), r.Diameter / 2)).ToList();
                var body = new IfcShapeRepresentation(items[0]);
                foreach (var more in items.Skip(1))
                    body.Items.Add(more);
                // Posicionamento relativo ao do elemento (regra OJP001 da buildingSMART), com as barras em coordenadas globais.
                var bar = new IfcReinforcingBar(host, new IfcLocalPlacement(host.ObjectPlacement, Inverse(db, host.ObjectPlacement)),
                    new IfcProductDefinitionShape(body))
                {
                    Name = r.Mark,
                    ObjectType = string.Format(System.Globalization.CultureInfo.GetCultureInfo("pt-BR"), "Ø {0:0.#} mm", r.Diameter * 1000),
                    NominalDiameter = r.Diameter,
                    CrossSectionArea = Math.PI * r.Diameter * r.Diameter / 4,
                    BarLength = Length(r),
                    PredefinedType = r.Stirrup ? IfcReinforcingBarTypeEnum.LIGATURE : IfcReinforcingBarTypeEnum.MAIN,
                };
                Add(bar, r.Steel, MaterialKind.Steel);
                if (plate is { } q)
                    done.Add((q, id));
            }

            if (lost > 0)
                warnings.Add($"{lost} posição(ões) de armadura sem o elemento no IFC físico: não desenhadas.");
            return done;
        }

        // Armadura adotada: vai como texto no elemento (Reacao_Reinforcement); as barras só são desenhadas onde há posição (Bars).
        void Reinforcement()
        {
            var br = System.Globalization.CultureInfo.GetCultureInfo("pt-BR"); // bitola em mm com vírgula, como no projeto
            string Bars(BarSet b) => string.Format(br, "{0} Ø {1:0.#} mm", b.Count, b.Diameter * 1000);
            string Mesh(SlabBars b) => string.Format(br, "Ø {0:0.#} mm c/ {1:0.#} cm", b.Diameter * 1000, b.Spacing * 100);
            var count = 0;
            void Set(bool plate, int id, IEnumerable<(string Name, string? Value)> values)
            {
                var props = values.Where(v => v.Value is not null)
                    .Select(v => (IfcProperty)new IfcPropertySingleValue(db, v.Name, new IfcLabel(v.Value!))).ToList();
                if (props.Count == 0 || !drawn.TryGetValue((plate, id), out var e))
                    return;
                _ = new IfcPropertySet(e, IfcNames.ReinforcementSet, props);
                if (!withBars.Contains((plate, id)))
                    count++;
            }

            foreach (var r in model.Reinforcements)
                Set(false, r.Member, [("Inferior", r.Bottom is { } b ? Bars(b) : null), ("Superior", r.Top is { } t ? Bars(t) : null),
                    ("Longitudinal", r.Longitudinal is { } l ? Bars(l) : null),
                    ("Estribos", r.Stirrups is { } st ? string.Format(br, "Ø {0:0.#} mm c/ {1:0.#} cm, {2} ramos", st.Diameter * 1000, st.Spacing * 100, st.Legs) : null)]);
            foreach (var r in model.SlabReinforcements)
                Set(true, r.Plate, [("Inferior X", r.BottomX is { } bx ? Mesh(bx) : null), ("Inferior Y", r.BottomY is { } by ? Mesh(by) : null),
                    ("Superior X", r.TopX is { } tx ? Mesh(tx) : null), ("Superior Y", r.TopY is { } ty ? Mesh(ty) : null)]);
            if (count > 0)
                warnings.Add($"{count} armadura(s) adotada(s) vão só como texto no elemento (Reacao_Reinforcement): sem detalhamento (calcule o modelo), as barras não têm posição para desenhar.");
        }

        void Plate(Plate p)
        {
            var o = p.Outline[0];
            var z = PlaneGeometry.Normal(p.Outline);
            var x = p.Outline[1] - o;
            x = (x - z * Vector3.Dot(x, z)).Normalized();
            var y = Vector3.Cross(z, x);
            List<(double U, double V)> Flat(IReadOnlyList<Vector3> polygon) => polygon.Select(v => (Vector3.Dot(v - o, x), Vector3.Dot(v - o, y))).ToList();
            var wall = p.Kind == PlateKind.Wall;
            var label = p.Name ?? $"{(wall ? "Parede" : "Laje")} {p.Id}";
            var outer = Flat(p.Outline);
            var holes = (p.Openings ?? []).Select(Flat).ToList();
            var regions = p.Regions ?? [];
            var recesses = regions.Where(r => r.Kind == SlabRegionKind.Recess && r.Offset is not null).ToList();
            // a placa do modelo é o plano médio, salvo o alinhamento do desenho (formato 52); as camadas descem da face de cima
            var top = p.Thickness / 2 + p.MidPlaneOffset;

            // Cada camada sobe de "from" até "from + depth" na normal da placa.
            IfcBuiltElement Piece(string name, string piece, IReadOnlyList<SectionLoop> loops, double from, double depth)
            {
                var shape = Extrusion(Profile(db, piece, loops), depth, from);
                IfcBuiltElement e = wall ? new IfcWall(storey, Place(o, z, x), shape) { PredefinedType = IfcWallTypeEnum.SOLIDWALL }
                    : new IfcSlab(storey, Place(o, z, x), shape) { PredefinedType = IfcSlabTypeEnum.FLOOR };
                e.Name = name;
                e.ObjectType = piece;
                Add(e, p.Material.Name, p.Material.Kind);
                return e;
            }

            var s = p.System;
            var ribbed = s is { Type: SlabType.Ribbed or SlabType.Lattice or SlabType.PrecastJoist or SlabType.PrestressedJoist }
                         && s.RibSpacing > 0 && s.RibWidth > 0 && s.Topping > 0 && s.TotalHeight > s.Topping;
            var layer = ribbed ? s!.Topping!.Value : p.Thickness;
            List<SectionLoop> main = [new(outer, false), .. holes.Concat(recesses.Select(r => Flat(r.Outline))).Select(h => new SectionLoop(h, true))];
            drawn[(true, p.Id)] = Piece(label, ribbed ? $"capa {layer * 100:0.#} cm" : $"{p.Thickness * 100:0.#} cm", main, top - layer, layer);

            if (s is not null && s.Type != SlabType.Solid && !ribbed)
                warnings.Add($"Placa {p.Id}: sólido maciço na espessura (tipo {s.Type} sem as medidas de nervura, capa e altura).");

            if (ribbed)
            {
                var total = s!.TotalHeight!.Value;
                var depth = total - layer;
                var solidZones = regions.Where(r => r.Kind == SlabRegionKind.Solid).Select(r => Flat(r.Outline)).ToList();
                var drops = regions.Where(r => r.Kind == SlabRegionKind.Drop).Select(r => Flat(r.Outline)).ToList();
                var direction = s.Direction ?? p.LocalAxisX ?? x;
                var d = (Vector3.Dot(direction, x), Vector3.Dot(direction, y));
                var dirs = s.TwoWay ? new[] { d, (-d.Item2, d.Item1) } : [d];
                var ribs = 0;
                foreach (var dir in dirs)
                foreach (var rib in Ribs(outer, [.. holes, .. solidZones, .. drops, .. recesses.Select(r => Flat(r.Outline))], dir, s.RibSpacing!.Value, s.RibWidth!.Value))
                    Piece($"{label}: nervura {++ribs}", $"nervura {s.RibWidth * 100:0.#} x {depth * 100:0.#} cm", [new(rib, false)], top - total, depth);

                foreach (var (zone, i) in solidZones.Select((zone, i) => (zone, i)))
                    Piece($"{label}: maciça {i + 1}", "região maciça", [new(zone, false)], top - total, depth);
            }

            foreach (var (r, i) in regions.Select((r, i) => (r, i)))
            {
                if (r.Kind == SlabRegionKind.Drop && r.Thickness > layer)
                    Piece($"{label}: capitel {i + 1}", $"capitel {r.Thickness * 100:0.#} cm", [new(Flat(r.Outline), false)], top - r.Thickness.Value,
                        r.Thickness.Value - layer);
                else if (r.Kind == SlabRegionKind.Recess && r.Offset is { } offset)
                    Piece($"{label}: rebaixo {i + 1}", $"rebaixo {offset * 100:0.#} cm", [new(Flat(r.Outline), false)], top - layer + offset, layer);
            }

            if (p.Tendons is { Count: > 0 })
                warnings.Add($"Placa {p.Id}: cabos de protensão não são desenhados.");
        }

        // Sapata piramidal (formato 43): base A × B, faces verticais até h0, quatro panos até o topo plano em H, que é o
        // pilar mais a folga (nula = 2,5 cm, o padrão do Concreto). Coordenadas no sistema da sapata (eixo a, centro da base).
        IfcProductDefinitionShape Pyramid(Foundation f)
        {
            var (cos, sin) = (Math.Cos(f.Rotation), Math.Sin(f.Rotation));
            var (oa, ob) = (f.OffsetX * cos + f.OffsetY * sin, -f.OffsetX * sin + f.OffsetY * cos);
            var (col, margin) = (f.Columns[0], f.TopMargin ?? 0.025);
            var (ta, tb) = (col.Ap / 2 + margin, col.Bp / 2 + margin);
            Vector3[] Ring(double x0, double y0, double ha, double hb, double z) =>
                [new(x0 - ha, y0 - hb, z), new(x0 + ha, y0 - hb, z),
                 new(x0 + ha, y0 + hb, z), new(x0 - ha, y0 + hb, z)];
            var bottom = Ring(0, 0, f.A / 2, f.B / 2, 0);
            var edge = Ring(0, 0, f.A / 2, f.B / 2, f.EdgeHeight!.Value);
            var top = Ring(-oa, -ob, ta, tb, f.H);
            List<Vector3[]> faces = [[bottom[0], bottom[3], bottom[2], bottom[1]], top];
            for (var i = 0; i < 4; i++)
            {
                var j = (i + 1) % 4;
                faces.Add([bottom[i], bottom[j], edge[j], edge[i]]);
                faces.Add([edge[i], edge[j], top[j], top[i]]);
            }

            return new IfcProductDefinitionShape(new IfcShapeRepresentation(FaceSet(db, faces)));
        }

        void Footing(Foundation f)
        {
            var nodes = f.Columns.Select(c => model.FindNode(c.Node)).OfType<Node>().ToList();
            if (nodes.Count == 0)
                return;
            var c = new Vector3(nodes.Average(n => n.X) + f.OffsetX, nodes.Average(n => n.Y) + f.OffsetY, nodes.Min(n => n.Z) - f.H);
            var x = new Vector3(Math.Cos(f.Rotation), Math.Sin(f.Rotation), 0);
            var up = new Vector3(0, 0, 1);
            var box = new List<SectionLoop> { new([(-f.A / 2, -f.B / 2), (f.A / 2, -f.B / 2), (f.A / 2, f.B / 2), (-f.A / 2, f.B / 2)], false) };
            var concrete = $"C{f.Fck / 1000:0}";
            var body = f.IsSloped && f.Columns.Count == 1 ? Pyramid(f) : Extrusion(Profile(db, $"{f.A:0.##} x {f.B:0.##} x {f.H:0.##}", box), f.H);
            var footing = new IfcFooting(storey, Place(c, up, x), body)
            {
                Name = $"Fundação {f.Id}",
                PredefinedType = f.Kind == FoundationKind.PileCap ? IfcFootingTypeEnum.PILE_CAP
                    : f.Kind == FoundationKind.CombinedFooting ? IfcFootingTypeEnum.FOOTING_BEAM : IfcFootingTypeEnum.PAD_FOOTING,
            };
            Add(footing, concrete, MaterialKind.CastInPlaceConcrete);
            footings[f.Id] = footing;
            if (f.Kind != FoundationKind.PileCap || f.Piles is null || f.PileDiameter is not { } diameter)
                return;
            var y = Vector3.Cross(up, x);
            foreach (var (pile, i) in f.Piles.Select((pile, i) => (pile, i)))
            {
                var at = c + x * pile.X + y * pile.Y - up * PileStub;
                var e = new IfcPile(storey, Place(at, up, x), Extrusion(new IfcCircleProfileDef(db, $"Ø {diameter * 100:0.#} cm", diameter / 2), PileStub))
                {
                    Name = $"Fundação {f.Id}: estaca {i + 1}",
                    ObjectType = $"Ø {diameter * 100:0.#} cm",
                };
                Add(e, concrete, MaterialKind.CastInPlaceConcrete);
            }

            warnings.Add($"Fundação {f.Id}: estacas desenhadas só no primeiro {PileStub:0.#} m (o comprimento não está no modelo).");
        }

        void Connection(PhysicalConnection c)
        {
            if (model.FindNode(c.Node) is null || c.Pieces.Count == 0)
                return;
            var origin = new IfcLocalPlacement(storey.ObjectPlacement, new IfcAxis2Placement3D(new IfcCartesianPoint(db, 0, 0, 0)));
            var assembly = new IfcElementAssembly(storey, origin, null)
            {
                Name = $"Ligação {c.Id}",
                PredefinedType = IfcElementAssemblyTypeEnum.ACCESSORY_ASSEMBLY,
            };
            foreach (var piece in c.Pieces)
            {
                // As faces já estão em coordenadas globais.
                var placement = new IfcLocalPlacement(origin, new IfcAxis2Placement3D(new IfcCartesianPoint(db, 0, 0, 0)));
                var shape = new IfcProductDefinitionShape(new IfcShapeRepresentation(FaceSet(db, piece.Faces)));
                IfcElement e = piece.Kind switch
                {
                    PhysicalPieceKind.Plate => new IfcPlate(assembly, placement, shape) { PredefinedType = IfcPlateTypeEnum.SHEET },
                    PhysicalPieceKind.Profile => new IfcMember(assembly, placement, shape) { PredefinedType = IfcMemberTypeEnum.MEMBER },
                    PhysicalPieceKind.Bolt => new IfcMechanicalFastener(assembly, placement, shape) { PredefinedType = IfcMechanicalFastenerTypeEnum.BOLT },
                    PhysicalPieceKind.AnchorBolt => new IfcMechanicalFastener(assembly, placement, shape) { PredefinedType = IfcMechanicalFastenerTypeEnum.ANCHORBOLT },
                    _ => new IfcFastener(assembly, placement, shape) { PredefinedType = IfcFastenerTypeEnum.WELD },
                };
                e.Name = $"Ligação {c.Id}: {piece.Name}";
                Add(e, piece.Material, MaterialKind.Steel);
            }
        }
    }

    /// <summary>
    /// Nervuras (vigotas) de largura <paramref name="width"/> a cada <paramref name="spacing"/>, na direção
    /// <paramref name="dir"/>, recortadas pelo contorno e pelos vazios (aberturas, regiões maciças, capitéis e rebaixos), no plano (u, v).
    /// </summary>
    internal static IEnumerable<List<(double U, double V)>> Ribs(IReadOnlyList<(double U, double V)> outer, IReadOnlyList<List<(double U, double V)>> voids,
        (double U, double V) dir, double spacing, double width)
    {
        var len = Math.Sqrt(dir.U * dir.U + dir.V * dir.V);
        var d = (U: dir.U / len, V: dir.V / len);
        var n = (U: -d.V, V: d.U);
        double S((double U, double V) p) => p.U * n.U + p.V * n.V;
        double T((double U, double V) p) => p.U * d.U + p.V * d.V;
        var polygons = new[] { outer }.Concat(voids).ToList();
        var lo = outer.Min(S);
        var hi = outer.Max(S);
        // Nervuras centradas na largura perpendicular a elas.
        var count = (int)Math.Floor((hi - lo) / spacing);
        var first = lo + (hi - lo - (count - 1) * spacing) / 2;
        for (var k = 0; k < count; k++)
        {
            var s = first + k * spacing;
            var ts = new List<double>();
            foreach (var poly in polygons)
            for (var i = 0; i < poly.Count; i++)
            {
                var (p, q) = (poly[i], poly[(i + 1) % poly.Count]);
                var (sp, sq) = (S(p), S(q));
                if ((sp > s) == (sq > s))
                    continue;
                var t = (s - sp) / (sq - sp);
                ts.Add(T(p) + t * (T(q) - T(p)));
            }

            ts.Sort();
            // Par a par (par-ímpar): dentro do contorno e fora dos vazios.
            for (var i = 0; i + 1 < ts.Count; i += 2)
            {
                if (ts[i + 1] - ts[i] < width)
                    continue;
                (double U, double V) At(double t, double off) => (d.U * t + n.U * (s + off), d.V * t + n.V * (s + off));
                yield return [At(ts[i], -width / 2), At(ts[i + 1], -width / 2), At(ts[i + 1], width / 2), At(ts[i], width / 2)];
            }
        }
    }

    // Vértices comuns entre faces indexados uma vez só (arquivo menor).
    private static IfcPolygonalFaceSet FaceSet(DatabaseIfc db, IReadOnlyList<Vector3[]> faces)
    {
        var index = new Dictionary<(long, long, long), int>();
        var points = new List<Tuple<double, double, double>>();
        int Of(Vector3 v)
        {
            var key = ((long)Math.Round(v.X * 1e6), (long)Math.Round(v.Y * 1e6), (long)Math.Round(v.Z * 1e6));
            if (!index.TryGetValue(key, out var i))
            {
                index[key] = i = points.Count + 1;
                points.Add(Tuple.Create(Math.Round(v.X, 6), Math.Round(v.Y, 6), Math.Round(v.Z, 6)));
            }

            return i;
        }

        var indexed = faces.Select(f => f.Select(Of).ToList())
            .Select(f => f.Where((v, i) => v != f[(i + 1) % f.Count]).ToList()) // sem vértice repetido em seguida
            .Where(f => f.Distinct().Count() >= 3)
            .Select(f => new IfcIndexedPolygonalFace(db, f)).ToList();
        return new IfcPolygonalFaceSet(new IfcCartesianPointList3D(db, points), indexed);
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
        // O último ponto é o mesmo objeto do primeiro (regra GEM111 da buildingSMART), e pontos repetidos em seguida saem.
        IfcPolyline Closed(IReadOnlyList<(double U, double V)> pts)
        {
            var points = pts.Where((p, i) => i == 0 || Math.Abs(p.U - pts[i - 1].U) > 1e-9 || Math.Abs(p.V - pts[i - 1].V) > 1e-9)
                .Select(p => new IfcCartesianPoint(db, p.U, p.V)).ToList();
            if (points.Count > 1 && Same(points[^1], points[0]))
                points.RemoveAt(points.Count - 1);
            return new IfcPolyline([.. points, points[0]]);
        }

        static bool Same(IfcCartesianPoint a, IfcCartesianPoint b) =>
            Math.Abs(a.Coordinates[0] - b.Coordinates[0]) < 1e-9 && Math.Abs(a.Coordinates[1] - b.Coordinates[1]) < 1e-9;
        var outer = loops.First(l => !l.IsHole);
        var holes = loops.Where(l => l.IsHole).Select(l => (IfcCurve)Closed(l.Points)).ToList();
        return holes.Count == 0
            ? new IfcArbitraryClosedProfileDef(name, Closed(outer.Points))
            : new IfcArbitraryProfileDefWithVoids(name, Closed(outer.Points), holes);
    }

    private static IfcCartesianPoint Point(DatabaseIfc db, Vector3 v) => new(db, v.X, v.Y, v.Z);

    private static IfcDirection Direction(DatabaseIfc db, Vector3 v) => new(db, v.X, v.Y, v.Z);

    /// <summary>
    /// Eixos das barras de uma posição, uma por repetição: reta (dois pontos), estribo (polígono fechado pelo primeiro ponto) ou
    /// estribo circular (24 lados em volta do centro, no plano normal à direção).
    /// shortcut: ganchos e dobras não entram (o eixo vai de canto a canto); acrescentar quando a coordenação pedir.
    /// </summary>
    internal static IEnumerable<List<Vector3>> Paths(Revit.RevitRebar r)
    {
        var d = new Vector3(r.Direction.X, r.Direction.Y, r.Direction.Z);
        d = d.Length > 0 ? d.Normalized() : new Vector3(0, 0, 1);
        List<Vector3> axis;
        if (r.Radius > 0)
        {
            var c = new Vector3(r.Points[0].X, r.Points[0].Y, r.Points[0].Z);
            var u = Vector3.Cross(d, Math.Abs(d.Z) < 0.9 ? new Vector3(0, 0, 1) : new Vector3(1, 0, 0)).Normalized();
            var v = Vector3.Cross(d, u);
            axis = [.. Enumerable.Range(0, 24).Select(i => c + u * (r.Radius * Math.Cos(i * Math.PI / 12)) + v * (r.Radius * Math.Sin(i * Math.PI / 12)))];
            axis.Add(axis[0]);
        }
        else
        {
            axis = r.Points.Select(p => new Vector3(p.X, p.Y, p.Z)).ToList();
            if (r.Stirrup && axis.Count > 2)
                axis = Rounded(axis, BendRadius * r.Diameter, d * r.Diameter);
        }

        for (var i = 0; i < r.Count; i++)
        {
            var shift = d * (r.Spacing * i);
            yield return axis.Select(p => p + shift).ToList();
        }
    }

    /// <summary>Raio de dobra do estribo no eixo, em diâmetros (o tubo não passa em canto vivo de polígono fechado).</summary>
    private const double BendRadius = 2.5;

    /// <summary>Comprimento da barra pelo eixo das posições (cantos do estribo, sem o arredondamento do desenho).</summary>
    private static double Length(Revit.RevitRebar r)
    {
        if (r.Radius > 0)
            return 2 * Math.PI * r.Radius;
        var p = r.Points.Select(q => new Vector3(q.X, q.Y, q.Z)).ToList();
        if (r.Stirrup && p.Count > 2)
            p.Add(p[0]);
        return p.Zip(p.Skip(1), (a, b) => (b - a).Length).Sum();
    }

    /// <summary>
    /// Estribo: polígono com cada canto trocado por um arco de raio <paramref name="radius"/> (4 trechos), que termina no
    /// começo deslocado de <paramref name="overlap"/> (as pontas se sobrepõem, como no gancho; tubo em percurso fechado não
    /// é sólido válido para os leitores de IFC).
    /// </summary>
    private static List<Vector3> Rounded(List<Vector3> corners, double radius, Vector3 overlap)
    {
        var n = corners.Count;
        var path = new List<Vector3>();
        for (var i = 0; i < n; i++)
        {
            var (prev, c, next) = (corners[(i + n - 1) % n], corners[i], corners[(i + 1) % n]);
            var (u, v) = ((prev - c).Normalized(), (next - c).Normalized());
            var half = Math.Acos(Math.Clamp(Vector3.Dot(u, v), -1, 1)) / 2;
            var cut = Math.Min(radius / Math.Tan(half), Math.Min((prev - c).Length, (next - c).Length) / 2);
            var (a, b) = (c + u * cut, c + v * cut);
            // Bézier quadrática pelo canto: tangente às duas pernas, perto do arco para cantos de 90°.
            for (var k = 0; k <= 4; k++)
            {
                var t = k / 4.0;
                path.Add(a * ((1 - t) * (1 - t)) + c * (2 * t * (1 - t)) + b * (t * t));
            }
        }

        path.Add(path[0] + overlap);
        return path;
    }

    /// <summary>Polilinha da diretriz; fechada, termina na mesma instância do primeiro ponto (regra GEM111).</summary>
    private static IfcPolyline Polyline(DatabaseIfc db, List<Vector3> path)
    {
        var closed = path.Count > 2 && (path[^1] - path[0]).Length < 1e-9;
        var points = (closed ? path.Take(path.Count - 1) : path).Select(q => Point(db, q)).ToList();
        return new IfcPolyline(closed ? [.. points, points[0]] : points);
    }

    /// <summary>Posicionamento que desfaz a cadeia <paramref name="placement"/>: um ponto global fica no mesmo lugar dentro dele.</summary>
    private static IfcAxis2Placement3D Inverse(DatabaseIfc db, IfcObjectPlacement placement)
    {
        // Cadeia até o global: p = o + x·px + y·py + z·pz em cada nível.
        var (o, x, y, z) = (Vector3.Zero, new Vector3(1, 0, 0), new Vector3(0, 1, 0), new Vector3(0, 0, 1));
        for (var p = placement as IfcLocalPlacement; p is not null; p = p.PlacementRelTo as IfcLocalPlacement)
        {
            if (p.RelativePlacement is not IfcAxis2Placement3D a)
                continue;
            static Vector3 V(IfcDirection? d, Vector3 fallback) => d is null ? fallback
                : new Vector3(d.DirectionRatioX, d.DirectionRatioY, double.IsNaN(d.DirectionRatioZ) ? 0 : d.DirectionRatioZ).Normalized();
            var lz = V(a.Axis, new Vector3(0, 0, 1));
            var lx = V(a.RefDirection, Math.Abs(lz.X) < 0.9 ? new Vector3(1, 0, 0) : new Vector3(0, 1, 0));
            lx = (lx - lz * Vector3.Dot(lx, lz)).Normalized();
            var ly = Vector3.Cross(lz, lx);
            var lo = a.Location is { } l ? new Vector3(l.CoordinateX, l.CoordinateY, double.IsNaN(l.CoordinateZ) ? 0 : l.CoordinateZ) : Vector3.Zero;
            // Este nível vai por dentro dos já lidos (que estão abaixo dele na cadeia).
            Vector3 Up(Vector3 v) => lx * v.X + ly * v.Y + lz * v.Z;
            (o, x, y, z) = (lo + Up(o), Up(x), Up(y), Up(z));
        }

        // Inversa: p_local = Rᵀ·(p − o); a origem e os eixos globais vistos de dentro.
        Vector3 T(Vector3 v) => new(Vector3.Dot(x, v), Vector3.Dot(y, v), Vector3.Dot(z, v));
        return new IfcAxis2Placement3D(Point(db, T(Vector3.Zero - o)), Direction(db, T(new Vector3(0, 0, 1))), Direction(db, T(new Vector3(1, 0, 0))));
    }
}