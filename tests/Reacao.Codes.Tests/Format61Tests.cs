using System.Text.Json.Nodes;
using Reacao.Codes.Concrete;
using Reacao.Codes.Concrete.Stairs;
using Reacao.Core.IO;
using Reacao.Core.Model;
using Reacao.Core.Preprocessing;
using Reacao.Solver;

namespace Reacao.Codes.Tests;

/// <summary>
/// Formato 61 (ADR 0283): escada no modelo. Carga na projeção horizontal com laje 25·h/cos α e degraus 25·e/2 (R. C. Carvalho e
/// L. M. Pinheiro, Cálculo e Detalhamento de Estruturas Usuais de Concreto Armado, vol. 2, Pini, 2009, escadas) e reações do vão
/// biapoiado por equilíbrio, em conta fechada.
/// </summary>
public class Format61Tests
{
    private static readonly Material Concrete = new("C25", 25e6, 25, 10e6) { Kind = MaterialKind.CastInPlaceConcrete };

    // Patamar de 1,2 m e lance de 2,52 m com 10 espelhos de 17,5 cm (9 pisos de 28 cm), h 12 cm, largura 1,2 m.
    private static StairRun Run() => new(1, new(2, 0, 0), new(2, 3.72, 1.75), 1.2, 10, 0.12) { StartLanding = 1.2, Finish = 1, Live = 3 };

    /// <summary>Viga de 5 m em y = 0 (z = 0) e outra em y = 3,72 (z = 1,75), biapoiadas.</summary>
    private static StructuralModel Beams(double upperLength = 5)
    {
        var m = new StructuralModel();
        var s = new Section("Ret 20x40", 0.08, 0.2 * Math.Pow(0.4, 3) / 12, 0.4 * Math.Pow(0.2, 3) / 12, 1e-3);
        foreach (var (id, y, z, length) in new[] { (1, 0.0, 0.0, 5.0), (2, 3.72, 1.75, upperLength) })
        {
            var (a, b) = (m.AddNode(2 * id - 1, 0, y, z), m.AddNode(2 * id, length, y, z));
            m.AddMember(new Member(id, a, b, s, Concrete));
            m.AddSupport(new Support(a, [true, true, true, true, false, false]));
            m.AddSupport(new Support(b, [false, true, true, true, false, false]));
        }

        return m;
    }

    [Fact]
    public void Reactions_follow_the_load_of_each_stretch()
    {
        var s = Run();
        var cos = 0.28 / Math.Sqrt(0.28 * 0.28 + 0.175 * 0.175);
        var (landing, flight) = (25 * 0.12 + 1, 25 * 0.12 / cos + 25 * 0.175 / 2 + 1);
        Assert.Equal(landing, s.DeadLoad.Landing, 9);
        Assert.Equal(flight, s.DeadLoad.Flight, 9);
        var end = (landing * 1.2 * 0.6 + flight * 2.52 * (1.2 + 1.26)) / 3.72;
        var g = s.Reactions(1, 0);
        Assert.Equal(end, g.End, 9);
        Assert.Equal(landing * 1.2 + flight * 2.52 - end, g.Start, 9);
        Assert.Equal((3 * 3.72 / 2, 3 * 3.72 / 2), (Math.Round(s.Reactions(0, 1).Start, 9), Math.Round(s.Reactions(0, 1).End, 9)));

        // A maior das duas, com γf 1,4, é a cortante do cálculo da escada.
        var design = Stair.Design([StairSegment.Landing(1.2), new StairSegment(2.52, 0.175, 0.28)], 0.12, 1, 3, new ConcreteDesignParameters(25));
        var total = s.Reactions(1.4, 1.4);
        Assert.Equal(design.Vd, Math.Max(total.Start, total.End), 6);
    }

    [Fact]
    public void Stair_round_trips_and_is_left_out_without_it()
    {
        var m = Beams();
        var c = m.AddLoadCase(new LoadCase("Escadas"));
        var without = ModelFile.ToJson(m);
        Assert.DoesNotContain("stair", without, StringComparison.OrdinalIgnoreCase);
        var old = JsonNode.Parse(without)!.AsObject();
        old["format"] = 60;
        Assert.Empty(ModelFile.FromJson(old.ToJsonString()).Stairs);

        var stair = Run() with { Name = "Principal", EndLanding = 0.3, Fck = 30, BarDiameter = 0.0125, OnGround = true };
        m.Stairs = [stair];
        c.Add(new StairLoad(1, 1, 0));
        var back = ModelFile.FromJson(ModelFile.ToJson(m));
        Assert.Equal(stair, Assert.Single(back.Stairs));
        Assert.Equal(new StairLoad(1, 1, 0), Assert.Single(back.LoadCases[0].StairLoads));
        Assert.Equal(new StairLoad(1, 1.4, 0), Assert.Single(LoadCase.FromCombination(new LoadCombination("x", [(c, 1.4)])).StairLoads));

        var broken = JsonNode.Parse(ModelFile.ToJson(m))!.AsObject();
        broken["stairs"]![0]!["risers"] = 1;
        Assert.ThrowsAny<Exception>(() => ModelFile.FromJson(broken.ToJsonString()));
    }

    /// <summary>Viga biapoiada de 5 m com a reação q em 1,2 m centrados em x = 2 m: apoio direito q·1,2·2/5 e o resto no esquerdo.</summary>
    [Fact]
    public void Reactions_reach_the_beams_under_the_ends()
    {
        var m = Beams();
        m.Stairs = [Run()];
        m.AddLoadCase(new LoadCase("Escadas")).Add(new StairLoad(1, 1, 0));
        var built = AnalysisModel.Build(m);
        Assert.Empty(built.LostLoads);
        Assert.Empty(built.Model.LoadCases[0].StairLoads);
        var r = LinearStaticAnalysis.Run(built.Model, built.Model.LoadCases[0]);
        var (start, end) = Run().Reactions(1, 0);
        Assert.Equal(start * 1.2 * 2 / 5, r.Reaction(2).Fz, 6);
        Assert.Equal(start * 1.2 * 3 / 5, r.Reaction(1).Fz, 6);
        Assert.Equal(end * 1.2 * 2 / 5, r.Reaction(4).Fz, 6);
        Assert.Equal(end * 1.2 * 3 / 5, r.Reaction(3).Fz, 6);
    }

    [Fact]
    public void Missing_support_is_reported_and_ground_does_not_load_the_structure()
    {
        // A viga de cima acaba em x = 2: metade da largura fica sem apoio.
        var m = Beams(2);
        m.Stairs = [Run() with { OnGround = true }];
        m.AddLoadCase(new LoadCase("Escadas")).Add(new StairLoad(1, 1, 0));
        var built = AnalysisModel.Build(m);
        Assert.Contains("0,6 m sem viga nem laje", Assert.Single(built.LostLoads).Replace('.', ','));
        var load = Assert.Single(built.Model.LoadCases[0].DistributedLoads);
        Assert.Equal(2, load.Member.Id);
        Assert.Equal(-Run().Reactions(1, 0).End, load.StartValue, 9);
        Assert.Equal((1.4, 2.0), (Math.Round(load.StartPosition, 6), Math.Round(load.EndPosition!.Value, 6)));
    }

    [Fact]
    public void End_without_a_beam_loads_the_slab()
    {
        var m = Beams();
        m.SetPlate(new Plate(1, [new(0, 3.8, 1.75), new(5, 3.8, 1.75), new(5, 7, 1.75), new(0, 7, 1.75)], 0.12, Concrete, 0.4));
        var s = Run();
        m.Stairs = [s with { End = s.End + new Vector3(0, 1, 0), EndLanding = 1 }];
        m.AddLoadCase(new LoadCase("Uso")).Add(new StairLoad(1, 0, 1));
        var built = AnalysisModel.Build(m);
        Assert.Empty(built.LostLoads);
        Assert.Equal(-3 * 4.72 / 2 * 1.2, built.Model.LoadCases[0].ShellPointLoads.Sum(l => l.Force.Z), 6);
    }

    [Theory]
    [InlineData(1, 0.0)] // um espelho só
    [InlineData(10, 2.6)] // patamares maiores que o vão
    public void Bad_stairs_are_refused(int risers, double endLanding) =>
        Assert.Single((Run() with { Risers = risers, EndLanding = endLanding }).Validate());
}
