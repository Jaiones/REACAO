using Reacao.Codes.Design;
using Reacao.Codes.Memorial;
using Reacao.Core.IO;
using Reacao.Core.Model;
using Reacao.Editor.Document;
using Reacao.Editor.Editing;
using Reacao.Editor.Reports;
using Reacao.Editor.Results;
using Xunit;

namespace Reacao.Editor.Tests;

/// <summary>Sapata corrida no modelo: cargas tiradas da base da parede, edição, arquivo e memorial.</summary>
public class StripFootingChecksTests
{
    private static StripFooting Under(int? wall) => new(1, 0.25, 6, 2.2, 0.4, 0.05, 25_000, 200) { Wall = wall };

    [Fact]
    public void Loads_of_a_model_wall_are_its_weight_and_the_water_push()
    {
        // Cortina em balanço de 3 × 6 m com água: N = 25·0,25·3·6 = 112,5 kN, H = 10·3²/2·6 = 270 kN e M = 10·3³/6·6 = 270 kN·m.
        var (model, set) = WallDesignTests.Wall(0.25);
        var f = Under(1);
        var service = StripFootingChecks.Loads(model, set, f).Where(l => !l.Ultimate).MaxBy(l => Math.Abs(l.Ma))!;
        Assert.Equal(112.5, service.N, 0.1);
        Assert.Equal(270, Math.Abs(service.Ma), 270 * 0.01);
        Assert.Equal(270, Math.Abs(service.Ha), 270 * 0.01);
        Assert.Equal(0, service.Mb, 0.5);
        // O empuxo tomba para o lado em que empurra: a altura da sapata aumenta o momento em vez de aliviar.
        Assert.True(service.Ma * service.Ha > 0);
    }

    [Fact]
    public void Corner_nodes_share_the_reaction_between_the_walls()
    {
        var (model, set) = WallDesignTests.Wall(0.20, width: 2.5, sides: true);
        var state = set.States.First(s => s.Name == StripFootingChecks.Loads(model, set, Under(1))[0].Combination).State!;
        var total = model.Supports.Sum(x => state.Reaction(x.Node.Id).Fz);
        Assert.Equal(total, new[] { 1, 3, 4 }.Sum(w => StripFootingChecks.Loads(model, set, Under(w))[0].N), 1e-6 * total);
    }

    [Fact]
    public void Wall_without_results_never_passes_and_typed_load_needs_none()
    {
        var (model, _) = WallDesignTests.Wall(0.25);
        Assert.NotEqual(CheckStatus.Ok, StripFootingChecks.One(model, null, Under(1)).Status);
        var masonry = Under(null) with { WallThickness = 0.14, Dead = 30, Live = 5 };
        Assert.Equal([210, 294], StripFootingChecks.Loads(model, null, masonry).Select(l => Math.Round(l.N, 6)));
        var sized = StripFootingChecks.Size(model, null, masonry)!;
        Assert.Equal(CheckStatus.Ok, StripFootingChecks.One(model, null, sized).Status);
    }

    [Fact]
    public void Edge_side_of_a_model_wall_follows_its_base_and_survives_the_file()
    {
        // Base de (0,0) a (6,0): a esquerda é +y. A parede na borda esquerda põe a sapata em y < 0, e o peso dela soma momento para +y.
        var (model, set) = WallDesignTests.Wall(0.25);
        var f = Under(1) with { Edge = StripEdge.Left, Tie = new(3, 3, 0.15, 0.4) { Bars = [new(LeverPositions.Top, 0.0125, 2)] } };
        Assert.Equal((2.2 - 0.25) / 2, f.Offset, 1e-9);
        var d = StripFootingEdits.Set(f).Apply(ModelBridge.FromModel(model));
        var back = Assert.Single(ModelFile.FromJson(ModelFile.ToJson(ModelBridge.ToModel(d))).StripFootings);
        Assert.Equal(f.Tie.Bars, back.Tie!.Bars);
        Assert.Equal(f with { Tie = null }, back with { Tie = null });
        Assert.Throws<ArgumentException>(() => StripFootingEdits.Set(f with { Edge = StripEdge.None }));

        // Água de um lado: a borda do lado para onde ela empurra é a pior.
        double Soil(StripEdge edge) => StripFootingChecks.One(model, set, f with { Edge = edge, Tie = null, B = 4 }).Checks.Single(c => c.Id == "SOLO").Utilization;
        var push = StripFootingChecks.Loads(model, set, f).First(l => l.Ma != 0).Ma;
        Assert.True(push > 0 ? Soil(StripEdge.Left) > Soil(StripEdge.Right) : Soil(StripEdge.Right) > Soil(StripEdge.Left));
    }

    [Fact]
    public void Edits_keep_one_strip_per_wall_and_deleting_the_wall_drops_it()
    {
        var (model, set) = WallDesignTests.Wall(0.25);
        var d = StripFootingEdits.Set(Under(1)).Apply(ModelBridge.FromModel(model));
        Assert.Throws<ArgumentException>(() => StripFootingEdits.Set(Under(1) with { Id = 2 }).Apply(d));
        Assert.Throws<ArgumentException>(() => StripFootingEdits.Set(Under(9) with { Id = 2 }).Apply(d));
        d = StripFootingEdits.Set(Under(null) with { Id = 2, Dead = 30, Main = new(0.008, 0.15), Distribution = new(0.0063, 0.2) }).Apply(d);

        var back = ModelFile.FromJson(ModelFile.ToJson(ModelBridge.ToModel(d)));
        Assert.Equal(d.StripFootings, back.StripFootings);

        var elements = ProjectMemorial.Build(back, set, ApostilaLevel.Technical).Elements.Select(e => e.Name).ToList();
        Assert.Contains(elements, t => t.StartsWith("Sapata corrida 1", StringComparison.Ordinal));
        Assert.Contains(elements, t => t.StartsWith("Sapata corrida 2", StringComparison.Ordinal));

        d = ModelEdits.DropDangling(ModelEdits.DeleteSelection(SelectionSet.Empty with { Plates = [1] }).Apply(d));
        Assert.Equal(2, Assert.Single(d.StripFootings).Id);
    }
}
