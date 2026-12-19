using Reacao.Core.Model;
using Xunit;

namespace Reacao.OpenFoam.Tests;

public class OpenFoamWindTunnelTests
{
    [Fact]
    public void Converts_run_and_thins_fields_for_the_file()
    {
        var foamCase = OpenFoamCaseTests.Build(90, OpenFoamLine.Foundation);
        var installation = new OpenFoamInstallation("/opt/openfoam14/etc/bashrc", OpenFoamLine.Foundation, "14", OpenFoamHost.Wsl) { Distro = "Ubuntu" };
        var run = new OpenFoamRun([new PanelPressureCoefficient(3, 90, 0.8, 0.01), new PanelPressureCoefficient(4, 90, -0.3, 0.02)], false, ["Pano 4: Cp ainda variando."]);
        var points = Enumerable.Range(0, 10).Select(i => new Vector3(i, 0, 1)).ToList();
        var field = new FlowField(90, new FlowPlane("h", points, points), new FlowPlane("v", points.Take(2).ToList(), points.Take(2).ToList()),
            new SurfacePressure(points, points.Select(p => p.X / 10).ToList()));

        var d = OpenFoamWindTunnel.ToDirection(installation, foamCase, run, field, maxPoints: 4);

        Assert.Equal((90.0, "Foundation 14", foamCase.Inlet.ReferenceSpeed), (d.Direction, d.Version, d.ReferenceSpeed));
        Assert.Equal(foamCase.Domain.Nx, d.Mesh.Nx);
        Assert.Equal([new WindTunnelPanel(3, 0.8, 0.01), new WindTunnelPanel(4, -0.3, 0.02)], d.Panels);
        Assert.False(d.Stable);
        // 10 pontos com no máximo 4: um a cada 3 (0, 3, 6, 9); planos pequenos ficam inteiros.
        Assert.Equal([0.0, 3, 6, 9], d.Horizontal!.Points.Select(p => p.X));
        Assert.Equal(4, d.Horizontal.Velocities.Count);
        Assert.Equal(2, d.Vertical!.Points.Count);
        Assert.Equal([0.0, 0.3, 0.6, 0.9], d.Building!.Cp);
        Assert.Empty(d.Validate());
        Assert.Null(OpenFoamWindTunnel.ToDirection(installation, foamCase, run).Horizontal);
    }
}
