using Reacao.Core.Model;
using Reacao.Editor.Assistant;
using Reacao.Editor.Document;
using Reacao.Editor.Editing;
using Reacao.Interop.Ifc;
using Xunit;

namespace Reacao.Editor.Tests;

/// <summary>
/// Peso das paredes do IFC nas vigas e nas lajes: piso de 6 × 4 m na cota 3, vigas 15 × 40 no contorno (a de baixo em dois
/// trechos de 3 m) e laje. Pesos da NBR 6120:2019, Tabela 2: bloco cerâmico de furo horizontal de 9 cm com 2 cm por face,
/// 1,6 kN/m²; de 11,5 cm, 1,7 kN/m². Contas à mão.
/// </summary>
public sealed class IfcWallLoadsTests
{
    private static readonly WallMaterial Ceramic = IfcWallLoads.Materials.Single(m => m.Id == "Bloco cerâmico vazado (furo horizontal)");

    private static ModelDocument Floor(bool above = false)
    {
        AddMemberOp B(double x1, double y1, double x2, double y2, double z) => new(x1, y1, z, x2, y2, z, "Ret 15x40", "C25", Funcao: "viga", Insercao: "topo");
        var ops = new List<ProposalOperation>
        {
            B(0, 0, 3, 0, 3), B(3, 0, 6, 0, 3), B(0, 4, 6, 4, 3), B(0, 0, 0, 4, 3), B(6, 4, 6, 0, 3),
            new PlateOp([[0, 0, 3], [6, 0, 3], [6, 4, 3], [0, 4, 3]], 0.12, "C25", Alinhamento: "topo"),
        };
        if (above)
            ops.Add(B(0, 0, 6, 0, 6));
        return Apply(ModelDocument.Empty(), ops);
    }

    private static ModelDocument Apply(ModelDocument d, IReadOnlyList<ProposalOperation> ops) => ops.Aggregate(d, (x, o) =>
    {
        o.Describe(x);
        return o.ToEdit(x).Apply(x);
    });

    private static IfcPlanWall Wall(double x1, double y1, double x2, double y2, double t = 0.13, double h = 2.8) =>
        new("Pav 1", null, x1, y1, x2, y2, t) { Height = h, Base = 3 };

    private static IfcPlan Plan(params IfcPlanWall[] walls) => new([new IfcPlanStorey("Pav 1", 3)], [], []) { Walls = walls };

    private static IfcWallLoadChoice Choice(bool openings = false) => new(_ => Ceramic, 2, openings);

    private static double Total(ModelDocument d) => d.LoadCases.Single(c => c.Name == "Paredes").Loads.Sum(l => l switch
    {
        MemberUniformLoad u => u.Value * u.Member.Length,
        MemberDistributedLoad p => p.StartValue * (p.EndPosition!.Value - p.StartPosition),
        PlateLineLoad s => s.Value * s.Length,
        _ => throw new InvalidOperationException(),
    });

    [Fact]
    public void Weight_comes_from_the_table_row_of_the_block_inside_the_plaster()
    {
        Assert.Equal(1.6, Ceramic.Weight(0.13, 2).Weight, 9); // 13 − 4 = 9 cm
        Assert.Equal(1.7, Ceramic.Weight(0.15, 2).Weight, 9); // 11 cm: a linha de 11,5
        // 25 − 4 = 21 cm, a 2 cm da linha de 19: 1,4 × 21/19 + (2,3 − 1,4) de revestimento
        Assert.Equal(1.4 * 21 / 19 + 0.9, Ceramic.Weight(0.25, 2).Weight, 9);
        Assert.Equal(25 * 0.2, IfcWallLoads.Materials.Single(m => m.Id == "Concreto armado").Weight(0.2, 2).Weight, 9);
        Assert.Equal(0.5, IfcWallLoads.Materials.Single(m => m.Id == "Drywall").Weight(0.1, 2).Weight, 9);
    }

    [Fact]
    public void Wall_goes_to_the_beams_under_it_and_the_rest_to_the_slab()
    {
        var d = Floor();
        // parede sobre as duas vigas de baixo (1 a 5 m) e parede no meio da laje, de viga a viga (x = 2)
        var (ops, storeys, warnings) = IfcWallLoads.Build(d, Plan(Wall(1, 0, 5, 0), Wall(2, 0, 2, 4)), Choice());
        Assert.Empty(warnings);
        Assert.Equal("Pav 1", Assert.Single(storeys));
        var op = Assert.Single(ops);
        Assert.Equal(3, op.Cota, 9);
        var q = 1.6 * 2.8; // 4,48 kN/m
        Assert.Equal([(1.0, 3.0), (0.0, 2.0)], op.Vigas.Select(v => (v.De, v.Ate)));
        Assert.All(op.Vigas, v => Assert.Equal(q, v.Peso, 9));
        var slab = Assert.Single(op.Lajes);
        Assert.Equal((2.0, 0.0, 2.0, 4.0), (slab.X1, slab.Y1, slab.X2, slab.Y2));

        d = Apply(d, ops);
        Assert.Equal(LoadNature.Permanent, d.LoadCases.Single(c => c.Name == "Paredes").Nature);
        Assert.Equal(-q * 8, Total(d), 9);
        // a carga em linha chega ao cálculo inteira
        var built = Reacao.Core.Preprocessing.AnalysisModel.Build(ModelBridge.ToModel(d));
        Assert.Empty(built.LostLoads);
        Assert.Equal(-q * 4, built.Model.LoadCases.Single(c => c.Name == "Paredes").ShellPointLoads.Sum(l => l.Force.Z), 6);
    }

    /// <summary>
    /// A parede do IFC leva o item da tabela (ADR 0297), para a conferência das cargas não a mostrar como digitada: o fator é a
    /// altura efetiva (4,48 / 1,6 = 2,8 m). Bloco fora da tabela (25 cm, na proporção) e concreto ficam sem item.
    /// </summary>
    [Fact]
    public void Wall_carries_the_table_item_for_the_load_audit()
    {
        var d = Apply(Floor(), IfcWallLoads.Build(Floor(), Plan(Wall(1, 0, 5, 0), Wall(2, 0, 2, 4)), Choice()).Operations);
        var loads = d.LoadCases.Single(c => c.Name == "Paredes").Loads;
        var sources = loads.Select(l => l switch
        {
            MemberUniformLoad u => u.Source,
            MemberDistributedLoad p => p.Source,
            PlateLineLoad s => s.Source,
            _ => null,
        }).ToList();
        Assert.All(sources, x =>
        {
            Assert.NotNull(x);
            Assert.StartsWith("nbr6120:componente:", x!.Item);
            Assert.Equal(1.6, x.Weight, 9);
            Assert.Equal(2.8, x.Factor, 9);
        });
        Assert.DoesNotContain(LoadAudit.Of(d, [.. d.LoadCases.Select(c => c.Key)], false), r => r.Untagged || r.Changed);
        Assert.Null(Ceramic.Item(0.25, 2));
        Assert.Null(IfcWallLoads.Materials.Single(m => m.Id == "Concreto armado").Item(0.2, 2));
        Assert.NotNull(IfcWallLoads.Materials.Single(m => m.Id == "Drywall").Item(0.1, 2));
    }

    /// <summary>Pilar de 20 × 20 que a arquitetura desenhou como parede não vira carga, e o aviso diz.</summary>
    [Fact]
    public void Pillar_drawn_as_a_wall_carries_no_load()
    {
        var (ops, _, warnings) = IfcWallLoads.Build(Floor(), Plan(Wall(1, 0, 1.2, 0, 0.2)), Choice());
        Assert.Empty(ops);
        Assert.Contains("1 parede(s) tão curta(s)", Assert.Single(warnings));
        Assert.Single(IfcWallLoads.Build(Floor(), Plan(Wall(1, 0, 1.4, 0, 0.2)), Choice()).Operations);
    }

    [Fact]
    public void Proposing_again_replaces_the_level_and_says_nothing_when_nothing_changed()
    {
        var d = Apply(Floor(), IfcWallLoads.Build(Floor(), Plan(Wall(0, 0, 6, 0)), Choice()).Operations);
        Assert.Empty(IfcWallLoads.Build(d, Plan(Wall(0, 0, 6, 0)), Choice()).Operations);
        // a parede mudou de lado na arquitetura: a carga da antiga sai
        var moved = Apply(d, IfcWallLoads.Build(d, Plan(Wall(0, 4, 6, 4)), Choice()).Operations);
        Assert.Equal(-1.6 * 2.8 * 6, Total(moved), 9);
        Assert.Equal(d.Members.Values.Single(m => m.Start.Y == 4 && m.End.Y == 4).Id,
            Assert.IsType<MemberUniformLoad>(Assert.Single(moved.LoadCases.Single(c => c.Name == "Paredes").Loads)).Member.Id);
        // e o pavimento que ficou sem parede perde as cargas
        var gone = IfcWallLoads.Build(d, Plan(), Choice()).Operations;
        Assert.Empty(Apply(d, gone).LoadCases.Single(c => c.Name == "Paredes").Loads);
    }

    [Fact]
    public void Height_stops_under_the_beam_above_and_openings_are_deducted_only_when_asked()
    {
        // piso a piso no IFC (3 m), viga de 40 com o topo na cota 6 por cima: 2,6 m de parede
        var wall = Wall(0, 0, 6, 0, h: 3) with { Openings = [new IfcPlanOpening(1, 2.5, 2.1, 0.9)] };
        var full = IfcWallLoads.Build(Floor(above: true), Plan(wall), Choice()).Operations.Single();
        Assert.All(full.Vigas, v => Assert.Equal(1.6 * 2.6, v.Peso, 9));
        var net = IfcWallLoads.Build(Floor(above: true), Plan(wall), Choice(openings: true)).Operations.Single();
        // janela de 1,5 × 1,2 m em 6 × 2,6 m
        Assert.All(net.Vigas, v => Assert.Equal(Math.Round(1.6 * (2.6 - 1.5 * 1.2 / 6), 2), v.Peso, 9));
    }

    [Fact]
    public void Wall_ends_past_the_beam_keep_the_whole_weight_and_a_wall_over_nothing_is_reported()
    {
        // eixo da parede 7 cm além das pontas da viga
        var d = Floor();
        var (ops, _, warnings) = IfcWallLoads.Build(d, Plan(Wall(-0.07, 4, 6.07, 4)), Choice());
        Assert.Empty(warnings);
        Assert.Equal(-1.6 * 2.8 * 6.14, Total(Apply(d, ops)), 1);

        var (none, _, outside) = IfcWallLoads.Build(d, Plan(Wall(8, 0, 8, 4)), Choice());
        Assert.Empty(none);
        Assert.Contains("4,0 m de parede sem viga nem laje", Assert.Single(outside));
    }

    /// <summary>Laje sem viga: a parede da borda tem o eixo fora do contorno (meia espessura) e entra pela face de dentro.</summary>
    [Fact]
    public void Wall_on_the_edge_of_a_flat_slab_goes_to_the_slab()
    {
        var d = Apply(ModelDocument.Empty(), [new PlateOp([[0, 0, 3], [6, 0, 3], [6, 4, 3], [0, 4, 3]], 0.16, "C25", Alinhamento: "topo")]);
        var (ops, _, warnings) = IfcWallLoads.Build(d, Plan(Wall(0, -0.03, 6, -0.03)), Choice());
        Assert.Empty(warnings);
        Assert.Equal(-1.6 * 2.8 * 6, Total(Apply(d, ops)), 1);
        Assert.True(Assert.Single(ops.Single().Lajes).Y1 >= 0);
    }

    /// <summary>Máscara movida: a parede cai no modelo onde o desenho está, e a do pavimento leva o piso dele à cota dela.</summary>
    [Fact]
    public void Moved_underlay_moves_the_wall()
    {
        var plan = new IfcPlan([new("Térreo", 0), new("Pav 1", 2.9)], [new(0, 0, 1, 0, "Térreo · IfcWall", 0), new(0, 0, 1, 0, "Pav 1 · IfcWall", 0)], [])
        {
            Walls = [Wall(-10, 20, -4, 20) with { Base = 2.9 }],
        };
        var (storeys, place) = IfcWallLoads.Masks(plan, [new ModelUnderlay("a.ifc", 1, [-10, 20], [0, 0, 3], true, ["Térreo · IfcWall"])]);
        Assert.Equal("Pav 1", Assert.Single(storeys));
        var op = Assert.Single(IfcWallLoads.Build(Floor(), plan, Choice(), storeys, place).Operations);
        Assert.Equal(2, op.Vigas.Count);
        Assert.Empty(op.Lajes);
    }

    [Fact]
    public void Slab_line_load_follows_the_slab_when_moved_copied_and_deleted()
    {
        var d = Floor();
        d = Apply(d, IfcWallLoads.Build(d, Plan(Wall(2, 1, 2, 3)), Choice()).Operations);
        PlateLineLoad[] Lines(ModelDocument x) => [.. x.LoadCases.SelectMany(c => c.Loads).OfType<PlateLineLoad>()];
        var plate = d.Plates.Keys.Single();
        var all = SelectionSet.Empty with { Members = [.. d.Members.Keys], Plates = [plate] };
        var moved = DrawEdits.Move(all, new(1, 0, 0)).Apply(d);
        Assert.Equal(3, Assert.Single(Lines(moved)).Start.X, 9);
        // só as vigas selecionadas: a laje acompanha os nós, e a carga dela também
        var followed = DrawEdits.Move(all with { Plates = [] }, new(1, 0, 0)).Apply(d);
        Assert.Equal(3, Assert.Single(Lines(followed)).Start.X, 9);
        var copied = DrawEdits.Copy(all, new(0, 0, 3)).Apply(d);
        Assert.Equal([3.0, 6.0], Lines(copied).Select(l => l.Start.Z).Order());
        Assert.Equal(2, Lines(copied).Select(l => l.Plate).Distinct().Count());
        Assert.Empty(Lines(PlateEdits.DeletePlates([plate]).Apply(d)));
    }
}
