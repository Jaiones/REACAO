using Reacao.Interop.Ifc;
using Xunit;

namespace Reacao.Interop.Tests;

/// <summary>
/// IFC de arquitetura como planta de referência (máscara): corte horizontal 1,20 m acima do piso de cada pavimento.
/// O arquivo de teste foi escrito à mão (milímetros, dois pavimentos, extrusão, item mapeado, malha de triângulos, móvel
/// num ambiente, uma porta e uma janela alta na parede do térreo e uma forma que o Reação não corta); as medidas esperadas saem dele direto.
/// </summary>
public sealed class IfcPlanCutTests
{
    private static IfcPlan Plan() => IfcPlanCut.Read(File.ReadAllText(Path.Combine(AppContext.BaseDirectory, "Amostras", "arquitetura-2-pavimentos.ifc")));

    private static double Length(IEnumerable<IfcPlanLine> lines) => lines.Sum(l => double.Hypot(l.X2 - l.X1, l.Y2 - l.Y1));

    [Fact]
    public void Each_storey_is_cut_at_its_own_level_in_meters()
    {
        var plan = Plan();
        Assert.Equal([("Térreo", 0.0), ("Pavimento 1", 3.0)], plan.Storeys.Select(s => (s.Name, s.Elevation)));
        var by = plan.Lines.ToLookup(l => l.Layer);

        // Parede de 4 m × 0,20 m (perfil retangular extrudado) com uma porta de 0,90 m: o contorno no corte tem 2·(4 + 0,2) m,
        // menos o vão nas duas faces, mais os dois batentes (2·0,2 m). A janela de peitoril 1,50 m fica acima do corte.
        Assert.Equal(8.4 - 2 * 0.9 + 2 * 0.2, Length(by["Térreo · IfcWall"]), 9);
        Assert.DoesNotContain(by["Térreo · IfcWall"], l => l.Y1 is < 1e-9 && Math.Min(l.X1, l.X2) < 1.9 - 1e-9 && Math.Max(l.X1, l.X2) > 1 + 1e-9);
        Assert.All(by["Térreo · IfcWall"], l => Assert.InRange(l.Y1, -1e-9, 0.2 + 1e-9));

        // A mesma parede por item mapeado, deslocada 3 m em y, no pavimento de cima.
        Assert.Equal(8.4, Length(by["Pavimento 1 · IfcWall"]), 9); // sem abertura
        Assert.All(by["Pavimento 1 · IfcWall"], l => Assert.InRange(l.Y1, 3 - 1e-9, 3.2 + 1e-9));

        // Laje toda abaixo do corte: cortada no meio da espessura, contorno 4 × 3 m.
        Assert.Equal(14, Length(by["Térreo · IfcSlab"]), 9);

        // Mesa num ambiente do pavimento de cima: vai para o pavimento pelo ambiente; círculo de raio 0,5 m em (1; 1,5).
        var table = by["Pavimento 1 · IfcFurniture"].ToList();
        Assert.Equal(24, table.Count);
        Assert.All(table, l => Assert.Equal(0.5, double.Hypot(l.X1 - 1, l.Y1 - 1.5), 9));

        // Faces 3D para o fundo transparente: a parede extrudada é uma caixa no pavimento dela, com a porta (0,90 × 2,10 m) e a
        // janela (1,00 × 0,60 m) vazadas nas duas faces grandes, para a viga que passa pelo vão aparecer.
        var wall = plan.Faces.Where(f => f.Layer == "Térreo · IfcWall").ToList();
        var height = wall.SelectMany(f => f.Points).Max(p => p[2]) - wall.SelectMany(f => f.Points).Min(p => p[2]);
        var sides = wall.Where(f => f.Points.All(p => Math.Abs(p[1]) < 1e-9) || f.Points.All(p => Math.Abs(p[1] - 0.2) < 1e-9)).ToList();
        Assert.Equal(2 * (4 * height - 0.9 * 2.1 - 1.0 * 0.6), sides.Sum(f => Area(f.Points)), 6);
        Assert.Equal(4, wall.Count - sides.Count); // topo, base e as duas pontas continuam inteiros
        Assert.All(wall, f => Assert.Equal(0, f.Floor));
        Assert.All(wall.SelectMany(f => f.Points), p => Assert.True(p[0] is > -1e-9 and < 4 + 1e-9 && p[1] is > -1e-9 and < 0.2 + 1e-9));
        Assert.All(plan.Faces.Where(f => f.Layer == "Pavimento 1 · IfcWall"), f => Assert.Equal(3, f.Floor));

        Assert.Contains(plan.Warnings, w => w.Contains("IFCSWEPTDISKSOLID", StringComparison.OrdinalIgnoreCase));
        Assert.DoesNotContain(plan.Lines, l => l.Layer.EndsWith("IfcBuildingElementProxy", StringComparison.Ordinal));
    }

    /// <summary>
    /// A mesma casa em coordenadas UTM (terreno a 538 km e 6.591 km e 14,3 m acima do zero, como no Esplanades): volta para perto da origem pelo
    /// ponto do terreno, igual à original, com o deslocamento no aviso; com o deslocamento de outro IFC da obra, fica
    /// alinhada a ele mesmo sem o terreno.
    /// </summary>
    [Fact]
    public void Geographic_ifc_comes_near_the_origin_by_the_site()
    {
        var text = File.ReadAllText(Path.Combine(AppContext.BaseDirectory, "Amostras", "arquitetura-2-pavimentos.ifc"));
        var far = text.Replace("#11=IFCLOCALPLACEMENT($,#6);",
            "#11=IFCLOCALPLACEMENT($,#990);\n#990=IFCAXIS2PLACEMENT3D(#991,$,$);\n#991=IFCCARTESIANPOINT((538451170.,6591615320.,14300.));", StringComparison.Ordinal);
        Assert.NotEqual(text, far);
        var (near, plan) = (Plan(), IfcPlanCut.Read(far));
        Assert.Equal((0.0, 0.0), near.Offset);
        Assert.Equal(-538451.17, plan.Offset.X, 6);
        Assert.Equal(-6591615.32, plan.Offset.Y, 6);
        Assert.StartsWith("IFC em coordenadas geográficas", plan.Warnings[0], StringComparison.Ordinal);
        Assert.Equal(near.Lines.Count, plan.Lines.Count);
        Assert.All(near.Lines.Zip(plan.Lines), p => Assert.Equal(p.First.X1, p.Second.X1, 4));
        Assert.Equal(near.Walls[0].Y1, plan.Walls[0].Y1, 4);
        // O terreno também sobe 14,3 m (como no Esplanades): a geometria desce até as cotas dos pavimentos, e as paredes
        // continuam reconhecidas (antes, nenhuma chegava ao piso do corte e a proposta não tinha eixo).
        Assert.Contains(plan.Warnings, w => w.Contains("acima das cotas dos pavimentos", StringComparison.Ordinal));
        Assert.Equal(near.Walls.Count, plan.Walls.Count);
        Assert.Equal(near.Walls[0].Base, plan.Walls[0].Base, 4);
        Assert.Equal(near.Faces.Max(f => f.Points.Max(q => q[0])), plan.Faces.Max(f => f.Points.Max(q => q[0])), 4);

        // Outro arquivo da obra, sem o terreno (a casa deslocada pelo edifício): o deslocamento do primeiro o alinha.
        var other = text.Replace("#13=IFCLOCALPLACEMENT(#11,#6);",
            "#13=IFCLOCALPLACEMENT(#11,#990);\n#990=IFCAXIS2PLACEMENT3D(#991,$,$);\n#991=IFCCARTESIANPOINT((538451170.,6591615320.,0.));", StringComparison.Ordinal);
        var aligned = IfcPlanCut.Read(other, (-plan.Offset.X, -plan.Offset.Y));
        Assert.Equal(plan.Lines[0].X1, aligned.Lines[0].X1, 4);
        Assert.Equal(plan.Offset, aligned.Offset);
        // Sozinho, vai pelo canto arredondado ao quilômetro: perto da origem, mas sem garantia de casar com o outro.
        var alone = IfcPlanCut.Read(other);
        Assert.Equal((-538000.0, -6591000.0), alone.Offset);
        Assert.All(alone.Lines, l => Assert.InRange(Math.Abs(l.X1) + Math.Abs(l.Y1), 0, 2000));
    }

    /// <summary>Área de um polígono plano (m²), pelo produto vetorial.</summary>
    private static double Area(IReadOnlyList<double[]> p)
    {
        var (x, y, z) = (0.0, 0.0, 0.0);
        for (var i = 0; i < p.Count; i++)
        {
            var (a, b) = (p[i], p[(i + 1) % p.Count]);
            x += a[1] * b[2] - a[2] * b[1];
            y += a[2] * b[0] - a[0] * b[2];
            z += a[0] * b[1] - a[1] * b[0];
        }

        return Math.Sqrt(x * x + y * y + z * z) / 2;
    }

    /// <summary>
    /// Vão no meio da face da parede (5 × 3 m, janela de 1,2 × 1,0 m com peitoril 1,1 m): quatro retângulos em volta; vão
    /// que não cruza a face (do outro lado da parede) não muda nada.
    /// </summary>
    [Fact]
    public void Wall_face_is_pierced_by_the_opening_that_crosses_it()
    {
        List<double[]> face = [[0, 0, 0], [5, 0, 0], [5, 0, 3], [0, 0, 3]];
        List<double[]> Box(double y0, double y1) => [[2, y0, 1.1], [3.2, y0, 1.1], [3.2, y1, 2.1], [2, y1, 2.1]];
        var pieces = IfcPlanCut.Pierce(face, [Box(-0.1, 0.3)]);
        Assert.Equal(4, pieces.Count);
        Assert.Equal(15 - 1.2, pieces.Sum(Area), 9);
        Assert.All(pieces.SelectMany(p => p), q => Assert.Equal(0, q[1], 9));
        Assert.Single(IfcPlanCut.Pierce(face, [Box(0.1, 0.3)]));
        // porta (vão saindo do piso): três pedaços
        Assert.Equal(3, IfcPlanCut.Pierce(face, [[[1, -0.1, 0], [2, 0.3, 2.1]]]).Count);
    }

    [Fact]
    public void Wall_axis_keeps_its_doors_and_windows_with_their_tops()
    {
        // Parede do térreo (x de 0 a 4, 3 m): porta de x = 1 a 1,9 até 2,1 m e janela alta de 2,5 a 3,5 com peitoril 1,5 + 0,6 m.
        var wall = Plan().Walls.Single(w => w.Storey == "Térreo");
        var (ux, len) = ((wall.X2 - wall.X1) / wall.Length, wall.Length);
        var holes = wall.Openings.Select(o => (A: Math.Round(Math.Min(wall.X1 + ux * o.From, wall.X1 + ux * o.To), 6),
            B: Math.Round(Math.Max(wall.X1 + ux * o.From, wall.X1 + ux * o.To), 6), Top: Math.Round(o.Top, 6))).OrderBy(o => o.A);
        Assert.Equal([(1.0, 1.9, 2.1), (2.5, 3.5, 2.1)], holes);
        Assert.Equal(4.0, len, 9);
        Assert.Empty(Plan().Walls.Single(w => w.Storey == "Pavimento 1").Openings);
    }

    /// <summary>Com a porta preenchida por esquadria, a abertura alta sem janela é rasgo; sem nenhuma esquadria no arquivo, as duas são vão.</summary>
    [Fact]
    public void Opening_without_filling_far_from_the_floor_is_a_cutout()
    {
        Assert.All(Plan().Walls.SelectMany(w => w.Openings), o => Assert.False(o.Cutout));
        var text = File.ReadAllText(Path.Combine(AppContext.BaseDirectory, "Amostras", "arquitetura-2-pavimentos.ifc")).Replace("ENDSEC;\nEND-ISO", """
            #910=IFCDOOR('1cB2cD3eF4gH5iJ6kL7mN8',$,'P1',$,$,$,$,$,2.1,0.9,$,$,$);
            #911=IFCRELFILLSELEMENT('2cB2cD3eF4gH5iJ6kL7mN8',$,$,$,#100,#910);
            ENDSEC;
            END-ISO
            """.TrimEnd());
        Assert.Equal([(0.0, false), (1.5, true)], IfcPlanCut.Read(text).Walls.SelectMany(w => w.Openings).Select(o => (Math.Round(o.Bottom, 6), o.Cutout)).Order());
    }

    /// <summary>
    /// Parede aparada por um recorte booleano (IfcBooleanResult DIFFERENCE com um sólido, como o ArchiCAD faz no encontro de
    /// paredes no Esplanades): o corte desconta o recorte e fecha a parede na face dele. O recorte é rente à face de baixo da
    /// parede, que não pode sobrar solta além dele. O eixo continua o da extrusão.
    /// </summary>
    [Fact]
    public void Boolean_difference_trims_the_wall_in_the_cut()
    {
        var text = File.ReadAllText(Path.Combine(AppContext.BaseDirectory, "Amostras", "arquitetura-2-pavimentos.ifc"))
            .Replace("#34=IFCSHAPEREPRESENTATION(#4,'Body','SweptSolid',(#35));", "#34=IFCSHAPEREPRESENTATION(#4,'Body','Clipping',(#950));", StringComparison.Ordinal)
            .Replace("ENDSEC;\nEND-ISO", """
            #950=IFCBOOLEANRESULT(.DIFFERENCE.,#35,#951);
            #951=IFCEXTRUDEDAREASOLID(#952,#6,#38,3000.);
            #952=IFCRECTANGLEPROFILEDEF(.AREA.,$,#953,500.,300.);
            #953=IFCAXIS2PLACEMENT2D(#954,$);
            #954=IFCCARTESIANPOINT((3750.,150.));
            ENDSEC;
            END-ISO
            """.Replace("\r", "", StringComparison.Ordinal), StringComparison.Ordinal);
        var plan = IfcPlanCut.Read(text);
        var wall = plan.Lines.Where(l => l.Element == "0JzFYbS8D5bBUgb0aO1sgC").ToList();
        Assert.NotEmpty(wall);
        Assert.All(wall, l => Assert.True(Math.Max(l.X1, l.X2) <= 3.5 + 1e-6, $"{l.X1};{l.Y1} → {l.X2};{l.Y2}"));
        // a face do recorte fecha a parede em x = 3,5, de 0 a 0,2 m
        Assert.Contains(wall, l => Math.Abs(l.X1 - 3.5) < 1e-6 && Math.Abs(l.X2 - 3.5) < 1e-6 && Math.Abs(Math.Abs(l.Y2 - l.Y1) - 0.2) < 1e-6);
        Assert.Equal(4.0, plan.Walls.Single(w => w.Storey == "Térreo").Length, 6);
    }

    /// <summary>
    /// Parede aparada pelo telhado (<c>IfcBooleanClippingResult</c> por semiespaço, como o Revit e o ArchiCAD exportam): o plano
    /// z = x + 2 m (AgreementFlag falso, o material do semiespaço fica acima) tira a ponta de cima da parede de 4 × 3 m no 3D; o corte
    /// a 1,20 m, a altura e o eixo continuam os da extrusão. Geometria conferida à mão.
    /// </summary>
    [Fact]
    public void Half_space_clip_trims_the_wall_faces_above_the_roof_plane()
    {
        var plan = IfcPlanCut.Read(RoofClip("#951=IFCHALFSPACESOLID(#952,.F.);"));
        var faces = plan.Faces.Where(f => f.Layer == "Térreo · IfcWall").ToList();
        Assert.NotEmpty(faces);
        Assert.All(faces.SelectMany(f => f.Points), p => Assert.True(p[2] <= p[0] + 2 + 1e-6, $"{p[0]};{p[2]}"));
        Assert.Contains(faces.SelectMany(f => f.Points), p => Math.Abs(p[0]) < 1e-6 && Math.Abs(p[2] - 2) < 1e-6);
        Assert.Contains(faces.SelectMany(f => f.Points), p => Math.Abs(p[0] - 4) < 1e-6 && Math.Abs(p[2] - 3) < 1e-6);
        var wall = plan.Walls.Single(w => w.Storey == "Térreo");
        Assert.Equal((4.0, 3.0), (Math.Round(wall.Length, 6), Math.Round(wall.Height, 6)));
    }

    /// <summary>
    /// Semiespaço limitado (<c>IfcPolygonalBoundedHalfSpace</c>, o do Duplex): o mesmo plano, mas só dentro do contorno de x = 0,5 a
    /// 4 m; a ponta da parede antes de x = 0,5 fica com os 3 m inteiros. Geometria conferida à mão.
    /// </summary>
    [Fact]
    public void Bounded_half_space_clip_trims_only_inside_its_boundary()
    {
        var plan = IfcPlanCut.Read(RoofClip("""
            #951=IFCPOLYGONALBOUNDEDHALFSPACE(#952,.F.,#6,#960);
            #960=IFCPOLYLINE((#961,#962,#963,#964,#961));
            #961=IFCCARTESIANPOINT((500.,-1000.));
            #962=IFCCARTESIANPOINT((4000.,-1000.));
            #963=IFCCARTESIANPOINT((4000.,1000.));
            #964=IFCCARTESIANPOINT((500.,1000.));
            """));
        var points = plan.Faces.Where(f => f.Layer == "Térreo · IfcWall").SelectMany(f => f.Points).ToList();
        Assert.All(points.Where(p => p[0] > 0.5 + 1e-6), p => Assert.True(p[2] <= p[0] + 2 + 1e-6, $"{p[0]};{p[2]}"));
        Assert.Contains(points, p => Math.Abs(p[0]) < 1e-6 && Math.Abs(p[2] - 3) < 1e-6);
        Assert.Contains(points, p => Math.Abs(p[0] - 0.5) < 1e-6 && Math.Abs(p[2] - 2.5) < 1e-6);
    }

    /// <summary>Amostra de dois pavimentos com a parede do térreo (4 × 0,2 × 3 m) aparada pelo plano z = x + 2 m e o semiespaço dado.</summary>
    private static string RoofClip(string space) =>
        File.ReadAllText(Path.Combine(AppContext.BaseDirectory, "Amostras", "arquitetura-2-pavimentos.ifc"))
            .Replace("#34=IFCSHAPEREPRESENTATION(#4,'Body','SweptSolid',(#35));", "#34=IFCSHAPEREPRESENTATION(#4,'Body','Clipping',(#950));", StringComparison.Ordinal)
            .Replace("ENDSEC;\nEND-ISO", ("""
            #950=IFCBOOLEANCLIPPINGRESULT(.DIFFERENCE.,#35,#951);
            #952=IFCPLANE(#953);
            #953=IFCAXIS2PLACEMENT3D(#954,#955,#956);
            #954=IFCCARTESIANPOINT((0.,0.,2000.));
            #955=IFCDIRECTION((-1.,0.,1.));
            #956=IFCDIRECTION((1.,0.,1.));

            """ + space + """

            ENDSEC;
            END-ISO
            """).Replace("\r", "", StringComparison.Ordinal), StringComparison.Ordinal);

    /// <summary>Pset_WallCommon da parede do térreo (LoadBearing e IsExternal) chega ao eixo; a de cima não diz nada.</summary>
    [Fact]
    public void Wall_axis_keeps_load_bearing_and_external_flags()
    {
        var text = File.ReadAllText(Path.Combine(AppContext.BaseDirectory, "Amostras", "arquitetura-2-pavimentos.ifc")).Replace("ENDSEC;\nEND-ISO", """
            #900=IFCPROPERTYSINGLEVALUE('LoadBearing',$,IFCBOOLEAN(.T.),$);
            #901=IFCPROPERTYSINGLEVALUE('IsExternal',$,IFCBOOLEAN(.F.),$);
            #902=IFCPROPERTYSET('1aB2cD3eF4gH5iJ6kL7mN8',$,'Pset_WallCommon',$,(#900,#901));
            #903=IFCRELDEFINESBYPROPERTIES('2aB2cD3eF4gH5iJ6kL7mN8',$,$,$,(#30),#902);
            ENDSEC;
            END-ISO
            """.Replace("\r", "", StringComparison.Ordinal), StringComparison.Ordinal);
        var plan = IfcPlanCut.Read(text);
        var ground = plan.Walls.Single(w => w.Storey == "Térreo");
        Assert.Equal((true, false), (ground.LoadBearing, ground.IsExternal));
        var upper = plan.Walls.Single(w => w.Storey == "Pavimento 1");
        Assert.Equal((null, null), (upper.LoadBearing, upper.IsExternal));
    }

    /// <summary>
    /// Sanca de 2,60 a 3,10 m no térreo (parede que não desce ao piso): fica no desenho, mas sem eixo, para a proposta não
    /// pôr viga nem pilar sobre ela (no Duplex da buildingSMART virava pilar no meio da sala).
    /// </summary>
    [Fact]
    public void Wall_that_starts_above_the_cut_has_no_axis()
    {
        var text = File.ReadAllText(Path.Combine(AppContext.BaseDirectory, "Amostras", "arquitetura-2-pavimentos.ifc")).Replace("ENDSEC;\nEND-ISO", """
            #910=IFCWALL('3aB2cD3eF4gH5iJ6kL7mN8',$,'Sanca',$,$,#911,#913,$,.SOLIDWALL.);
            #911=IFCLOCALPLACEMENT(#15,#912);
            #912=IFCAXIS2PLACEMENT3D(#914,$,$);
            #914=IFCCARTESIANPOINT((0.,0.,2600.));
            #913=IFCPRODUCTDEFINITIONSHAPE($,$,(#915));
            #915=IFCSHAPEREPRESENTATION(#4,'Body','SweptSolid',(#916));
            #916=IFCEXTRUDEDAREASOLID(#917,#6,#38,500.);
            #917=IFCRECTANGLEPROFILEDEF(.AREA.,$,#918,3000.,120.);
            #918=IFCAXIS2PLACEMENT2D(#919,$);
            #919=IFCCARTESIANPOINT((1500.,2000.));
            #920=IFCRELCONTAINEDINSPATIALSTRUCTURE('4aB2cD3eF4gH5iJ6kL7mN8',$,$,$,(#910),#14);
            ENDSEC;
            END-ISO
            """.Replace("\r", "", StringComparison.Ordinal), StringComparison.Ordinal);
        var plan = IfcPlanCut.Read(text);
        Assert.Contains(plan.Lines, l => l.Element == "3aB2cD3eF4gH5iJ6kL7mN8"); // desenhada, cortada no meio da altura
        Assert.DoesNotContain(plan.Walls, w => w.Element == "3aB2cD3eF4gH5iJ6kL7mN8");
        Assert.Single(plan.Walls, w => w.Storey == "Térreo");
    }

    [Fact]
    public void Non_convex_face_gives_one_segment_per_crossing_pair()
    {
        // Face em U no plano xz (vista de frente de uma parede com recorte em cima): o corte acima do fundo do U dá dois trechos.
        double[][] u = [[0, 0, 0], [3, 0, 0], [3, 0, 2], [2, 0, 2], [2, 0, 1], [1, 0, 1], [1, 0, 2], [0, 0, 2]];
        var cut = IfcPlanCut.Cut([u], 1.5).Select(s => (s.A[0], s.B[0])).ToList();
        Assert.Equal([(0.0, 1.0), (2.0, 3.0)], cut);
        Assert.Equal([(0.0, 3.0)], IfcPlanCut.Cut([u], 0.5).Select(s => (s.A[0], s.B[0])));
        Assert.Empty(IfcPlanCut.Cut([[[0, 0, 1], [1, 0, 1], [1, 1, 1]]], 1)); // face horizontal no plano
    }

    /// <summary>
    /// Revisão do arquiteto: a parede de cima andou 0,5 m e a mesa trocou de GlobalId (saiu uma, entrou outra). A comparação
    /// pelo GlobalId acha um novo, um removido e um alterado, com as linhas nas camadas da revisão de cada pavimento.
    /// </summary>
    [Fact]
    public void Revised_file_shows_new_removed_and_changed_elements()
    {
        var text = File.ReadAllText(Path.Combine(AppContext.BaseDirectory, "Amostras", "arquitetura-2-pavimentos.ifc"));
        var revised = text.Replace("#47=IFCCARTESIANPOINT((0.,3000.,0.));", "#47=IFCCARTESIANPOINT((0.,3500.,0.));", StringComparison.Ordinal)
            .Replace("'3x8jDl9cz6KQtv1L2E4mOS'", "'3x8jDl9cz6KQtv1L2E4mOT'", StringComparison.Ordinal);
        Assert.NotEqual(text, revised);
        var r = IfcPlanRevision.Compare(IfcPlanCut.Read(text), IfcPlanCut.Read(revised));
        Assert.Equal([("Pavimento 1", "IfcFurniture", "Mesa")], r.Added.Select(c => (c.Storey, c.Class, c.Name)));
        Assert.Equal([("Pavimento 1", "IfcFurniture", "Mesa")], r.Removed.Select(c => (c.Storey, c.Class, c.Name)));
        Assert.Equal([("Pavimento 1", "IfcWall", "Parede P1")], r.Changed.Select(c => (c.Storey, c.Class, c.Name)));
        Assert.Equal(8.4, Length(r.Lines.Where(l => l.Layer == "Pavimento 1 · " + IfcPlanRevision.ChangedLayer)), 9);
        Assert.All(r.Lines.Where(l => l.Layer.EndsWith(IfcPlanRevision.ChangedLayer, StringComparison.Ordinal)), l => Assert.InRange(l.Y1, 3.5 - 1e-9, 3.7 + 1e-9));
        Assert.Equal(24, r.Lines.Count(l => l.Layer.EndsWith(IfcPlanRevision.RemovedLayer, StringComparison.Ordinal)));
        Assert.True(IfcPlanRevision.Compare(IfcPlanCut.Read(text), IfcPlanCut.Read(text)).IsEmpty);
    }
}
