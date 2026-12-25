using Reacao.Codes.Nbr;
using Reacao.Codes.Wind;
using Reacao.Core.Model;
using Xunit;

namespace Reacao.OpenFoam.Tests;

/// <summary>
/// Fresta entre panos: o galpão IBLab 10 × 20 m (docs/benchmarks.md) tinha as águas começando na primeira terça,
/// 0,249 m antes da parede, e o túnel via as paredes como panos soltos (e caía a 0°/180° sem o pano na malha).
/// Aqui o galpão de duas águas de <see cref="OpenFoamCaseTests.Shed"/> com as águas recuadas 0,25 m das paredes.
/// </summary>
public class PanelGapTests
{
    private static StructuralModel Gapped()
    {
        var model = OpenFoamCaseTests.Shed();
        Vector3 P(double x, double y, double z) => new(x, y, z);
        const double z = 6 + 0.25 * 0.2; // água de 2 m em 10 m
        model.SetLoadPanel(new LoadPanel(5, [P(0, 0.25, z), P(40, 0.25, z), P(40, 10, 8), P(0, 10, 8)]));
        model.SetLoadPanel(new LoadPanel(6, [P(0, 10, 8), P(40, 10, 8), P(40, 19.75, z), P(0, 19.75, z)]));
        return model;
    }

    private static OpenFoamCase Build(StructuralModel model, bool close) =>
        OpenFoamCaseBuilder.Build(model, Nbr6123.Edition2023, 30, 1, TerrainCategory.III, null, 3, 0, OpenFoamLine.OpenCfd, MeshLevel.Coarse,
            closeGaps: close);

    [Fact]
    public void Gaps_are_listed_by_panel_pair_with_the_distance()
    {
        var gaps = OpenFoamCaseBuilder.Gaps(Gapped().LoadPanels.ToList(), close: false);

        Assert.Equal([(1, 5), (2, 6)], gaps.List.Select(g => (Math.Min(g.Panel, g.Other), Math.Max(g.Panel, g.Other))).Distinct().Order());
        // Vértice (0; 0,25; 6,05) até o topo da parede (0; 0; 6): √(0,25² + 0,05²).
        Assert.All(gaps.List, g => Assert.Equal(Math.Sqrt(0.25 * 0.25 + 0.05 * 0.05), g.Distance, 9));
        var text = OpenFoamCaseBuilder.GapText(gaps.List);
        Assert.Contains("pano 5 a 0,255 m do pano 1", text);

        var open = Build(Gapped(), close: false);
        Assert.Contains(open.Warnings, w => w.StartsWith("Frestas entre panos", StringComparison.Ordinal));
        Assert.Null(open.ClosedGaps);
        Assert.Equal([1, 2], open.FreePanels);
    }

    [Fact]
    public void Closing_moves_only_the_tunnel_copy_and_is_recorded()
    {
        var model = Gapped();
        var before = model.LoadPanels.Select(p => p.Outline.ToList()).ToList();

        var c = Build(model, close: true);

        Assert.Empty(c.FreePanels);
        Assert.NotNull(c.ClosedGaps);
        Assert.Contains(c.Warnings, w => w == c.ClosedGaps);
        Assert.Equal(before, model.LoadPanels.Select(p => p.Outline.ToList()).ToList());
        var closed = OpenFoamCaseBuilder.Gaps(model.LoadPanels.ToList(), close: true).Closed;
        Assert.Equal(0, OpenFoamCaseBuilder.Gaps(closed, close: false).Count);

        var tunnel = OpenFoamWindTunnel.ToDirection(new OpenFoamInstallation("", OpenFoamLine.OpenCfd, "v2506", OpenFoamHost.Native), c, new OpenFoamRun([], true, ["Pano 1: x"]));
        Assert.Equal(c.ClosedGaps, tunnel.Messages![0]);
    }

    public static TheoryData<string> Closed => ["prisma", "L", "T", "U", "múltiplo", "shed", "platibanda", "marquise", "lanternim", "galpão", "cubo"];

    [Theory]
    [MemberData(nameof(Closed))]
    public void Benchmark_models_have_no_gaps(string name)
    {
        var model = name switch
        {
            "prisma" => Nbr6123BenchmarkTests.Prism(),
            "L" => Nbr6123BenchmarkTests.LPlan(),
            "T" => Nbr6123BenchmarkTests.TPlan(),
            "U" => Nbr6123BenchmarkTests.UPlan(),
            "múltiplo" => Nbr6123BenchmarkTests.MultiSpan(false),
            "shed" => Nbr6123BenchmarkTests.MultiSpan(true),
            "platibanda" => Nbr6123BenchmarkTests.WithParapetOrCanopy(true),
            "marquise" => Nbr6123BenchmarkTests.WithParapetOrCanopy(false),
            "lanternim" => GalpaoEdgeCaseModels.Lantern(),
            "galpão" => OpenFoamCaseTests.Shed(),
            _ => SilsoeCubeTests.Cube(),
        };

        Assert.Empty(OpenFoamCaseBuilder.Gaps(model.LoadPanels.ToList(), close: false).List);
    }
}
