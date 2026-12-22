using Reacao.Catalogs;
using Reacao.Catalogs.Materials;
using Reacao.Catalogs.Profiles;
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

        var plan = RevitPlan.Compare(sent, RevitPackage.FromJson(back.ToJson()), [new("W310X38.7")]);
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
        Assert.Equal(1, RevitPlan.Compare(sent, RevitExchange.Export(model).Package, [section]).Unchanged);
    }

    [Fact]
    public void Revit_steel_name_finds_the_grade_and_comes_back_as_the_same_material()
    {
        var material = new RevitMaterial("Steel ASTM A572 Grade 50", RevitMaterialKind.Steel);
        var sent = new RevitPackage { Materials = [material], Bars = [Beam(1, new(0, 0, 0), new(5, 0, 0), material: material.Name)] };
        var model = RevitExchange.Import(sent).Model;

        Assert.Equal(SteelGrades.A572Grade50.Name, model.GetMember(1).Material.Name);
        Assert.Equal(1, RevitPlan.Compare(sent, RevitExchange.Export(model).Package, []).Unchanged);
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

        var plan = RevitPlan.Compare(current, incoming, [new("W310X38.7")]);
        Assert.Equal(1, plan.Unchanged);
        Assert.Equal([2], plan.Update.Select(b => b.Id));
        Assert.Equal([4], plan.Create.Select(b => b.Id));
        Assert.Equal([3], plan.OnlyInRevit);
        Assert.Equal(["W 999 x 1"], plan.MissingSections);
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

        foreach (var bad in new[] { bar with { Diameter = 0 }, bar with { Points = [new(0, 0, 0)] }, stirrup with { Spacing = 0 }, stirrup with { Points = [new(0, 0, 0), new(1, 0, 0)] } })
            Assert.Throws<InvalidDataException>(() => RevitPackage.FromJson((Frame() with { Rebars = [bad] }).ToJson()));
    }
}
