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

    [Fact]
    public void Inner_foundation_is_checked_with_the_pull_of_the_ties()
    {
        // Equilíbrio de momentos no centro da sapata de divisa: N·e/(ℓ − e), com e = (1,2 − 0,2)/2 = 0,5 e ℓ = 3: ΔN = N/5.
        // Interna com G = 30 e Q = 5 kN/m: no alívio fica só G, e Q carrega a divisa.
        var (model, _) = WallDesignTests.Wall(0.25);
        var edge = new StripFooting(1, 0.2, 6, 1.2, 0.6, 0.05, 25_000, 200) { Dead = 40, Live = 10, Edge = StripEdge.Left, Tie = new(3, 3, 0.15, 0.4) { InnerStrip = 2 } };
        var inner = Under(null) with { Id = 2, B = 0.8, WallThickness = 0.14, Dead = 30, Live = 5 };
        model.StripFootings = [edge, inner];
        var eased = StripFootingChecks.Loads(model, null, inner).Where(l => l.Combination.EndsWith("(alívio das travessas)", StringComparison.Ordinal)).ToList();
        Assert.Equal([180 - 300 / 5.0, 180 - 1.4 * 300 / 5], eased.Select(l => Math.Round(l.N, 9)));
        Assert.Contains(StripFootingChecks.One(model, null, edge).Notes, n => n.Id == "TRAVESSA_APOIO");

        // Interna leve demais: 5 kN/m de permanente não seguram 14 kN/m.
        model.StripFootings = [edge, inner with { Dead = 5 }];
        Assert.NotEqual(CheckStatus.Ok, StripFootingChecks.One(model, null, model.StripFootings[1]).Status);
        // O dobro do comprimento não dilui o alívio.
        Assert.Equal(360 - 2 * 300 / 5.0, StripFootingChecks.Loads(model, null, inner with { Length = 12 }).Single(l => l.Combination == "G (alívio das travessas)").N, 9);

        // Quem segura não existe: a pendência volta. Apagada a interna, a referência sai.
        model.StripFootings = [edge];
        Assert.Contains(StripFootingChecks.One(model, null, edge).Notes, n => n.Id == "TRAVESSA_REACAO");
        var d = ModelEdits.DropDangling(ModelBridge.FromModel(model));
        Assert.Null(d.StripFootings[0].Tie!.InnerStrip);
        Assert.Throws<ArgumentException>(() => StripFootingEdits.Set(edge).Apply(d));
    }

    [Fact]
    public void Column_footing_that_holds_the_ties_gets_the_relief()
    {
        // Duas faixas de 3 m em 6 m de parede: 300/5 = 60 kN em serviço, 30 em cada um de dois pilares; num pilar só, os 60.
        var (model, _) = WallDesignTests.Wall(0.25);
        var (a, b) = (model.Supports.First().Node.Id, model.Supports.Last().Node.Id);
        model.Foundations = [.. new[] { a, b }.Select((n, i) => new Foundation(i + 1, FoundationKind.Footing, [new FoundationColumn(n, 0.3, 0.3)], 1, 1, 0.4, 0.05, 25_000) { SoilPressure = 200 })];
        var edge = new StripFooting(1, 0.2, 6, 1.2, 0.6, 0.05, 25_000, 200) { Dead = 40, Live = 10, Edge = StripEdge.Left, Tie = new(3, 3, 0.15, 0.4) { InnerNodes = [a, b] } };
        double Eased(StripFooting strip)
        {
            model.StripFootings = [strip];
            return Assert.Single(FoundationChecks.WithLevers(model, model.Foundations[0], a, [new("X", false, 100)], _ => []), l => l.Combination == "X (alívio das travessas)").N;
        }

        Assert.Equal(70, Eased(edge), 9);
        Assert.Equal(40, Eased(edge with { Tie = edge.Tie! with { InnerNodes = [a] } }), 9);
        var back = Assert.Single(ModelFile.FromJson(ModelFile.ToJson(model)).StripFootings);
        Assert.Equal([a], back.Tie!.InnerNodes!);
    }

    [Fact]
    public void Wall_starters_must_anchor_in_the_strip()
    {
        // Cortina em balanço com água: 1,4·45 = 63 kN·m/m no pé. Barras tracionadas ancoram com gancho (NBR 6118:2023, 9.4.2.5); sapata de 20 cm não as comporta.
        var (model, set) = WallDesignTests.Wall(0.25);
        double Use(double h) => StripFootingChecks.One(model, set, Under(1) with { H = h }).Checks.Single(c => c.Id == "ANCORAGEM_ESPERAS_PAREDE").Utilization;
        Assert.True(Use(0.2) > 1);
        Assert.Equal(Use(0.5) * 0.43, Use(0.2) * 0.13, 9); // ℓb,nec é o mesmo; muda a altura livre, h − 5 cm − 2 cm
        var sized = StripFootingChecks.Size(model, set, Under(1))!;
        Assert.True(StripFootingChecks.One(model, set, sized).Checks.Single(c => c.Id == "ANCORAGEM_ESPERAS_PAREDE").Ok);

        // À mão, φ 10 em C25: fbd = 2,25·0,7·0,3·25^(2/3)/1,4 = 2,885 MPa, ℓb = 10/4·434,8/2,885 = 377 mm; com gancho e tensão toda, 0,7·ℓb.
        var c = Codes.Concrete.Foundations.FoundationDesigner.StripStarters(Under(1), [(0.010, 1, false)]);
        Assert.Equal(0.7 * 0.377, c.Trail.Symbols.Single(x => x.Name == "ℓb,nec").Value, 0.002);
    }

    [Fact]
    public void Area_shared_with_another_footing_is_not_counted_twice()
    {
        // U de paredes: nos cantos em L nada se perde. Uma sapata de pilar de 1 × 1 m no meio dos 6 m da corrida, de 3,5 m, tira 1/21 da base.
        var (model, set) = WallDesignTests.Wall(0.20, width: 2.5, sides: true);
        model.StripFootings = [Under(1) with { Id = 1, B = 1 }, Under(3) with { Id = 3, B = 1 }];
        Assert.Equal(0, StripFootingChecks.Shared(model, model.StripFootings[0]).Lost, 9);

        (model, set) = WallDesignTests.Wall(0.25);
        var f = Under(1) with { B = 3.5, H = 1.1, SoilPressure = 400, Main = new(0.0125, 0.1), Distribution = new(0.010, 0.15) };
        var (a, b) = StripFooting.BaseOf(model.Plates.First(p => p.Id == 1));
        var mid = model.AddNode(9001, (a.X + b.X) / 2, (a.Y + b.Y) / 2, a.Z);
        model.StripFootings = [f];
        model.Foundations = [new Foundation(7, FoundationKind.Footing, [new FoundationColumn(mid.Id, 0.3, 0.3)], 1, 1, 0.4, 0.05, 25_000) { SoilPressure = 200, Rotation = Math.PI / 2 }];
        Assert.Equal(1 / 21.0, StripFootingChecks.Shared(model, f).Lost, 9);
        var result = StripFootingChecks.One(model, set, f);
        Assert.Contains(result.Notes, n => n.Id == "SAPATA_CORRIDA_CRUZADA" && n.Message.Contains("a fundação 7", StringComparison.Ordinal));

        // No limite do solo, a área perdida reprova, e o dimensionamento alarga.
        var used = result.Checks.Single(c => c.Id == "SOLO").Utilization;
        var tight = f with { SoilPressure = 400 * used };
        Assert.NotEqual(CheckStatus.Ok, StripFootingChecks.One(model, set, tight).Status);
        var sized = StripFootingChecks.Size(model, set, tight)!;
        Assert.Equal(CheckStatus.Ok, StripFootingChecks.One(model, set, sized).Status);
        Assert.Equal(tight.SoilPressure, sized.SoilPressure);
    }
}
