using Reacao.Catalogs;
using Reacao.Catalogs.Profiles;
using Reacao.Catalogs.Materials;
using Reacao.Core.Model;
using Reacao.Editor.Catalog;
using Reacao.Editor.Results;
using Reacao.Interop.Revit;
using Xunit;

namespace Reacao.Editor.Tests;

// Ligações do modelo no pacote do Revit (ADR 0180, 10.1d).
public class RevitJointsTests
{
    [Fact]
    public void Connection_goes_with_the_revit_elements_and_the_one_without_type_says_why()
    {
        var steel = new RevitMaterial("ASTM A572 Grau 50", RevitMaterialKind.Steel);
        var model = RevitExchange.Import(new RevitPackage
        {
            Materials = [steel],
            Bars =
            [
                new(1, RevitBarKind.Column, new(0, 0, 0), new(0, 0, 6), new(1, 0, 0), "W 310 x 38,7", steel.Name),
                new(2, RevitBarKind.Beam, new(0, 0, 3), new(5, 0, 3), new(0, 0, 1), "W 310 x 38,7", steel.Name),
            ],
        }).Model;

        // O pilar foi dividido na viga: a ligação usa o trecho de cima, que no Revit é o elemento 1.
        var upper = model.PieceOf(1)!.Members.Max();
        var node = model.GetMember(2).Start.Id;
        var bolts = new BoltGroup(0.019, "ASTM F3125 A325", 3, 1, 0.075, 0, 0.035, 0.040);
        model.Connections =
        [
            new ShearPlateConnection(1, node, upper, 2, SupportFace.ColumnFlange, new ConnectionPlate(0.0095, 0.100, 0.220, "ASTM A36"), bolts, new FilletWeld(0.006, 0.220, 485e3)),
            new GenericConnection(2, node, upper, 2, SupportFace.ColumnFlange, []),
        ];
        var package = RevitPackage.FromJson(RevitJoints.AddTo(RevitExchange.Export(model).Package, model).ToJson());

        var c = Assert.Single(package.Connections);
        Assert.Equal((1, "Shear plate", 3.0), (c.Number, c.Type, c.Point.Z));
        Assert.Equal([1, 2], c.Bars);
        Assert.Equal(new Guid("b490a703-5b6d-4b7a-8471-752133527925"), c.TypeId);
        Assert.Equal(0.0095, c.Values["plate.thickness"]);
        Assert.Contains(package.Warnings, w => w.StartsWith("Ligação 2"));
    }

    [Fact]
    public void Connection_made_in_revit_comes_back_once_as_the_same_type()
    {
        var steel = new RevitMaterial("ASTM A572 Grau 50", RevitMaterialKind.Steel);
        static RevitConnection Joint(string type, int number, RevitPoint at, params int[] bars) =>
            new(number, type, bars, at, new Dictionary<string, double>(), new Dictionary<string, string>()) { TypeId = Reacao.Connections.Model.RevitConnections.Guids[type] };
        var package = RevitPackage.FromJson(new RevitPackage
        {
            Materials = [steel],
            Bars =
            [
                new(1, RevitBarKind.Column, new(0, 0, 0), new(0, 0, 6), new(1, 0, 0), "W 310 x 38,7", steel.Name),
                new(2, RevitBarKind.Beam, new(0, 0, 3), new(5, 0, 3), new(0, 0, 1), "W 310 x 38,7", steel.Name),
                new(3, RevitBarKind.Beam, new(9, 0, 3), new(12, 0, 3), new(0, 0, 1), "W 310 x 38,7", steel.Name),
            ],
            Connections = [Joint("Clip angle", 0, new(0.1, 0, 3), 1, 2), Joint("Base plate", 7, new(0, 0, 0), 1), Joint("Through plate", 0, new(0, 0, 3), 1, 2), Joint("Shear plate", 0, new(9, 0, 3), 1, 3)],
        }.ToJson());
        var model = RevitExchange.Import(package).Model;

        var (joints, warnings) = RevitJoints.Read(package, model);
        Assert.Equal([typeof(DoubleAngleConnection), typeof(ColumnBaseConnection)], joints.Select(c => c.GetType()));
        Assert.Equal((8, 2, 3.0), (joints[0].Id, joints[0].SupportedMember, model.GetNode(joints[0].Node).Z));
        Assert.Equal((7, 0.0), (joints[1].Id, model.GetNode(joints[1].Node).Z));
        Assert.Contains(warnings, w => w.Contains("Shear plate") && w.Contains("não se encontram"));

        // De volta ao Revit é o mesmo tipo, e ler de novo não repete nenhuma.
        model.Connections = [.. joints];
        var back = RevitJoints.AddTo(RevitExchange.Export(model).Package, model);
        Assert.Equal([(8, "Clip angle"), (7, "Base plate")], back.Connections.Select(c => (c.Number, c.Type)));
        Assert.Empty(RevitJoints.Read(package, model).New);
    }

    /// <summary>
    /// Tipos de três ou mais barras: vigas dos dois lados, cartela com duas e três diagonais, chapa no meio do X e terças. A ligação que o
    /// Reação montou para o tipo volta do Revit com o mesmo tipo e as mesmas barras.
    /// </summary>
    [Theory]
    [InlineData("Double side end plate with safety bolt", "vigas")]
    [InlineData("Double side clip angle", "vigas")]
    [InlineData("Through plate", "pilar")]
    [InlineData("Gusset plate for 2 diagonals", "diagonais")]
    [InlineData("Gusset plate in center", "canto")]
    [InlineData("Four diagonals - middle gusset plate", "x")]
    [InlineData("Two purlins with bolts", "terças")]
    [InlineData("Two purlins with welds", "terças")]
    [InlineData("Double purlin splice angle connection", "terças")]
    [InlineData("Double purlin splice folded plate connection", "terças")]
    [InlineData("Lap purlin plate", "terças")]
    [InlineData("Gusset plate at one diagonal", "diagonal")]
    [InlineData("Single purlin angle", "terça")]
    [InlineData("Single purlin tee", "terça")]
    [InlineData("Double purlin splice tee connection", "terças")]
    [InlineData("Tube angle bracing", "tubo")]
    [InlineData("Flat bracing with tension bolt", "chata")]
    [InlineData("Bracing I splice angle single", "i")]
    [InlineData("I bracing splice full gusset simple", "i")]
    public void Connection_of_several_bars_made_in_revit_comes_back(string type, string what)
    {
        const string I = "W 310 x 38,7", Small = "W 200 x 26,6", L = "L 76,20 x 6,35", C = "Ue 200 x 75 x 20 x 2,00";
        RevitPoint O = new(0, 0, 0), X = new(1, 0, 0), Z = new(0, 0, 1);
        var steel = new RevitMaterial("ASTM A572 Grau 50", RevitMaterialKind.Steel);
        RevitBar Bar(int id, RevitBarKind kind, RevitPoint a, RevitPoint b, string section) =>
            new(id, kind, a, b, kind == RevitBarKind.Column ? X : Z, section, steel.Name);
        RevitBar Beam(int id, double x, double y, double z, string section) => Bar(id, RevitBarKind.Beam, O, new(x, y, z), section);
        RevitBar Brace(int id, double x, double z) => Bar(id, RevitBarKind.Brace, O, new(x, 0, z), L);
        List<RevitBar> bars = what switch
        {
            "vigas" => [Bar(1, RevitBarKind.Beam, new(0, -4, 0), new(0, 4, 0), "W 530 x 72,0"), Beam(2, 5, 0, 0, Small), Beam(3, -5, 0, 0, Small)],
            "pilar" => [Bar(1, RevitBarKind.Column, new(0, 0, -4), new(0, 0, 4), I), Beam(2, 5, 0, 0, Small), Beam(3, -5, 0, 0, Small)],
            "diagonais" => [Bar(1, RevitBarKind.Beam, new(-4, 0, 0), new(4, 0, 0), I), Brace(2, 3, -3), Brace(3, -3, -3)],
            "diagonal" => [Bar(1, RevitBarKind.Beam, new(-4, 0, 0), new(4, 0, 0), I), Brace(2, 3, -3)],
            "i" => [Bar(1, RevitBarKind.Column, new(0, 0, -4), new(0, 0, 4), "W 310 x 38,7"), Bar(2, RevitBarKind.Brace, O, new(3, 0, 3), Small)],
            "chata" => [Bar(1, RevitBarKind.Column, new(0, 0, -4), new(0, 0, 4), Small), Bar(2, RevitBarKind.Brace, O, new(3, 0, 3), "Chata 50,80 x 6,35")],
            "tubo" => [Bar(1, RevitBarKind.Column, new(0, 0, -4), new(0, 0, 4), Small), Bar(2, RevitBarKind.Brace, O, new(3, 0, 3), "Tubo Ø 88,90 x 4,75")],
            "canto" => [Brace(1, 3, 0), Brace(2, 0, -3), Brace(3, 3, -3)],
            "x" => [Brace(1, 3, 3), Brace(2, -3, 3), Brace(3, -3, -3), Brace(4, 3, -3)],
            "terças" => [Bar(1, RevitBarKind.Beam, new(0, -4, 0), new(0, 4, 0), I), Beam(2, 5, 0, 0, C), Beam(3, -5, 0, 0, C)],
            _ => [Bar(1, RevitBarKind.Beam, new(0, -4, 0), new(0, 4, 0), I), Beam(2, 5, 0, 0, C)],
        };
        var package = new RevitPackage
        {
            Materials = [steel],
            Bars = bars,
            Connections = [new(0, type, [.. bars.Select(b => b.Id)], O, new Dictionary<string, double>(), new Dictionary<string, string>()) { TypeId = Reacao.Connections.Model.RevitConnections.Guids[type] }],
        };
        var model = RevitExchange.Import(package).Model;

        var (joints, warnings) = RevitJoints.Read(package, model);
        Assert.True(joints.Count == 1, string.Join("; ", warnings));

        // De volta ao Revit é o mesmo tipo nas mesmas barras, e ler de novo não repete.
        model.Connections = [.. joints];
        var back = RevitJoints.AddTo(RevitExchange.Export(model).Package, model);
        Assert.Equal(type, Assert.Single(back.Connections).Type);
        Assert.Equal(bars.Select(b => b.Id), back.Connections[0].Bars.Order());
        Assert.Empty(RevitJoints.Read(package, model).New);

        // Terça em cima da viga: meia altura do W 310 x 38,7 (310 mm) mais meia da terça (200 mm), acima da linha do modelo.
        // O centroide da L 76,20 fica 17,2 mm fora do meio da caixa.
        Assert.All(back.Bars, b => Assert.Equal(what.StartsWith("terça", StringComparison.Ordinal) && b.Id > 1 ? 0.255 : b.Section == L ? 0.017211 : 0, b.Offset, 6));
    }

    /// <summary>Dois Ue costas com costas: o template não tem a família, então o contorno vai no pacote, com a área das duas peças.</summary>
    [Theory]
    [InlineData(false, false, 0.155)] // meia altura do W 310 x 38,7
    [InlineData(true, false, 0.0029)] // meia alma de 5,8 mm
    [InlineData(false, true, 0.155)]
    public void Bar_welded_to_the_column_stops_at_its_face(bool web, bool beam, double cut)
    {
        var model = new StructuralModel();
        var steel = SteelGrades.All.First(g => g.Name == "ASTM A36").ToCoreMaterial();
        Section Of(string name) => RevitExchange.ProfileOf(name)!.ToCoreSection();
        var top = model.AddNode(2, 0, 0, 5);
        model.AddMember(new Member(1, model.AddNode(1, 0, 0, 0), top, Of("W 310 x 38,7"), steel) { Design = new MemberDesign { Role = MemberRole.Column } });
        // O banzo chega pela ponta final.
        model.AddMember(new Member(2, web ? model.AddNode(3, 0, 4, 5) : model.AddNode(3, 4, 0, 5), top, Of(beam ? "W 200 x 26,6" : "U 150 x 50 x 4,75"), steel));
        model.Connections = [beam ? Reacao.Connections.Model.ClassicTemplates.WeldedBeam(model, 1, 2, 1, 2) : Reacao.Connections.Model.BracingTemplates.ChannelEnd(model, 1, 2, 1, 2, 0.005)];

        var package = RevitPackage.FromJson(RevitJoints.AddTo(RevitExchange.Export(model).Package, model).ToJson());
        var chord = package.Bars.Single(b => b.Id == 2);
        Assert.Equal((0.0, cut), (chord.CutAtStart, Math.Round(chord.CutAtEnd, 6)));
        Assert.Equal(0, package.Bars.Single(b => b.Id == 1).CutAtEnd);

        // Sem o recuo no Revit a barra é atualizada (meia alma cabe na tolerância); com ele, e com o sentido trocado, é a mesma.
        RevitPackage With(RevitBar bar) => package with { Bars = package.Bars.Select(b => b.Id == 2 ? bar : b).ToList() };
        Assert.Equal(cut < RevitPlan.Tolerance ? 2 : 1, RevitPlan.Compare(With(chord with { CutAtEnd = 0 }), package, _ => true).Unchanged);
        Assert.Equal(2, RevitPlan.Compare(With(chord with { Start = chord.End, End = chord.Start, CutAtStart = chord.CutAtEnd, CutAtEnd = 0, Side = -chord.Side }), package, _ => true).Unchanged);
    }

    /// <summary>A diagonal a 45° no pilar: a face fica a meia largura do pilar, e a seção passa dela para o corte tirar o canto.</summary>
    [Theory]
    [InlineData(false)]
    [InlineData(true)]
    public void Diagonal_welded_to_the_column_is_cut_at_its_face(bool end)
    {
        var model = new StructuralModel();
        var steel = SteelGrades.All.First(g => g.Name == "ASTM A36").ToCoreMaterial();
        Section Of(string name) => RevitExchange.ProfileOf(name)!.ToCoreSection();
        var top = model.AddNode(2, 0, 0, 5);
        var low = model.AddNode(3, 4, 0, 1);
        model.AddMember(new Member(1, model.AddNode(1, 0, 0, 0), top, Of("W 310 x 38,7"), steel) { Design = new MemberDesign { Role = MemberRole.Column } });
        model.AddMember(end ? new Member(2, low, top, Of("U 150 x 50 x 4,75"), steel) : new Member(2, top, low, Of("U 150 x 50 x 4,75"), steel));
        model.Connections = [Reacao.Connections.Model.BracingTemplates.ChannelEnd(model, 1, 2, 1, 2, 0.005)];

        var bar = RevitPackage.FromJson(RevitJoints.AddTo(RevitExchange.Export(model).Package, model).ToJson()).Bars.Single(b => b.Id == 2);
        var (cut, face) = end ? (bar.CutAtEnd, bar.FaceAtEnd) : (bar.CutAtStart, bar.FaceAtStart);
        Assert.Equal(0.155 * Math.Sqrt(2), face, 6);
        // A 45°, o canto fica atrás do eixo tanto quanto a meia altura da seção no plano vertical (75 mm com a alma nele).
        Assert.Equal(0.075, face - cut, 6);
        Assert.Equal((0.0, 0.0), end ? (bar.CutAtStart, bar.FaceAtStart) : (bar.CutAtEnd, bar.FaceAtEnd));
    }

    /// <summary>As duas mãos-francesas do banzo U: cada cartela leva o lugar dos parafusos, do nó para fora, com a barra lançada num sentido ou no outro.</summary>
    [Fact]
    public void Gussets_of_the_fly_braces_say_where_their_bolts_are()
    {
        var model = new StructuralModel();
        var steel = SteelGrades.All.First(g => g.Name == "ASTM A36").ToCoreMaterial();
        Section Of(string name) => RevitExchange.ProfileOf(name)!.ToCoreSection();
        var node = model.AddNode(1, 0, 0, 5);
        model.AddMember(new Member(1, node, model.AddNode(2, 4, 0, 5), Of("U 150 x 50 x 4,75"), steel) { Design = new MemberDesign { Role = MemberRole.Beam } });
        model.AddMember(new Member(2, node, model.AddNode(3, 0, 0.5, 5.5), Of("L 50,80 x 3,17"), steel) { Design = new MemberDesign { Role = MemberRole.Brace } });
        model.AddMember(new Member(3, model.AddNode(4, 0, -0.5, 5.5), node, Of("L 50,80 x 3,17"), steel) { Design = new MemberDesign { Role = MemberRole.Brace } });
        var layout = new Reacao.Connections.Design.BraceLayout(2, 0.016, 0.050, 0.035, 0.008, 0, 0, 0.006);
        model.Connections = [Reacao.Connections.Model.BracingTemplates.Brace(model, 1, 1, 2, 1, layout), Reacao.Connections.Model.BracingTemplates.Brace(model, 2, 1, 3, 1, layout)];

        var made = RevitPackage.FromJson(RevitJoints.AddTo(RevitExchange.Export(model).Package, model).ToJson()).Connections;
        Assert.Equal(["Gusset plate at one diagonal", "Gusset plate at one diagonal"], made.Select(c => c.Type));
        var bars = RevitExchange.Export(model).Package.Bars;
        // O banzo tem a alma 12,1 mm atrás da linha (CentroidX do U) e o meio da caixa 12,9 mm à frente; a cantoneira, 12,0 mm nas duas direções.
        Assert.Equal((0.0, 0.0129), (bars[0].Offset, Math.Round(bars[0].Side, 4)));
        Assert.All(bars.Skip(1), b => Assert.Equal((0.012, 0.012), (Math.Round(b.Offset, 3), Math.Round(b.Side, 3))));
        Assert.All(made, c => Assert.Equal((c.Values["bolt.1.x"], 0.0246), (c.Values["bolt.at"], Math.Round(c.Values["plate.side"], 6))));
        var h = Math.Sqrt(0.5);
        Assert.Equal([(0.0, h, h), (0.0, -h, h)], made.Select(c => (c.Values["brace.x"], c.Values["brace.y"], c.Values["brace.z"])), (x, y) =>
            Math.Abs(x.Item1 - y.Item1) + Math.Abs(x.Item2 - y.Item2) + Math.Abs(x.Item3 - y.Item3) < 1e-9);
    }

    /// <summary>
    /// As duas chapas que prolongam as abas do banzo U vão com a forma do cálculo: o plano do meio a 75 − 4,75/2 do eixo (face de dentro da chapa na
    /// face de dentro da aba de 4,75 mm) e a borda de fora 60 mm além da ponta da aba, que fica a 50 − 12,07 mm do eixo. A solda fica no aviso.
    /// </summary>
    [Fact]
    public void Plates_that_extend_the_chord_flanges_go_loose()
    {
        var model = new StructuralModel();
        var steel = SteelGrades.All.First(g => g.Name == "ASTM A36").ToCoreMaterial();
        Section Of(string name) => RevitExchange.ProfileOf(name)!.ToCoreSection(Reacao.Catalogs.BendingAxis.Y);
        var node = model.AddNode(1, 0, 0, 5);
        var chord = Of("U 150 x 50 x 4,75");
        model.AddMember(new Member(1, model.AddNode(2, -1, 0, 5), node, chord, steel) { RollAngle = Math.PI, Design = new MemberDesign { Role = MemberRole.Beam } });
        model.AddMember(new Member(2, node, model.AddNode(3, 1, 0, 5), chord, steel) { RollAngle = Math.PI, Design = new MemberDesign { Role = MemberRole.Beam } });
        model.SetPiece(new MemberPiece("B1", [1, 2]));
        model.AddMember(new Member(3, node, model.AddNode(4, 0, 0, 4), Of("U 125 x 50 x 2,25"), steel) { Design = new MemberDesign { Role = MemberRole.Brace } });
        model.Connections = [Reacao.Connections.Model.BracingTemplates.ChannelJoint(model, 7, 1, 2, [new(3, 0.05, 0.003)], through: 1, plate: new(0.060, 0.00475))];

        var package = RevitPackage.FromJson(RevitJoints.AddTo(RevitExchange.Export(model).Package, model).ToJson());
        Assert.Empty(package.Connections);
        Assert.Contains(package.Warnings, w => w.Contains("Ligação 7", StringComparison.Ordinal) && w.Contains("a solda não", StringComparison.Ordinal));
        Assert.Equal(2, package.Plates.Count);
        Assert.Equal([-0.072625, 0.072625], package.Plates.Select(p => Math.Round(p.Center.Y, 6)).Order());
        // Um elemento só no Revit para as duas metades do banzo.
        Assert.All(package.Plates, p =>
        {
            Assert.Contains(package.Bars, b => b.Id == p.Bar && b.Length > 1.9);
            Assert.Equal((0.00475, "ASTM A36"), (p.Thickness, p.Steel));
            Assert.Equal(1, Math.Abs(p.Normal.Y), 9);
            Assert.Single(p.Contour.Select(q => Math.Round(q.Y, 6)).Distinct());
            Assert.Equal((5 - 0.03793, 5 - 0.09793), (p.Contour.Max(q => q.Z), p.Contour.Min(q => q.Z)), (a, b) => Math.Abs(a.Item1 - b.Item1) + Math.Abs(a.Item2 - b.Item2) < 1e-4);
        });
    }

    /// <summary>
    /// A terça sobe para cima da viga no pacote, com a cartela da mão-francesa: a 45°, a borda da chapa na mesa de baixo e os parafusos ficam √2 vezes a
    /// subida mais perto do nó. Sem isso o Revit empurrava a chapa para dentro da mesa.
    /// </summary>
    [Theory]
    [InlineData(false)]
    [InlineData(true)]
    public void Gusset_under_the_raised_purlin_goes_up_with_it(bool end)
    {
        var model = new StructuralModel();
        var steel = SteelGrades.All.First(g => g.Name == "ASTM A36").ToCoreMaterial();
        Section Of(string name) => RevitExchange.ProfileOf(name)!.ToCoreSection();
        var node = model.AddNode(1, 0, 0, 5);
        model.AddMember(new Member(1, model.AddNode(2, -3, 0, 5), node, Of("W 200 x 26,6"), steel) { Design = new MemberDesign { Role = MemberRole.Beam } });
        var (tip, low) = (model.AddNode(4, 0, 1, 5), model.AddNode(5, 0, 0.5, 4.5));
        model.AddMember(new Member(2, node, tip, Of("U 150 x 50 x 4,75"), steel) { Design = new MemberDesign { Role = MemberRole.Purlin } });
        model.AddMember(new Member(3, tip, model.AddNode(3, 0, 4, 5), model.GetMember(2).Section, steel) { Design = new MemberDesign { Role = MemberRole.Purlin } });
        model.SetPiece(new MemberPiece("T1", [2, 3]));
        model.AddMember(end ? new Member(9, low, tip, Of("L 50,80 x 3,17"), steel) { Design = new MemberDesign { Role = MemberRole.Brace } }
            : new Member(9, tip, low, Of("L 50,80 x 3,17"), steel) { Design = new MemberDesign { Role = MemberRole.Brace } });
        model.Connections = [Reacao.Connections.Model.PurlinTemplates.Cleat(model, 1, 1, 1, [2], new(2, 0.016, 0.05, 0.03, 0.006, 0.005)),
            Reacao.Connections.Model.BracingTemplates.Brace(model, 2, 4, 9, 2, new Reacao.Connections.Design.BraceLayout(2, 0.016, 0.050, 0.035, 0.008, 0, 0, 0.006))];

        var package = RevitJoints.AddTo(RevitExchange.Export(model).Package, model);
        var purlin = package.Bars.Single(b => b.Id == 2);
        Assert.True(purlin.Offset > 0.1);
        var sent = package.Connections.Single(c => c.Number == 2);
        Assert.Null(sent.Gusset);
        Assert.Equal(sent.Values["bolt.1.x"] - purlin.Offset * Math.Sqrt(2), sent.Values["bolt.at"], 6);
        Assert.Equal((-Math.Sqrt(0.5), -Math.Sqrt(0.5)), (sent.Values["brace.y"], sent.Values["brace.z"]), (a, b) => Math.Abs(a.Item1 - b.Item1) + Math.Abs(a.Item2 - b.Item2) < 1e-9);
    }

    /// <summary>
    /// A cartela da mão-francesa que sai pelo lado aberto do U (banzo de baixo do galpão) fica perpendicular a ele e para na face de dentro da alma,
    /// a 12,07 − 4,75 mm do eixo. O tipo do Revit só monta a chapa no plano das duas barras, que atravessaria a alma: ela vai com a forma.
    /// </summary>
    [Fact]
    public void Gusset_inside_the_channel_goes_with_its_shape_and_the_one_in_the_plane_of_the_bars_does_not()
    {
        var steel = SteelGrades.All.First(g => g.Name == "ASTM A36").ToCoreMaterial();
        Section Of(string name) => RevitExchange.ProfileOf(name)!.ToCoreSection();
        StructuralModel Model(string chord, double x, double y)
        {
            var model = new StructuralModel();
            var node = model.AddNode(1, 0, 0, 5);
            model.AddMember(new Member(1, node, model.AddNode(2, 4, 0, 5), Of(chord), steel) { Design = new MemberDesign { Role = MemberRole.Beam } });
            model.AddMember(new Member(2, node, model.AddNode(3, x, y, 5.5), Of("L 50,80 x 3,17"), steel) { Design = new MemberDesign { Role = MemberRole.Brace } });
            model.Connections = [Reacao.Connections.Model.BracingTemplates.Brace(model, 1, 1, 2, 1, new Reacao.Connections.Design.BraceLayout(2, 0.016, 0.050, 0.035, 0.008, 0, 0, 0.006))];
            return model;
        }

        RevitConnection Sent(StructuralModel m) => Assert.Single(RevitPackage.FromJson(RevitJoints.AddTo(RevitExchange.Export(m).Package, m).ToJson()).Connections);
        var gusset = Sent(Model("U 150 x 50 x 4,75", 0, 0.5)).Gusset!;
        Assert.Equal(1, Math.Abs(gusset.Normal.X), 9);
        var web = gusset.Contour.Min(p => p.Y);
        Assert.Equal(-0.0073, web, 0.0001);
        Assert.Equal((web, web), (gusset.WeldStart.Y, gusset.WeldEnd.Y), (a, b) => Math.Abs(a.Item1 - b.Item1) + Math.Abs(a.Item2 - b.Item2) < 1e-9);
        Assert.InRange(Math.Abs(gusset.WeldStart.Z - gusset.WeldEnd.Z), 0.08, 0.137);

        // Na linha do meio da aba da mão-francesa (correção 76), a 45°: bolt.at ao longo do eixo e o recuo da aba (≈ 12 mm) para baixo.
        var m45 = Model("U 150 x 50 x 4,75", 0, 0.5);
        var sent = Sent(m45);
        var leg = Reacao.Connections.Design.BracingDesign.Section(m45.Members.Single(x => x.Id == 2))!.LegOffset;
        var (along, across) = ((gusset.Bolts.Y + gusset.Bolts.Z - 5) * Math.Sqrt(0.5), (gusset.Bolts.Z - 5 - gusset.Bolts.Y) * Math.Sqrt(0.5));
        Assert.Equal(sent.Values["bolt.at"], along, 1e-6);
        Assert.Equal(leg, across, 0.001);
        // A ponta da cantoneira recua: 35 mm até o primeiro parafuso, que fica a meio passo do centro.
        Assert.Equal(sent.Values["bolt.at"] - 0.025 - 0.035, gusset.Cut, 1e-6);

        Assert.Null(Sent(Model("W 200 x 26,6", 0.5, 0)).Gusset);

        // Com um montante no nó, a chapa vai embaixo da alma, soldada nos 150 mm da largura do U; e o banzo é o segundo trecho de uma peça, que
        // no Revit é um elemento só, com o número do primeiro.
        var under = new StructuralModel();
        var middle = under.AddNode(1, 4, 0, 5);
        under.AddMember(new Member(1, under.AddNode(2, 0, 0, 5), middle, Of("U 150 x 50 x 4,75"), steel) { Design = new MemberDesign { Role = MemberRole.Beam } });
        under.AddMember(new Member(2, middle, under.AddNode(3, 4, 0.5, 5.5), Of("L 50,80 x 3,17"), steel) { Design = new MemberDesign { Role = MemberRole.Brace } });
        under.AddMember(new Member(3, middle, under.AddNode(4, 4, 0.7, 5), Of("U 100 x 50 x 3,00"), steel) { Design = new MemberDesign { Role = MemberRole.Brace } });
        under.AddMember(new Member(4, middle, under.AddNode(5, 8, 0, 5), under.GetMember(1).Section, steel) { Design = new MemberDesign { Role = MemberRole.Beam } });
        under.SetPiece(new MemberPiece("B1", [1, 4]));
        under.Connections = [Reacao.Connections.Model.BracingTemplates.Brace(under, 1, 1, 2, 4, new Reacao.Connections.Design.BraceLayout(2, 0.016, 0.050, 0.035, 0.008, 0, 0, 0.006))];
        var below = Sent(under);
        Assert.Equal(1, below.Bars[0]);
        Assert.Equal(0.150, below.Gusset!.WeldStart.DistanceTo(below.Gusset.WeldEnd), 0.001);
        Assert.Equal(-0.0121, below.Gusset.WeldStart.Y, 0.001);
    }

    [Fact]
    public void Section_without_family_goes_with_its_contour()
    {
        var section = CompositeReferences.ToSection(new CompositeSection(RevitExchange.ProfileOf("UE 150 x 60 x 20 x 2,00")!, CompositeArrangement.DoubleI, CompositeConnection.Welded));
        var model = new StructuralModel();
        model.AddMember(new Member(1, model.AddNode(1, 0, 0, 0), model.AddNode(2, 5, 0, 0), section, SteelGrades.All.First(g => g.Name == "ASTM A36").ToCoreMaterial()));

        var sent = Assert.Single(RevitPackage.FromJson(RevitJoints.AddTo(RevitExchange.Export(model).Package, model).ToJson()).Sections);
        Assert.Empty(sent.Recipes);
        var area = sent.Contour.Sum(l => Enumerable.Range(0, l.Count / 2).Sum(i => (l[2 * i] * l[(2 * i + 3) % l.Count] - l[(2 * i + 2) % l.Count] * l[2 * i + 1]) / 2));
        Assert.Equal(1, area / section.Area, 0.01);
    }
}
