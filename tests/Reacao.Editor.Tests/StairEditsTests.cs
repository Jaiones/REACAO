using Reacao.Core.Model;
using Reacao.Editor.Assistant;
using Reacao.Editor.Document;
using Reacao.Editor.Editing;
using Reacao.Editor.Reports;
using Reacao.Editor.Results;
using Reacao.Editor.Scene;
using Xunit;

namespace Reacao.Editor.Tests;

/// <summary>Escada no modelo (formato 61, ADR 0283): lançar entre duas vigas, trocar, apagar, operação do assistente e desenho. Contas à mão.</summary>
public sealed class StairEditsTests
{
    private static readonly StairSpec Spec = new(0.4, 1.2, 0.17, 0.12, 1.2, 0, 1, 3, 25, 0.010);

    /// <summary>Vigas 20 × 40 de 5 m: a de baixo em y = 0, z = 0; a de cima em y = 3,72, z = 1,75, desenhada ao contrário.</summary>
    private static ModelDocument Beams()
    {
        AddMemberOp B(double x1, double x2, double y, double z) => new(x1, y, z, x2, y, z, "Ret 20x40", "C25", Funcao: "viga", Insercao: "topo");
        var d = ModelDocument.Empty();
        foreach (var op in new[] { B(0, 5, 0, 0), B(5, 0, 3.72, 1.75), B(0, 5, 3.72, 0) })
            d = op.ToEdit(d).Apply(d);
        return d;
    }

    private static int[] Ids(ModelDocument d) => d.Members.Keys.Order().ToArray();

    [Fact]
    public void Between_beams_takes_the_span_and_the_risers_from_them()
    {
        var d = Beams();
        var ids = Ids(d);
        foreach (var (a, b) in new[] { (ids[0], ids[1]), (ids[1], ids[0]) })
        {
            var (stair, error) = StairEdits.Between(d, a, b, Spec);
            Assert.Null(error);
            Assert.Equal((1.0, 0.0, 0.0), (stair!.Start.X, stair.Start.Y, stair.Start.Z));
            Assert.Equal((1.0, 3.72, 1.75), (Math.Round(stair.End.X, 9), Math.Round(stair.End.Y, 9), stair.End.Z));
            Assert.Equal(10, stair.Risers); // 1,75 / 0,17 = 10,3
            Assert.Equal(0.28, stair.Tread, 9);
        }

        Assert.NotNull(StairEdits.Between(d, ids[0], 999, Spec).Error);
        Assert.NotNull(StairEdits.Between(d, ids[1], ids[2], Spec).Error); // uma sobre a outra
        Assert.NotNull(StairEdits.Between(d, ids[0], ids[2], Spec).Error); // sem desnível
        Assert.NotNull(StairEdits.Between(d, ids[0], ids[1], Spec with { StartLanding = 4 }).Error);
    }

    [Fact]
    public void Launching_again_replaces_and_removing_clears_the_cases()
    {
        var d = Beams();
        var ids = Ids(d);
        var stair = StairEdits.Between(d, ids[0], ids[1], Spec).Stair!;
        d = StairEdits.Set(stair, StairEdits.DeadCase, StairEdits.LiveCase).Apply(d);
        d = StairEdits.Set(stair with { Live = 2 }, StairEdits.DeadCase, StairEdits.LiveCase).Apply(d);
        Assert.Equal(2, Assert.Single(d.Stairs).Live);
        var (dead, live) = (d.LoadCases.Single(c => c.Name == "Escadas"), d.LoadCases.Single(c => c.Name == "Uso"));
        Assert.Equal((LoadNature.Permanent, LoadNature.Variable), (dead.Nature, live.Nature));
        Assert.Equal(new StairLoad(1, 1, 0), Assert.Single(dead.Loads));
        Assert.Equal(new StairLoad(1, 0, 1), Assert.Single(live.Loads));

        var ends = StairEdits.Ends(d, d.Stairs[0]);
        Assert.Equal((ids[0], ids[1]), (Assert.Single(ends[0].Beams), Assert.Single(ends[1].Beams)));
        Assert.All(ends, e => Assert.Equal(0, e.Missing));

        // Passa pela ponte e pelo cálculo: a soma das reações dos apoios é a carga da escada.
        Assert.Equal(d.Stairs[0], Assert.Single(ModelBridge.FromModel(ModelBridge.ToModel(d)).Stairs));
        Assert.DoesNotContain(DesignCoverage.Outside(ModelBridge.ToModel(d)), l => l.Contains("Escada 1", StringComparison.Ordinal));

        Assert.Throws<InvalidOperationException>(() => StairEdits.Set(stair, "Uso", "Escadas").Apply(d)); // naturezas trocadas
        d = StairEdits.Remove(1).Apply(d);
        Assert.Empty(d.Stairs);
        Assert.All(d.LoadCases, c => Assert.DoesNotContain(c.Loads, l => l is StairLoad));
    }

    [Fact]
    public void Assistant_operation_shows_who_takes_each_reaction()
    {
        var d = Beams();
        var ids = Ids(d);
        var op = new StairOp([1, 0, 0], [1, 3.72, 1.75], 1.2, 10, 0.12, PatamarInicio: 1.2);
        var text = string.Join("\n", op.Describe(d).Select(c => c.Depois));
        Assert.Contains($"viga {ids[0]}", text);
        Assert.Contains($"viga {ids[1]}", text);
        d = op.ToEdit(d).Apply(d);
        Assert.Single(d.Stairs);

        // Fora das vigas: avisa a largura sem apoio.
        Assert.Contains("ATENÇÃO", string.Join("\n", new StairOp([1, 1, 0], [1, 3.72, 1.75], 1.2, 10, 0.12).Describe(d).Select(c => c.Depois)));
        Assert.Throws<ProposalException>(() => new StairOp([1, 0, 0], [1, 3.72, 0], 1.2, 10, 0.12).Describe(d));
        Assert.Throws<ProposalException>(() => new RemoveStairOp(9).Describe(d));

        // Com dois casos variáveis a proposta pede qual.
        d = PropertyEdits.AddLoadCase("Uso 2", LoadNature.Variable).Apply(d);
        Assert.Throws<ProposalException>(() => new StairOp([1, 0, 0], [1, 3.72, 1.75], 1.2, 10, 0.12).Describe(d));
        Assert.Empty(new RemoveStairOp(1).ToEdit(d).Apply(d).Stairs);
    }

    /// <summary>As faces fecham um sólido virado para fora: o volume pelo teorema da divergência é o do peso próprio (h/cos α + e/2).</summary>
    [Fact]
    public void Drawing_is_a_closed_solid_with_the_volume_of_the_self_weight()
    {
        var stair = new StairRun(1, new(1, 0, 0), new(4, 4, 1.75), 1.2, 10, 0.12) { StartLanding = 1.2, EndLanding = 1.0, Finish = 0 };
        var scene = SceneModel.Build(ModelDocument.Empty() with { Stairs = [stair] });
        var volume = 0.0;
        foreach (var f in scene.StairFaces)
            for (var i = 1; i < f.Corners.Count - 1; i++)
                volume += Vec3.Dot(f.Corners[0], Vec3.Cross(f.Corners[i], f.Corners[i + 1])) / 6;
        var (landing, flight) = stair.DeadLoad;
        Assert.Equal((landing * 2.2 + flight * 2.8) * 1.2 / 25, volume, 6);
    }

    [Fact]
    public void Checks_and_memorial_report_the_stair()
    {
        var d = Beams();
        var ids = Ids(d);
        d = StairEdits.Set(StairEdits.Between(d, ids[0], ids[1], Spec).Stair!, StairEdits.DeadCase, StairEdits.LiveCase).Apply(d);
        var check = Assert.Single(StairChecks.Run(ModelBridge.ToModel(d)));
        Assert.Null(check.Error);
        Assert.False(check.Ok); // 12 cm em 3,72 m: a flexão passa e a flecha não
        Assert.True(check.Flight!.ShearOk && check.Service!.Deflection > check.Service.DeflectionLimit);
        Assert.True(StairChecks.Check(d.Stairs[0] with { Thickness = 0.16 }).Ok);

        // Sem a carga em nenhum caso, a cobertura do memorial avisa.
        var bare = d with { LoadCases = [] };
        Assert.Contains(DesignCoverage.Outside(ModelBridge.ToModel(bare)), l => l.StartsWith("Escada 1: a carga permanente", StringComparison.Ordinal));
    }
}
