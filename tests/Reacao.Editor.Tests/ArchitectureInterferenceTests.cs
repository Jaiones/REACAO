using Reacao.Editor.Assistant;
using Reacao.Editor.Document;
using Reacao.Editor.Scene;
using Reacao.Editor.Underlays;
using Reacao.Interop.Ifc;
using Xunit;

namespace Reacao.Editor.Tests;

/// <summary>Pilares e vigas contra paredes, portas e janelas do IFC. Parede de 15 cm em y = 0, de x = 0 a 6, com 2,8 m de altura; medidas à mão.</summary>
public sealed class ArchitectureInterferenceTests
{
    private static IfcPlanWall Wall(double x1, double y1, double x2, double y2, params IfcPlanOpening[] openings) =>
        new("Térreo", $"{x1}-{y1}-{x2}-{y2}", x1, y1, x2, y2, 0.15) { Height = 2.8, Base = 0, Openings = openings };

    private static IfcPlan Plan(params IfcPlanWall[] walls) => new([new IfcPlanStorey("Térreo", 0)], [], []) { Walls = walls };

    private static ModelDocument Model(params ProposalOperation[] ops) => ops.Aggregate(ModelDocument.Empty(), (d, o) => o.ToEdit(d).Apply(d));

    private static AddMemberOp Beam(double x1, double y1, double x2, double y2, double z, string section = "Ret 15x50") =>
        new(x1, y1, z, x2, y2, z, section, "C25", Funcao: "viga", Insercao: "topo");

    private static AddMemberOp Column(double x, double y, string section) => new(x, y, 0, x, y, 2.8, section, "C25", Funcao: "pilar");

    private static IReadOnlyList<Interference> Find(ModelDocument d, IfcPlan plan, double headroom = 0) => ArchitectureInterference.Find(d, plan, headroom: headroom).Items;

    [Fact]
    public void Beam_that_drops_into_a_door_is_measured()
    {
        var plan = Plan(Wall(0, 0, 6, 0, new IfcPlanOpening(1, 1.9, 2.4)));
        // topo em 2,8 e 50 cm de altura: face de baixo em 2,30, 10 cm dentro da porta de 2,40
        var hit = Assert.Single(Find(Model(Beam(0, 0, 6, 0, 2.8)), plan));
        Assert.Equal((InterferenceKind.BeamInOpening, "Térreo"), (hit.Kind, hit.Storey));
        Assert.Equal(0.10, hit.Size, 6);
        Assert.Equal((0.9, 2.4), (Math.Round(hit.Opening!.Value.Width, 9), hit.Opening.Value.Height));
        Assert.Equal((1.45, 0.0), (Math.Round(hit.At.X, 6), Math.Round(hit.At.Y, 6)));

        Assert.Empty(Find(Model(Beam(0, 0, 6, 0, 2.8, "Ret 15x40")), plan)); // 2,40: rente
        Assert.Empty(Find(Model(Beam(2, 0, 6, 0, 2.8)), plan)); // começa depois da porta
        Assert.Empty(Find(Model(Beam(0, 0, 6, 0, 0)), plan)); // a do piso, embaixo da soleira
    }

    [Fact]
    public void Column_in_a_window_takes_part_of_its_width()
    {
        // janela de x = 2 a 3,5; pilar de 15 × 40 (40 ao longo da parede) em x = 1,95 ocupa de 1,75 a 2,15
        var plan = Plan(Wall(0, 0, 6, 0, new IfcPlanOpening(2, 3.5, 2.1, 1.0)));
        var d = Model(Column(1.95, 0, "Ret 15x40"));
        var id = d.Members.Keys.Single();
        var box = SceneModel.Build(d).Members.Single();
        var alongX = Math.Abs(box.LocalZ.X) > 0.5; // 40 cm no z local
        if (!alongX)
            d = Model(Column(1.95, 0, "Ret 40x15"));
        var hit = Assert.Single(Find(d, plan));
        Assert.Equal((InterferenceKind.ColumnInOpening, id), (hit.Kind, hit.Member));
        Assert.Equal(0.15, hit.Size, 6);
    }

    [Fact]
    public void Columns_out_of_the_walls_and_standing_proud_are_told_apart()
    {
        var plan = Plan(Wall(0, 0, 6, 0), Wall(0, 0, 0, 4));
        Assert.Equal(InterferenceKind.ColumnOutsideWalls, Assert.Single(Find(Model(Column(3, 2, "Ret 20x20")), plan)).Kind);
        // 20 cm em parede de 15, no eixo: 2,5 cm de cada lado
        var proud = Assert.Single(Find(Model(Column(3, 0, "Ret 20x20")), plan));
        Assert.Equal(InterferenceKind.ColumnProud, proud.Kind);
        Assert.Equal(0.025, proud.Size, 6);
        Assert.Empty(ArchitectureInterference.Find(Model(Column(3, 0, "Ret 20x20")), plan, tolerance: 0.03).Items);
        // dentro da parede, e no canto em L onde uma parede esconde o que passa da outra
        Assert.Empty(Find(Model(Column(3, 0, "Ret 15x15")), plan));
        Assert.Empty(Find(Model(Column(0, 0, "Ret 15x15")), plan));
    }

    [Fact]
    public void Low_beam_across_a_room_and_beam_wider_than_the_wall()
    {
        var plan = Plan(Wall(0, 0, 6, 0), Wall(0, 4, 6, 4));
        // atravessa a sala entre as duas paredes: 2,8 − 0,6 = 2,20 m livres
        var low = Assert.Single(Find(Model(Beam(3, 0, 3, 4, 2.8, "Ret 15x60")), plan, 2.3));
        Assert.Equal(InterferenceKind.LowBeam, low.Kind);
        Assert.Equal(2.2, low.Size, 6);
        Assert.Empty(Find(Model(Beam(3, 0, 3, 4, 2.8, "Ret 15x50")), plan, 2.3)); // 2,30: no limite
        // 25 cm sobre parede de 15: 5 cm de cada lado, sem reclamar da altura (a parede está embaixo)
        var proud = Assert.Single(Find(Model(Beam(0, 0, 6, 0, 2.8, "Ret 25x60")), plan, 2.3));
        Assert.Equal(InterferenceKind.BeamProud, proud.Kind);
        Assert.Equal(0.05, proud.Size, 6);
    }

    /// <summary>Máscara movida: a conferência acontece onde o desenho está; e o pavimento de cima não acusa a peça de baixo.</summary>
    [Fact]
    public void Moved_underlay_and_other_storeys()
    {
        var plan = Plan(Wall(10, 5, 16, 5, new IfcPlanOpening(1, 1.9, 2.4)));
        var d = Model(Beam(0, 0, 6, 0, 2.8));
        Assert.Empty(Find(d, plan));
        Assert.Equal(0.10, Assert.Single(ArchitectureInterference.Find(d, plan, ["Térreo"], (_, p) => new(p.X - 10, p.Y - 5, p.Z), headroom: 0).Items).Size, 6);
        Assert.Empty(ArchitectureInterference.Find(d, plan, ["Térreo"], (_, p) => new(p.X - 10, p.Y - 5, p.Z + 3), headroom: 0).Items);
        Assert.Empty(ArchitectureInterference.Find(d, plan, [], null).Items);
    }

    /// <summary>Um andar repartido no IFC em piso, osso e forro: a peça sai uma vez só e a altura livre conta do piso.</summary>
    [Fact]
    public void Storeys_of_the_same_floor_count_as_one()
    {
        static IfcPlanWall On(string storey, double b, double h, double y) => new(storey, $"{storey}-{y}", 0, y, 6, y, 0.15) { Height = h, Base = b };
        var plan = new IfcPlan([new("Osso", 0), new("Acabado", 0.05), new("Forro", 2.55), new("Superior", 3.05)], [], [])
        {
            Walls = [On("Osso", 0, 0.6, 9), On("Acabado", 0, 2.8, 0), On("Acabado", 0, 2.8, 4), On("Forro", 2.55, 0.3, 9), On("Superior", 3.05, 2.8, 0), On("Superior", 3.05, 2.8, 4)],
        };
        Assert.Empty(Find(Model(Column(3, 0, "Ret 15x15")), plan));
        var outside = Assert.Single(Find(Model(Column(3, 2, "Ret 20x20")), plan));
        Assert.Equal((InterferenceKind.ColumnOutsideWalls, "Acabado"), (outside.Kind, outside.Storey));
        Assert.Empty(Find(Model(Beam(3, 0, 3, 4, 3, "Ret 15x60")), plan, 2.3)); // 3,00 − 0,60 − 0,05 = 2,35
        var low = Assert.Single(Find(Model(Beam(3, 0, 3, 4, 3, "Ret 15x70")), plan, 2.3));
        Assert.Equal((InterferenceKind.LowBeam, "Acabado"), (low.Kind, low.Storey));
        Assert.Equal(2.25, low.Size, 6);
    }

    /// <summary>Rasgo sem esquadria e porta que invade o pilar desenhado como parede não são vão; o pilar segue escondido pela parede.</summary>
    [Fact]
    public void Cutouts_and_pillars_drawn_as_walls_have_no_opening()
    {
        var beam = Model(Beam(0, 0, 6, 0, 2.8));
        Assert.Empty(Find(beam, Plan(Wall(0, 0, 6, 0, new IfcPlanOpening(0, 0.4, 2.7, 2.4) { Cutout = true }))));
        Assert.Single(Find(beam, Plan(Wall(0, 0, 6, 0, new IfcPlanOpening(0, 0.4, 2.7, 2.4)))));
        var stub = new IfcPlanWall("Térreo", "p", 2.9, 0, 3.1, 0, 0.2) { Height = 2.8, Openings = [new IfcPlanOpening(0.05, 0.2, 2.4)] };
        Assert.Empty(Find(Model(Column(3, 0, "Ret 20x20")), Plan(stub)));
    }

    [Fact]
    public void Inclined_members_are_reported_as_left_out()
    {
        var d = Model(new AddMemberOp(0, 0, 0, 4, 0, 2, "Ret 15x40", "C25"));
        Assert.Contains("1 barra(s) inclinada(s)", Assert.Single(ArchitectureInterference.Find(d, Plan(Wall(0, 0, 6, 0))).Warnings));
    }
}
