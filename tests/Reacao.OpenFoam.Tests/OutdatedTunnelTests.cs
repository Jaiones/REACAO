using Reacao.Core.Model;
using Xunit;

namespace Reacao.OpenFoam.Tests;

/// <summary>Cp guardado que deixou de valer: Vk(h), panos e geometria comparados com o modelo atual.</summary>
public class OutdatedTunnelTests
{
    private static StructuralModel Model(double v0 = 30)
    {
        var m = OpenFoamCaseTests.Shed();
        m.Wind = new WindSettings { V0 = v0, Category = "III", S3Group = 3, Cpi = [0.2], Directions = [0, 90] };
        return m;
    }

    // Rodada "feita" no modelo: Vk e panos do caso, pontos das faces no centro de cada pano.
    private static WindTunnelDirection Saved(StructuralModel m)
    {
        var c = OpenFoamCaseBuilder.Build(m, 0, OpenFoamLine.OpenCfd, MeshLevel.Coarse);
        var points = m.LoadPanels.Select(p => p.Outline.Aggregate((a, b) => a + b) * (1.0 / p.Outline.Count)).ToList();
        return OpenFoamWindTunnel.ToDirection(new OpenFoamInstallation("", OpenFoamLine.OpenCfd, "v2506", OpenFoamHost.Native), c,
            new OpenFoamRun(c.Panels.Select(p => new PanelPressureCoefficient(p, 0, 0.5, 0.01)).ToList(), true, [])) with
        {
            Building = new WindTunnelSurface(points, points.Select(_ => 0.5).ToList()),
        };
    }

    [Fact]
    public void Same_model_is_up_to_date()
    {
        var m = Model();
        Assert.Empty(OpenFoamWindTunnel.Outdated(m, Saved(m)));
    }

    [Fact]
    public void Changes_since_the_run_are_listed()
    {
        var saved = Saved(Model());

        Assert.Contains(OpenFoamWindTunnel.Outdated(Model(35), saved), r => r.StartsWith("Vk(h) mudou", StringComparison.Ordinal));

        var moved = Model();
        moved.SetLoadPanel(new LoadPanel(1, moved.LoadPanels.First(p => p.Id == 1).Outline.Select(v => v + new Vector3(0, -2, 0)).ToList()));
        Assert.Contains(OpenFoamWindTunnel.Outdated(moved, saved), r => r.StartsWith("A geometria dos panos mudou", StringComparison.Ordinal));

        var more = Model();
        more.SetLoadPanel(new LoadPanel(9, [new(0, 0, 0), new(1, 0, 0), new(1, 0, 1), new(0, 0, 1)]));
        Assert.Contains("Panos novos, sem Cp: 9.", OpenFoamWindTunnel.Outdated(more, saved));
    }
}
