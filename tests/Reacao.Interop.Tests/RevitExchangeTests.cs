using Reacao.Catalogs;
using Reacao.Catalogs.Materials;
using Reacao.Catalogs.Profiles;
using Reacao.Catalogs.Sections;
using Reacao.Core.Model;
using Reacao.Interop.Revit;
using Reacao.Solver;
using Xunit;

namespace Reacao.Interop.Tests;

// Troca com o Revit (ADR 0180): mapeamento, divisão nos nós e ida e volta do pacote.
public class RevitExchangeTests
{
    private static readonly RevitPoint Z = new(0, 0, 1);
    private static readonly RevitMaterial Steel = new("ASTM A572 Grau 50", RevitMaterialKind.Steel);

    private static RevitBar Beam(int id, RevitPoint a, RevitPoint b, string section = "W310X38.7", string material = "ASTM A572 Grau 50") =>
        new(id, RevitBarKind.Beam, a, b, Z, section, material);

    /// <summary>Pórtico em T: pilar contínuo de 6 m com viga a 3 m, ponta da viga 2 mm fora do eixo.</summary>
    private static RevitPackage Frame() => new()
    {
        Project = "Galpão",
        Levels = [new("Térreo", 0), new("Cobertura", 6)],
        Grids = [new("A", 0, -1, 0, 5)],
        Materials = [Steel],
        Bars =
        [
            new(10, RevitBarKind.Column, new(0, 0, 0), new(0, 0, 6), new(1, 0, 0), "W 310 x 38,7", Steel.Name),
            Beam(20, new(0.002, 0, 3), new(5, 0, 3)) with { Justification = RevitJustification.Top, ReleasesAtEnd = [false, false, false, false, true, true] },
        ],
        Supports = [new(new(0, 0, 0), [true, true, true, true, true, true]), new(new(5, 0, 3), [true, true, true, false, false, false])],
    };

    [Fact]
    public void Column_is_split_at_the_beam_and_becomes_a_piece()
    {
        var (model, warnings) = RevitExchange.Import(RevitPackage.FromJson(Frame().ToJson()));

        Assert.Empty(warnings);
        Assert.Equal(4, model.Nodes.Count);
        Assert.Equal([10, 20, 21], model.Members.Select(m => m.Id).Order());
        Assert.Equal([10, 21], model.PieceOf(10)!.Members.Order());
        Assert.Equal(2, model.Supports.Count);
        Assert.Equal("Galpão", model.Project.Work);
        Assert.Equal(6, model.Levels.Single(l => l.Name == "Cobertura").Elevation);
        var beam = model.GetMember(20);
        Assert.Equal("W 310 x 38,7", beam.Section.Profile!.Designation);
        Assert.Equal(EndConnection.Rigid, beam.ConnectionAtStart);
        Assert.Equal(EndConnection.Pinned, beam.ConnectionAtEnd);
        Assert.Equal(InsertionPoint.TopCenter, beam.Placement!.Point);
        Assert.Equal(MemberRole.Column, model.GetMember(21).Design!.Role);
    }

    [Fact]
    public void Round_trip_rebuilds_the_physical_bars_and_changes_nothing_in_revit()
    {
        var sent = Frame();
        var back = RevitExchange.Export(RevitExchange.Import(sent).Model).Package;

        var plan = RevitPlan.Compare(sent, RevitPackage.FromJson(back.ToJson()), b => b.Section is "W 310 x 38,7" or "W310X38.7");
        Assert.Equal(2, plan.Unchanged);
        Assert.Equal([10, 20], back.Bars.Select(b => b.Id));
        Assert.Equal(21, back.LastNumber);
        var column = back.Bars[0];
        Assert.Equal((0, 6), (column.Start.Z, column.End.Z));
        Assert.Equal(RevitBarKind.Column, column.Kind);
        Assert.Equal(1, Math.Abs(column.Up.X), 9);
        Assert.Equal([false, false, false, false, true, true], back.Bars[1].ReleasesAtEnd!);
        Assert.Equal(RevitJustification.Top, back.Bars[1].Justification);
        Assert.Empty(plan.Create);
        Assert.Empty(plan.OnlyInRevit);
        Assert.Empty(plan.MissingSections);
    }

    [Theory]
    [InlineData(0, 0, 1, 1, 0, 0)] // pilar com a altura em X
    [InlineData(0, 0, 1, 0, 1, 0)] // pilar girado 90°
    [InlineData(0, 0, -1, 0.6, 0.8, 0)] // pilar de cima para baixo, girado
    [InlineData(1, 0, 0, 0, 0, 1)] // viga em pé
    [InlineData(0.6, 0.8, 0, 0.8, -0.6, 0)] // viga deitada, oblíqua em planta
    [InlineData(0.6, 0, 0.8, 0, 1, 0)] // diagonal girada
    public void Section_height_keeps_its_direction(double dx, double dy, double dz, double ux, double uy, double uz)
    {
        var bar = Beam(1, new(1, 2, 3), new(1 + 4 * dx, 2 + 4 * dy, 3 + 4 * dz)) with { Up = new(ux, uy, uz) };
        var back = RevitExchange.Export(RevitExchange.Import(new RevitPackage { Materials = [Steel], Bars = [bar] }).Model).Package.Bars.Single();

        Assert.Equal(ux, back.Up.X, 9);
        Assert.Equal(uy, back.Up.Y, 9);
        Assert.Equal(uz, back.Up.Z, 9);
    }

    [Fact]
    public void Flat_profile_goes_out_with_the_web_horizontal()
    {
        var model = new StructuralModel();
        var section = ProfileCatalogs.FindAll("W 310 x 38,7")[0].ToCoreSection(BendingAxis.Y);
        model.AddMember(new Member(1, model.AddNode(1, 0, 0, 0), model.AddNode(2, 4, 0, 0), section, SteelGrades.A572Grade50.ToCoreMaterial()));

        var package = RevitExchange.Export(model).Package;
        Assert.Equal((345e3, 450e3), (package.Materials.Single(m => m.Kind == RevitMaterialKind.Steel).Fy, package.Materials.Single(m => m.Kind == RevitMaterialKind.Steel).Fu)); // ASTM A572 Grau 50
        Assert.Equal(1, Math.Abs(package.Bars[0].Up.Y), 9);
        Assert.True(package.Sections[0].StrongInertia > package.Sections[0].WeakInertia);

        // De volta, o perfil entra em pé e girado: a mesma rigidez em cada plano.
        var member = RevitExchange.Import(package).Model.GetMember(1);
        Assert.Equal(Math.PI / 2, Math.Abs(member.RollAngle), 9);
        Assert.Equal(section.InertiaY, member.Section.InertiaZ, 12);
    }

    [Fact]
    public void Imported_cantilever_matches_the_closed_form()
    {
        // Balanço com carga na ponta: δ = P·L³/(3·E·I), Hibbeler, Resistência dos Materiais, 7ª ed., Apêndice C.
        var bar = Beam(1, new(0, 0, 0), new(3, 0, 0));
        var support = new RevitSupport(new(0, 0, 0), [true, true, true, true, true, true]);
        var model = RevitExchange.Import(new RevitPackage { Materials = [Steel], Bars = [bar], Supports = [support] }).Model;
        var load = model.AddLoadCase(new LoadCase("P", includeSelfWeight: false).Add(new NodalLoad(model.GetNode(2), Fz: -10)));

        var m = model.GetMember(1);
        var expected = -10 * 27 / (3 * m.Material.ElasticModulus * m.Section.InertiaY);
        Assert.Equal(expected, LinearStaticAnalysis.Run(model, load).Displacement(2).Uz, 9);
    }

    [Fact]
    public void Concrete_goes_by_size_and_strength_and_comes_back_as_the_same_type()
    {
        var section = new RevitSection("300 x 450mm", "M_Concrete-Rectangular-Column", RevitShape.Rectangle, 0.3, 0.45);
        var material = new RevitMaterial("Concreto, moldado no local, 30 MPa", RevitMaterialKind.Concrete, Fck: 30);
        var sent = new RevitPackage
        {
            Sections = [section],
            Materials = [material],
            Bars = [new(1, RevitBarKind.Column, new(0, 0, 0), new(0, 0, 3), new(1, 0, 0), section.Name, material.Name)],
        };
        var model = RevitExchange.Import(sent).Model;

        Assert.Equal(0.3 * 0.45, model.GetMember(1).Section.Area, 12);
        Assert.Equal(0.3 * Math.Pow(0.45, 3) / 12, model.GetMember(1).Section.InertiaY, 12);
        Assert.Equal("C30", model.GetMember(1).Material.Name);
        Assert.Equal(1, RevitPlan.Compare(sent, RevitExchange.Export(model).Package, _ => true).Unchanged);
    }

    [Fact]
    public void Revit_steel_name_finds_the_grade_and_comes_back_as_the_same_material()
    {
        var material = new RevitMaterial("Steel ASTM A572 Grade 50", RevitMaterialKind.Steel);
        var sent = new RevitPackage { Materials = [material], Bars = [Beam(1, new(0, 0, 0), new(5, 0, 0), material: material.Name)] };
        var model = RevitExchange.Import(sent).Model;

        Assert.Equal(SteelGrades.A572Grade50.Name, model.GetMember(1).Material.Name);
        Assert.Equal(1, RevitPlan.Compare(sent, RevitExchange.Export(model).Package, _ => false).Unchanged);
    }

    [Fact]
    public void Numbers_are_kept_copies_get_new_ones_and_new_bars_skip_the_room_left_for_the_segments()
    {
        var (first, mark) = RevitNumbering.Assign([null, null, null], 0);
        Assert.Equal([1, 2, 3], first);
        Assert.True(mark > 1000);

        // A quarta é cópia da segunda.
        var (second, after) = RevitNumbering.Assign([1, 2, 3, 2], mark);
        Assert.Equal([1, 2, 3, mark + 1], second);

        Assert.Equal((after, 4), (RevitNumbering.Assign(second.Select(n => (int?)n).ToList(), after).Mark, second.Distinct().Count()));
    }

    [Fact]
    public void Plan_lists_what_changes_and_never_deletes()
    {
        var a = Beam(1, new(0, 0, 0), new(5, 0, 0));
        var current = new RevitPackage { Bars = [a, Beam(2, new(0, 1, 0), new(5, 1, 0)), Beam(3, new(0, 2, 0), new(5, 2, 0))] };
        var incoming = new RevitPackage
        {
            Bars =
            [
                a with { Start = a.End, End = a.Start },
                Beam(2, new(0, 1, 0), new(6, 1, 0)),
                Beam(4, new(0, 3, 0), new(5, 3, 0)),
                Beam(5, new(0, 4, 0), new(5, 4, 0), "W 999 x 1"),
            ],
        };

        var plan = RevitPlan.Compare(current, incoming, b => b.Section is "W 310 x 38,7" or "W310X38.7");
        Assert.Equal(1, plan.Unchanged);
        Assert.Equal([2], plan.Update.Select(b => b.Id));
        Assert.Equal([4], plan.Create.Select(b => b.Id));
        Assert.Equal([3], plan.OnlyInRevit);
        Assert.Equal(["W 999 x 1"], plan.MissingSections);
    }

    [Fact]
    public void Inch_named_type_uses_the_catalog_and_comes_back_as_the_same_type()
    {
        // Inércia errada de propósito, como nos tipos do modelo de exemplo do Revit: vale a do catálogo.
        var sent = new RevitPackage
        {
            Sections = [new("W18x55", Width: 0.191, Height: 0.46, Area: 0.0104, StrongInertia: 1, WeakInertia: 1, Torsion: 1)],
            Materials = [Steel],
            Bars = [Beam(1, new(0, 0, 0), new(5, 0, 0), "W18x55")],
        };
        var (model, warnings) = RevitExchange.Import(sent);

        Assert.Equal("W 460 x 82,0", model.GetMember(1).Section.Profile!.Designation);
        Assert.DoesNotContain(warnings, w => w.Contains("medida diferente"));
        Assert.Equal(1, RevitPlan.Compare(sent, RevitPackage.FromJson(RevitExchange.Export(model).Package.ToJson()), _ => true).Unchanged);
    }

    [Fact]
    public void Type_whose_size_contradicts_its_name_is_reported()
    {
        var (_, warnings) = RevitExchange.Import(Frame() with { Sections = [new("W 310 x 38,7", Height: 0.45)] });

        Assert.Contains(warnings, w => w.Contains("W 310 x 38,7") && w.Contains("altura 450"));
    }

    [Fact]
    public void Bar_repeated_over_a_longer_one_is_skipped_and_nothing_changes_in_revit()
    {
        var sent = Frame() with { Bars = [.. Frame().Bars, Beam(5, new(1, 0, 3), new(3, 0, 3)), Beam(6, new(4, 0, 3), new(6, 0, 3))] };
        var (model, warnings) = RevitExchange.Import(sent);
        var plan = RevitPlan.Compare(sent, RevitExchange.Export(model).Package, b => b.Section is "W 310 x 38,7" or "W310X38.7");

        Assert.Contains(warnings, w => w.Contains("repetidas: 5, 6"));
        Assert.Empty(plan.Create);
        Assert.Empty(plan.Update);
        Assert.Equal([5, 6], plan.OnlyInRevit);
    }

    [Fact]
    public void End_near_a_corner_goes_to_the_far_axis_and_the_bars_stay_whole()
    {
        // Caso do Snowdon Towers: viga transversal chega a 13 mm da ponta e 4 mm fora do eixo da outra.
        var sent = new RevitPackage
        {
            Materials = [Steel],
            Bars = [Beam(1, new(0, 0, 3), new(3, 0, 3)), Beam(2, new(2.987, 0.0043, 3), new(2.987, 2, 3)), Beam(3, new(2.987, -2, 3), new(2.987, 0.02, 3))],
        };
        var plan = RevitPlan.Compare(sent, RevitExchange.Export(RevitExchange.Import(sent).Model).Package, b => b.Section is "W 310 x 38,7" or "W310X38.7");

        Assert.Empty(plan.Create);
        Assert.DoesNotContain(plan.Update, b => b.Id == 1);
    }

    [Theory]
    // Cotas dos tipos do template do Dubairro; ey, r e R vêm repetidos de outra bitola e não identificam o tipo.
    [InlineData("C100x50x17x2.65", "Perfil Tipo C - Simples", 0.100, 0.050, 0.00266, true)]
    [InlineData("C outro", "Perfil Tipo C - Simples", 0.100, 0.050, 0.00266, true)]
    [InlineData("C100x50x17x3.00", "Perfil Tipo C - Simples", 0.100, 0.050, 0.003, false)]
    [InlineData("C outro", "Outra família", 0.100, 0.050, 0.00266, false)]
    public void Template_type_is_recognized_by_family_and_dimensions(string name, string family, double d, double b, double t, bool same)
    {
        var section = SectionInRevit("UE 100 x 50 x 17 x 2,65");
        var loaded = new RevitSection(name, family) { Parameters = new Dictionary<string, double> { ["D"] = d, ["B"] = b, ["d"] = 0.017, ["t"] = t } };

        Assert.Equal(same, section.Matches(loaded));
        Assert.Equal(same, loaded.Matches(section));
    }

    [Fact]
    public void Missing_steel_type_goes_with_the_family_and_the_parameters_to_create_it()
    {
        var recipe = Assert.Single(SectionInRevit("U 200 x 50 x 3,00").Recipes);

        Assert.Equal("Perfil Tipo U - Simples", recipe.Family);
        Assert.Equal(["B", "D", "t"], recipe.Parameters.Keys.Order(StringComparer.Ordinal));
        Assert.Equal(0.2, recipe.Parameters["D"], 9);
        Assert.Equal(0.006, recipe.Derived["R"], 9);
        Assert.InRange(recipe.Derived["ey"], 0.005, 0.015);
        Assert.Empty(SectionInRevit("W 310 x 38,7").Recipes);
    }

    [Fact]
    public void Concrete_type_is_created_in_a_family_of_the_same_shape()
    {
        static RevitSection Type(RevitShape shape, double w, double h, params string[] names) =>
            new("tipo", "família", shape, w, h) { Parameters = names.ToDictionary(n => n, n => n == "h" ? h : w) };
        var beam = new RevitSection("Ret 30x45", "", RevitShape.Rectangle, 0.30, 0.45);
        var square = new RevitSection("Ret 40x40", "", RevitShape.Rectangle, 0.40, 0.40);
        var onlyB = Type(RevitShape.Rectangle, 0.25, 0.25, "b");

        Assert.Equal(0.45, beam.RecipeFor(Type(RevitShape.Rectangle, 0.25, 0.5, "b", "h"), true)!.Parameters["h"]);
        Assert.Null(beam.RecipeFor(onlyB, true));
        Assert.Equal(0.40, Assert.Single(square.RecipeFor(onlyB, true)!.Parameters).Value);
        Assert.Null(beam.RecipeFor(Type(RevitShape.Round, 0.3, 0.3, "b"), true));
        Assert.Null(square.RecipeFor(onlyB, false));
    }

    [Fact]
    public void Section_typed_in_reacao_goes_with_its_shape()
    {
        // Pilar de exemplo no Revit do João: "Retângulo 0,3 x 0,3" não achava o tipo "300 x 300mm".
        Assert.True(SectionInRevit(new RectangleSection(0.30, 0.30).ToCoreSection()).Matches(new RevitSection("300 x 300mm", "Concreto-Quadrado-Coluna", RevitShape.Rectangle, 0.30, 0.30)));
        Assert.Equal(RevitShape.Rectangle, SectionInRevit(new RectangleSection(0.30, 0.45).ToCoreSection()).Shape);
        Assert.Equal(RevitShape.Round, SectionInRevit(new CircleSection(0.40).ToCoreSection()).Shape);
        Assert.Equal(RevitShape.Other, SectionInRevit(new CircularTubeSection(0.40, 0.01).ToCoreSection()).Shape);
    }

    [Fact]
    public void Rolled_shape_and_round_bar_take_what_the_add_in_needs_to_make_the_type()
    {
        var w = SectionInRevit("W 200 x 26,6");
        Assert.Equal((0.207, 0.133, 0.0084, 0.0058), (Math.Round(w.Height, 6), Math.Round(w.Width, 6), Math.Round(w.FlangeThickness, 6), Math.Round(w.WebThickness, 6)));
        var rod = SectionInRevit("Redondo 12,70");
        Assert.Equal((RevitShape.Round, 0.0127), (rod.Shape, Math.Round(rod.Height, 6)));
    }

    private static RevitSection SectionInRevit(string profile) => SectionInRevit(ProfileCatalogs.FindAll(profile).First().ToCoreSection());

    private static RevitSection SectionInRevit(Section section)
    {
        var model = new StructuralModel();
        model.AddMember(new Member(1, model.AddNode(1, 0, 0, 0), model.AddNode(2, 5, 0, 0), section, SteelGrades.A572Grade50.ToCoreMaterial()));
        return RevitPackage.FromJson(RevitExchange.Export(model).Package.ToJson()).Sections[0];
    }

    [Fact]
    public void Impossible_inertia_is_replaced_by_the_geometry_or_skipped()
    {
        // W36x232 do modelo de exemplo do Revit 2026: área e cotas certas, inércia de outro perfil.
        var wrong = new RevitSection("W36x232", Width: 0.307, Height: 0.942, Area: 0.0439, StrongInertia: 8.491e-5, WeakInertia: 7.2e-6, Torsion: 1.2e-7);
        var bars = Frame() with { Bars = [Beam(1, new(0, 0, 0), new(5, 0, 0), "W36x232")] };

        var (skipped, warnings) = RevitExchange.Import(bars with { Sections = [wrong] });
        Assert.Empty(skipped.Members);
        Assert.Contains(warnings, w => w.Contains("W36x232") && w.Contains("inércia"));

        // I de mesas retangulares: I = [b h³ − (b − tw)(h − 2tf)³] / 12.
        var (model, _) = RevitExchange.Import(bars with { Sections = [wrong with { FlangeThickness = 0.04, WebThickness = 0.022 }] });
        var expected = (0.307 * Math.Pow(0.942, 3) - (0.307 - 0.022) * Math.Pow(0.942 - 0.08, 3)) / 12;
        Assert.Equal(1, model.GetMember(1).Section.InertiaY / expected, 6);
        Assert.Equal("W36x232", model.GetMember(1).Section.Name);
    }

    [Fact]
    public void Unknown_section_and_material_are_reported()
    {
        var package = new RevitPackage
        {
            Materials = [Steel],
            Bars = [Beam(1, new(0, 0, 0), new(5, 0, 0), "Perfil X"), Beam(2, new(0, 1, 0), new(5, 1, 0), material: "Gesso"), Beam(3, new(0, 2, 0), new(5, 2, 0))],
        };
        var (model, warnings) = RevitExchange.Import(package);

        Assert.Equal([3], model.Members.Select(m => m.Id));
        Assert.Contains(warnings, w => w.Contains("Perfil X"));
        Assert.Contains(warnings, w => w.Contains("Gesso"));
        Assert.Contains(warnings, w => w.Contains("apoios"));
    }

    [Fact]
    public void Torsion_released_at_both_ends_is_held_at_the_start()
    {
        bool[] pinned = [false, false, false, true, true, true];
        var bar = Beam(1, new(0, 0, 0), new(5, 0, 0)) with { ReleasesAtStart = pinned, ReleasesAtEnd = pinned };
        var m = RevitExchange.Import(new RevitPackage { Materials = [Steel], Bars = [bar] }).Model.GetMember(1);

        Assert.Equal(EndConnection.Pinned, m.ConnectionAtStart);
        Assert.Equal(0, m.ConnectionAtEnd.Mx);
    }

    [Theory]
    [InlineData("nada")]
    [InlineData("null")]
    [InlineData("""{"version": 99}""")]
    [InlineData("""{"bars": [{"id": 1}]}""")]
    [InlineData("""{"bars": null}""")]
    public void Bad_package_is_refused(string json) => Assert.Throws<InvalidDataException>(() => RevitPackage.FromJson(json));

    [Fact]
    public void Rebars_go_through_the_file_and_incomplete_ones_are_refused()
    {
        var stirrup = new RevitRebar(10, "N2", Stirrup: true, 0.005, "CA-60", [new(0, 0, 0), new(0.2, 0, 0), new(0.2, 0.4, 0), new(0, 0.4, 0)], Z,
            Count: 20, Spacing: 0.15, HookAngle: 3 * Math.PI / 4);
        var bar = new RevitRebar(10, "N1", Stirrup: false, 0.0125, "CA-50", [new(0, 0, 0), new(0, 0, 3)], Z);
        var read = RevitPackage.FromJson((Frame() with { Rebars = [bar, stirrup] }).ToJson());
        Assert.Equal(["N1", "N2"], read.Rebars.Select(r => r.Mark));
        Assert.Equal((20, 0.15, 4), (read.Rebars[1].Count, read.Rebars[1].Spacing, read.Rebars[1].Points.Count));

        // Grampo: estribo aberto de dois pontos, com gancho nas pontas.
        var tie = stirrup with { Points = [new(0, 0, 0), new(0.2, 0, 0)] };
        Assert.Equal(2, RevitPackage.FromJson((Frame() with { Rebars = [tie] }).ToJson()).Rebars[0].Points.Count);

        foreach (var bad in new[] { bar with { Diameter = 0 }, bar with { Points = [new(0, 0, 0)] }, stirrup with { Spacing = 0 }, stirrup with { Points = [new(0, 0, 0)] } })
            Assert.Throws<InvalidDataException>(() => RevitPackage.FromJson((Frame() with { Rebars = [bad] }).ToJson()));
    }

    [Fact]
    public void Gone_rebar_without_the_same_mark_has_no_heir_and_the_others_keep_theirs()
    {
        RevitRebar Bar(string mark, double y) => new(10, mark, Stirrup: false, 0.0125, "CA-50", [new(0, y, 0), new(3, y, 0)], Z);
        var created = new[] { Bar("N1", 0), Bar("N1", 0.2), Bar("N2", 0.1) };

        var heirs = RevitRebarHeirs.Match([
            new("N3", new(0, 0.1, 0), null), // a marca saiu do pacote
            new("N1", new(0, 0.19, 0), null), // a mais perto das duas
            new("N9", new(0, 0, 0), created[2]), // refeita com outra marca: vale a barra do pacote
            new("N1", new(0, 0, 0), Bar("N1", 0))], created); // a do pacote não foi criada

        Assert.Equal([null, 1, 2, null], heirs);
        Assert.Equal([null], RevitRebarHeirs.Match([new("N1", new(0, 0, 0), null)], []));
    }

    [Fact]
    public void Sheet_area_keeps_clear_of_the_title_block()
    {
        static RevitSheetArea.Edge[] Box(double x0, double y0, double x1, double y1) => [new(x0, y0, x1, y0), new(x1, y0, x1, y1), new(x1, y1, x0, y1), new(x0, y1, x0, y0)];
        var a1 = new RevitSheetArea(0, 0, 841, 594);
        var frame = Box(25, 10, 831, 584);

        // Coluna de quadros à direita, carimbo no canto de baixo e folha fora da origem.
        Assert.Equal(new(25, 10, 639, 574), RevitSheetArea.Free(a1, [.. Box(0, 0, 841, 594), .. frame, .. Box(664, 10, 831, 584), .. Box(664, 10, 831, 90)]));
        Assert.Equal(new(25, 90, 806, 494), RevitSheetArea.Free(a1, [.. frame, .. Box(646, 10, 831, 90)]));
        Assert.Equal(new(-75, 60, 806, 574), RevitSheetArea.Free(new(-100, 50, 841, 594), [.. Box(-75, 60, 731, 634)]));

        // Medidas do carimbo A1 do projeto: o contorno que o Revit dá passa 39,9 mm do papel à esquerda.
        var free = RevitSheetArea.Free(new(0, 0, 880.9, 594), [.. Box(39.9, 0, 880.9, 594), .. Box(64.9, 10, 871, 584), .. Box(697.4, 12, 869.4, 582)]);
        Assert.Equal((64.9, 10, 632.5, 574), (free.X, free.Y, Math.Round(free.Width, 6), free.Height));

        // Sem carimbo ou com linhas pela folha toda: margens da ABNT.
        var margins = new RevitSheetArea(25, 10, 806, 574);
        Assert.Equal(margins, RevitSheetArea.Free(a1, []));
        Assert.Equal(margins, RevitSheetArea.Free(a1, Enumerable.Range(1, 8).Select(i => new RevitSheetArea.Edge(0, 66 * i, 841, 66 * i)).ToList()));
    }

    [Fact]
    public void Name_of_the_piece_or_of_the_group_becomes_the_mark()
    {
        var steel = new RevitMaterial("C25", RevitMaterialKind.Concrete, 24e6, 10e6, 25);
        var section = new RevitSection("Ret 20x50", "", RevitShape.Rectangle, 0.2, 0.5);
        var model = RevitExchange.Import(new RevitPackage
        {
            Materials = [steel],
            Sections = [section],
            Bars =
            [
                new(1, RevitBarKind.Column, new(0, 0, 0), new(0, 0, 3), new(1, 0, 0), section.Name, steel.Name),
                new(2, RevitBarKind.Column, new(0, 0, 3), new(0, 0, 6), new(1, 0, 0), section.Name, steel.Name),
                new(3, RevitBarKind.Beam, new(0, 0, 3), new(5, 0, 3), new(0, 0, 1), section.Name, steel.Name),
                new(4, RevitBarKind.Beam, new(5, 0, 3), new(9, 0, 3), new(0, 0, 1), section.Name, steel.Name),
                new(5, RevitBarKind.Beam, new(0, 0, 6), new(5, 0, 6), new(0, 0, 1), section.Name, steel.Name),
            ],
        }).Model;
        model.SetMemberGroup(new MemberGroup("P7", [1, 2]));
        model.SetPiece(new MemberPiece("V101", [3, 4]));
        model.SetMemberGroup(new MemberGroup("Vigas da cobertura", [5]));

        var bars = RevitPackage.FromJson(RevitExchange.Export(model).Package.ToJson()).Bars;
        Assert.Equal([(1, "P7"), (2, "P7"), (3, "V101"), (5, "")], bars.Select(b => (b.Id, b.Mark)));
    }
}
