using GeometryGym.Ifc;
using Reacao.Core.Model;
using Reacao.Interop.Ifc;
using Xunit;

namespace Reacao.Interop.Tests;

/// <summary>
/// IFC físico (peças com volume, para compatibilizar com arquitetura e instalações). O volume de cada peça é conta
/// fechada: área do perfil × comprimento de nó a nó, área da placa menos aberturas × espessura, a × b × h da sapata.
/// O mesmo arquivo foi aberto no IfcOpenShell 0.8 (leitor independente) na revisão: mesmos volumes e posições, sem erro
/// de esquema IFC4 nem das regras EXPRESS.
/// </summary>
public sealed class IfcPhysicalTests
{
    private const double B = 0.1, H = 0.2, Tf = 0.008, Tw = 0.005;

    // Perfil I: u no y local (largura das mesas), v no z local (altura).
    private static IReadOnlyList<SectionLoop> I(Section _) =>
    [
        new([(-B / 2, -H / 2), (B / 2, -H / 2), (B / 2, -H / 2 + Tf), (Tw / 2, -H / 2 + Tf), (Tw / 2, H / 2 - Tf), (B / 2, H / 2 - Tf),
             (B / 2, H / 2), (-B / 2, H / 2), (-B / 2, H / 2 - Tf), (-Tw / 2, H / 2 - Tf), (-Tw / 2, -H / 2 + Tf), (-B / 2, -H / 2 + Tf)], false),
    ];

    private static StructuralModel Frame()
    {
        var steel = new Material("ASTM A572 Gr.50", 2e8, 78.5) { Kind = MaterialKind.Steel };
        var concrete = new Material("C30", 2.6e7, 25, 1.1e7, 1e-5, 2.5) { Kind = MaterialKind.CastInPlaceConcrete };
        var s = new Section("W 200x15", 1e-3, 1e-5, 1e-6, 1e-8) { Bounds = new SectionBounds(-0.05, 0.05, -0.1, 0.1) };
        var model = new StructuralModel();
        var n1 = model.AddNode(1, 0, 0, 0);
        var n2 = model.AddNode(2, 0, 0, 3);
        var n3 = model.AddNode(3, 6, 0, 3);
        var n4 = model.AddNode(4, 3, 0, 4.5);
        model.AddMember(new Member(1, n1, n2, s, steel));
        model.AddMember(new Member(2, n2, n3, s, steel));
        model.AddMember(new Member(3, n2, n4, s, steel));
        model.SetPlate(new Plate(1, [new(0, 0, 3), new(6, 0, 3), new(6, 5, 3), new(0, 5, 3)], 0.12, concrete, 0.5)
        {
            Name = "Laje L1",
            Openings = [[new(1, 1, 3), new(2, 1, 3), new(2, 2, 3), new(1, 2, 3)]],
        });
        model.SetPlate(new Plate(2, [new(0, 5, 0), new(6, 5, 0), new(6, 5, 3), new(0, 5, 3)], 0.15, concrete, 0.5) { Kind = PlateKind.Wall });
        model.Foundations = [new Foundation(1, FoundationKind.Footing, [new FoundationColumn(1, 0.2, 0.1)], 1.2, 1.0, 0.5, 0.05, 25000)];
        return model;
    }

    private static double Area(IfcProfileDef p)
    {
        static double Shoelace(IfcCurve c)
        {
            var pts = ((IfcPolyline)c).Points.Select(q => (q.Coordinates[0], q.Coordinates[1])).ToList();
            return Math.Abs(pts.Zip(pts.Skip(1)).Sum(e => e.First.Item1 * e.Second.Item2 - e.Second.Item1 * e.First.Item2)) / 2;
        }

        var a = Shoelace(((IfcArbitraryClosedProfileDef)p).OuterCurve);
        return p is IfcArbitraryProfileDefWithVoids v ? a - v.InnerCurves.Sum(Shoelace) : a;
    }

    [Fact]
    public void Pieces_go_as_solids_with_their_real_shape_name_and_material()
    {
        var export = IfcPhysicalExporter.Export(Frame(), I);
        Assert.Empty(export.Warnings);
        var db = new DatabaseIfc(new StringReader(export.Text));
        var elements = db.OfType<IfcBuiltElement>().ToDictionary(e => e.Name);

        var area = 2 * B * Tf + Tw * (H - 2 * Tf);
        Assert.IsType<IfcColumn>(elements["Barra 1"]);
        Assert.IsType<IfcBeam>(elements["Barra 2"]);
        Assert.IsType<IfcMember>(elements["Barra 3"]);
        Assert.Equal(area * 3, Volume(elements["Barra 1"]), 9);
        Assert.Equal(area * 6, Volume(elements["Barra 2"]), 9);
        Assert.Equal(area * Math.Sqrt(9 + 2.25), Volume(elements["Barra 3"]), 9);
        Assert.Equal("W 200x15", elements["Barra 2"].ObjectType);

        Assert.IsType<IfcSlab>(elements["Laje L1"]);
        Assert.Equal((30 - 1) * 0.12, Volume(elements["Laje L1"]), 9);
        Assert.IsType<IfcWall>(elements["Parede 2"]);
        Assert.Equal(18 * 0.15, Volume(elements["Parede 2"]), 9);
        var footing = Assert.IsType<IfcFooting>(elements["Fundação 1"]);
        Assert.Equal(IfcFootingTypeEnum.PAD_FOOTING, footing.PredefinedType);
        Assert.Equal(1.2 * 1.0 * 0.5, Volume(footing), 9);

        string MaterialOf(IfcBuiltElement e) => ((IfcMaterial)e.HasAssociations.OfType<IfcRelAssociatesMaterial>().Single().RelatingMaterial).Name;
        Assert.Equal("ASTM A572 Gr.50", MaterialOf(elements["Barra 1"]));
        Assert.Equal("C30", MaterialOf(elements["Laje L1"]));
        Assert.Equal("C25", MaterialOf(footing));
        Assert.Equal("steel", ((IfcMaterial)elements["Barra 1"].HasAssociations.OfType<IfcRelAssociatesMaterial>().Single().RelatingMaterial).Category);

        // Tipo predefinido em cada classe, e contorno fechado pelo mesmo ponto (regra GEM111 do validador da buildingSMART).
        Assert.Equal(IfcColumnTypeEnum.COLUMN, ((IfcColumn)elements["Barra 1"]).PredefinedType);
        Assert.Equal(IfcBeamTypeEnum.BEAM, ((IfcBeam)elements["Barra 2"]).PredefinedType);
        Assert.Equal(IfcSlabTypeEnum.FLOOR, ((IfcSlab)elements["Laje L1"]).PredefinedType);
        Assert.Equal(IfcWallTypeEnum.SOLIDWALL, ((IfcWall)elements["Parede 2"]).PredefinedType);
        Assert.All(db.OfType<IfcPolyline>(), l => Assert.Same(l.Points[0], l.Points[^1]));

        // O analítico não muda: nenhuma peça física nele.
        Assert.DoesNotContain("IFCBEAM(", IfcExporter.Export(Frame()).Text, StringComparison.Ordinal);
    }

    [Fact]
    public void Beam_with_top_insertion_point_hangs_below_the_node_line()
    {
        // Viga com o ponto de inserção no topo (como a proposta sobre a arquitetura): o topo da peça fica na cota dos nós
        // (3 m) e o eixo desce meia altura (0,1 m); a barra sem disposição continua centrada.
        var model = Frame();
        var beam = model.Members.Single(m => m.Id == 2);
        model.ReplaceMember(new Member(beam.Id, beam.Start, beam.End, beam.Section, beam.Material, beam.Behavior)
        {
            Placement = new SectionPlacement { Point = InsertionPoint.TopCenter },
        });
        var db = new DatabaseIfc(new StringReader(IfcPhysicalExporter.Export(model, I).Text));
        double Z(string name) => ((IfcLocalPlacement)db.OfType<IfcBuiltElement>().Single(e => e.Name == name).ObjectPlacement)
            .RelativePlacement is IfcAxis2Placement3D p ? p.Location.Coordinates[2] : double.NaN;
        Assert.Equal(3 - H / 2, Z("Barra 2"), 9);
        Assert.Equal(3, Z("Barra 3"), 9);
    }

    [Fact]
    public void Sloped_footing_goes_as_a_closed_solid_with_the_prismoid_volume()
    {
        // Sapata piramidal (formato 43) 1,2 × 1,0, h0 = 0,25, H = 0,5, pilar 0,2 × 0,1 deslocado e folga padrão de 2,5 cm.
        var model = Frame();
        model.Foundations = [model.Foundations[0] with { EdgeHeight = 0.25, OffsetX = 0.1 }];
        var export = IfcPhysicalExporter.Export(model, I);
        Assert.Empty(export.Warnings);
        var db = new DatabaseIfc(new StringReader(export.Text));
        var footing = db.OfType<IfcFooting>().Single();
        var set = (IfcPolygonalFaceSet)footing.Representation.Representations.Single().Items.Single();
        var p = ((IfcCartesianPointList3D)set.Coordinates).CoordList.Select(c => (X: c.Item1, Y: c.Item2, Z: c.Item3)).ToList();
        Assert.Equal(12, p.Count);
        Assert.Equal(10, set.Faces.Count);

        // Volume pelo teorema da divergência (faces em leque); positivo = faces voltadas para fora.
        var volume = set.Faces.Sum(f =>
        {
            var v = f.CoordIndex.Select(i => p[i - 1]).ToList();
            return Enumerable.Range(1, v.Count - 2).Sum(k =>
                v[0].X * (v[k].Y * v[k + 1].Z - v[k].Z * v[k + 1].Y)
                - v[0].Y * (v[k].X * v[k + 1].Z - v[k].Z * v[k + 1].X)
                + v[0].Z * (v[k].X * v[k + 1].Y - v[k].Y * v[k + 1].X)) / 6;
        });
        var (ta, tb) = (0.2 + 2 * 0.025, 0.1 + 2 * 0.025);
        var frustum = 0.25 / 6 * (1.2 * 1.0 + ta * tb + 4 * ((1.2 + ta) / 2) * ((1.0 + tb) / 2));
        Assert.Equal(1.2 * 1.0 * 0.25 + frustum, volume, 9);

        // O topo fica sobre o pilar: com a sapata deslocada +0,1 em x, o topo sai a −0,1 do centro dela.
        var top = p.Where(q => Math.Abs(q.Z - 0.5) < 1e-9).ToList();
        Assert.Equal(-0.1, top.Average(q => q.X), 9);
    }

    [Fact]
    public void Section_without_outline_goes_as_its_bounding_box_and_without_bounds_is_warned()
    {
        var model = Frame();
        var export = IfcPhysicalExporter.Export(model, _ => null);
        var db = new DatabaseIfc(new StringReader(export.Text));
        var beam = db.OfType<IfcBeam>().Single();
        var solid = (IfcExtrudedAreaSolid)beam.Representation.Representations.Single().Items.Single();
        Assert.Equal(0.1 * 0.2 * 6, Area(solid.SweptArea) * solid.Depth, 9);

        var bare = new StructuralModel();
        bare.AddMember(new Member(1, bare.AddNode(1, 0, 0, 0), bare.AddNode(2, 4, 0, 0), new Section("Digitada", 1e-3, 1e-5, 1e-6, 1e-8),
            new Material("Aço", 2e8, 78.5)));
        var warned = IfcPhysicalExporter.Export(bare, _ => null);
        Assert.Contains(warned.Warnings, w => w.StartsWith("1 barra(s) sem contorno", StringComparison.Ordinal));
    }

    private static double Volume(IfcBuiltElement e)
    {
        var solid = (IfcExtrudedAreaSolid)e.Representation.Representations.Single().Items.Single();
        return Area(solid.SweptArea) * solid.Depth;
    }

    [Fact]
    public void Ribbed_slab_drop_panel_and_piles_are_drawn()
    {
        var concrete = new Material("C30", 2.6e7, 25, 1.1e7, 1e-5, 2.5) { Kind = MaterialKind.CastInPlaceConcrete };
        var model = new StructuralModel();
        model.AddNode(1, 0, 0, 0);
        // Nervurada numa direção: capa de 5 cm, altura total 30 cm, nervuras de 10 cm a cada 50 cm na direção x.
        model.SetPlate(new Plate(1, [new(0, 0, 3), new(6, 0, 3), new(6, 5, 3), new(0, 5, 3)], 0.30, concrete, 0.5)
        {
            System = new SlabSystem(SlabType.Ribbed) { Direction = new Vector3(1, 0, 0), RibSpacing = 0.5, RibWidth = 0.1, TotalHeight = 0.3, Topping = 0.05 },
        });
        // Maciça de 12 cm com capitel de 30 cm em 1 × 1 m.
        model.SetPlate(new Plate(2, [new(0, 0, 6), new(6, 0, 6), new(6, 5, 6), new(0, 5, 6)], 0.12, concrete, 0.5)
        {
            Regions = [new SlabRegion(SlabRegionKind.Drop, [new(2, 2, 6), new(3, 2, 6), new(3, 3, 6), new(2, 3, 6)]) { Thickness = 0.3 }],
        });
        model.Foundations = [new Foundation(1, FoundationKind.PileCap, [new FoundationColumn(1, 0.2, 0.2)], 1.6, 0.6, 0.6, 0.05, 25000)
        {
            Piles = [new FoundationPile(-0.5, 0), new FoundationPile(0.5, 0)],
            PileDiameter = 0.3,
        }];

        var export = IfcPhysicalExporter.Export(model, I);
        var db = new DatabaseIfc(new StringReader(export.Text));
        var slabs = db.OfType<IfcSlab>().ToList();
        var ribs = slabs.Where(e => e.Name.StartsWith("Laje 1: nervura", StringComparison.Ordinal)).ToList();
        Assert.Equal(10, ribs.Count); // 5 m / 0,5 m
        Assert.Equal(10 * 6 * 0.1 * 0.25, ribs.Sum(Volume), 9);
        Assert.Equal(30 * 0.05, Volume(slabs.Single(e => e.Name == "Laje 1")), 9);
        Assert.Equal(30 * 0.12, Volume(slabs.Single(e => e.Name == "Laje 2")), 9);
        Assert.Equal(1 * (0.3 - 0.12), Volume(slabs.Single(e => e.Name == "Laje 2: capitel 1")), 9);

        var piles = db.OfType<IfcPile>().ToList();
        Assert.Equal(2, piles.Count);
        Assert.Contains(export.Warnings, w => w.Contains("estacas desenhadas", StringComparison.Ordinal));
        var placement = (IfcAxis2Placement3D)((IfcLocalPlacement)piles[0].ObjectPlacement).RelativePlacement;
        Assert.Equal(-0.5, placement.Location.Coordinates[0], 9);
        Assert.Equal(-0.6 - IfcPhysicalExporter.PileStub, placement.Location.Coordinates[2], 9);
    }

    [Fact]
    public void Connection_pieces_are_grouped_and_cut_the_members()
    {
        var model = Frame();
        // Chapa de 10 × 10 × 1 cm na ponta da viga, e a viga recuada 2 cm da ponta no nó 2.
        Vector3 P(double x, double y, double z) => new(x, y, z);
        Vector3[][] cube =
        [
            [P(0, 0, 0), P(0, 0.1, 0), P(0.1, 0.1, 0), P(0.1, 0, 0)], [P(0, 0, 0.01), P(0.1, 0, 0.01), P(0.1, 0.1, 0.01), P(0, 0.1, 0.01)],
            [P(0, 0, 0), P(0.1, 0, 0), P(0.1, 0, 0.01), P(0, 0, 0.01)], [P(0.1, 0, 0), P(0.1, 0.1, 0), P(0.1, 0.1, 0.01), P(0.1, 0, 0.01)],
            [P(0.1, 0.1, 0), P(0, 0.1, 0), P(0, 0.1, 0.01), P(0.1, 0.1, 0.01)], [P(0, 0.1, 0), P(0, 0, 0), P(0, 0, 0.01), P(0, 0.1, 0.01)],
        ];
        var connection = new PhysicalConnection(7, 2, [new PhysicalPiece(PhysicalPieceKind.Plate, "chapa 1", "ASTM A36", cube)], [(2, 0.02)]);
        var db = new DatabaseIfc(new StringReader(IfcPhysicalExporter.Export(model, I, connections: [connection]).Text));

        var plate = db.OfType<IfcPlate>().Single();
        Assert.Equal("Ligação 7: chapa 1", plate.Name);
        var faces = (IfcPolygonalFaceSet)plate.Representation.Representations.Single().Items.Single();
        Assert.Equal(8, ((IfcCartesianPointList3D)faces.Coordinates).CoordList.Count()); // vértices comuns uma vez só
        Assert.Equal(6, faces.Faces.Count);
        Assert.Equal("Ligação 7", ((IfcElementAssembly)plate.Decomposes.RelatingObject).Name);

        var beam = db.OfType<IfcBeam>().Single();
        var solid = (IfcExtrudedAreaSolid)beam.Representation.Representations.Single().Items.Single();
        Assert.Equal(6 - 0.02, solid.Depth, 12);
        Assert.Equal(0.02, ((IfcAxis2Placement3D)((IfcLocalPlacement)beam.ObjectPlacement).RelativePlacement).Location.Coordinates[0], 12);
    }

    /// <summary>
    /// Função da barra decide a classe (a diagonal inclinada com função de viga é viga), e a armadura adotada vai como texto
    /// no elemento, com aviso: o modelo não guarda a posição das barras.
    /// </summary>
    [Fact]
    public void Role_sets_the_class_and_adopted_reinforcement_goes_as_text()
    {
        var model = Frame();
        var rafter = model.FindMember(3)!;
        model.ReplaceMember(new Member(3, rafter.Start, rafter.End, rafter.Section, rafter.Material) { Design = new MemberDesign { Role = MemberRole.Beam } });
        model.Reinforcements = [new MemberReinforcement(2) { Bottom = new BarSet(3, 0.016), Stirrups = new StirrupSet(0.0063, 0.15) }];
        model.SlabReinforcements = [new SlabReinforcement(1) { BottomX = new SlabBars(0.008, 0.15) }];
        var export = IfcPhysicalExporter.Export(model, I);
        Assert.Contains(export.Warnings, w => w.StartsWith("2 armadura(s) adotada(s) vão só como texto", StringComparison.Ordinal));
        var db = new DatabaseIfc(new StringReader(export.Text));
        var elements = db.OfType<IfcBuiltElement>().ToDictionary(e => e.Name);
        Assert.IsType<IfcBeam>(elements["Barra 3"]);

        string? Value(string element, string name) => elements[element].IsDefinedBy.SelectMany(r => r.RelatingPropertyDefinition).OfType<IfcPropertySet>()
            .Where(x => x.Name == IfcNames.ReinforcementSet).SelectMany(x => x.HasProperties.Values).OfType<IfcPropertySingleValue>()
            .FirstOrDefault(p => p.Name == name)?.NominalValue?.Value as string;
        Assert.Equal("3 Ø 16 mm", Value("Barra 2", "Inferior"));
        Assert.Equal("Ø 6,3 mm c/ 15 cm, 2 ramos", Value("Barra 2", "Estribos"));
        Assert.Equal("Ø 8 mm c/ 15 cm", Value("Laje L1", "Inferior X"));
    }

    /// <summary>
    /// Armadura com posição (a do pacote do Revit) vira IfcReinforcingBar dentro do elemento: uma por posição, um tubo por barra
    /// repetida; a laje e a sapata também. Com barras desenhadas, o aviso de "só texto" não conta o elemento.
    /// </summary>
    [Fact]
    public void Rebars_with_position_become_reinforcing_bars_inside_the_element()
    {
        var model = Frame();
        model.Reinforcements = [new MemberReinforcement(2) { Bottom = new BarSet(3, 0.016) }];
        Revit.RevitPoint P(double x, double y, double z) => new(x, y, z);
        var package = Revit.RevitExchange.Export(model).Package;
        package = package with
        {
            Rebars =
            [
                new Revit.RevitRebar(2, "N1", false, 0.016, "CA-50", [P(0, -0.03, 2.95), P(6, -0.03, 2.95)], P(0, 1, 0), Count: 3, Spacing: 0.03),
                new Revit.RevitRebar(2, "N2", true, 0.005, "CA-60", [P(0, -0.04, 2.92), P(0, 0.04, 2.92), P(0, 0.04, 3.08), P(0, -0.04, 3.08)], P(1, 0, 0), Count: 40, Spacing: 0.15),
            ],
            Slabs = package.Slabs.Select(sl => sl.Foundation
                ? sl with { Rebars = [new Revit.RevitRebar(1, "N3", false, 0.01, "CA-50", [P(-0.55, -0.4, -0.45), P(0.55, -0.4, -0.45)], P(0, 1, 0), Count: 6, Spacing: 0.15)] }
                : sl).ToList(),
        };
        var export = IfcPhysicalExporter.Export(model, I, rebars: package);
        Assert.DoesNotContain(export.Warnings, w => w.Contains("só como texto", StringComparison.Ordinal));
        var db = new DatabaseIfc(new StringReader(export.Text));
        var bars = db.OfType<IfcReinforcingBar>().ToDictionary(b => b.Name);
        Assert.Equal(["N1", "N2", "N3"], bars.Keys.Order());
        Assert.Equal(3, bars["N1"].Representation.Representations[0].Items.Count);
        Assert.Equal(40, bars["N2"].Representation.Representations[0].Items.Count);
        Assert.Equal(IfcReinforcingBarTypeEnum.LIGATURE, bars["N2"].PredefinedType);
        Assert.Equal(6.0, bars["N1"].BarLength, 9);
        Assert.Equal(2 * (0.08 + 0.16), bars["N2"].BarLength, 9); // estribo fechado: perímetro do eixo
        Assert.Equal("Barra 2", ((IfcProduct)bars["N1"].Decomposes!.RelatingObject).Name);
        Assert.Equal("Fundação 1", ((IfcProduct)bars["N3"].Decomposes!.RelatingObject).Name);
        Assert.All(bars["N2"].Representation.Representations[0].Items.OfType<IfcSweptDiskSolid>(), d => Assert.Equal(0.0025, d.Radius, 12));

        // Sem posição (nenhum pacote), a armadura adotada da barra 2 segue só como texto, com o aviso.
        Assert.Contains(IfcPhysicalExporter.Export(model, I).Warnings, w => w.StartsWith("1 armadura(s) adotada(s) vão só como texto", StringComparison.Ordinal));
    }
}
