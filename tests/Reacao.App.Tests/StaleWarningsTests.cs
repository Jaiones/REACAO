using System.Collections.Immutable;
using Reacao.App.ViewModels;
using Reacao.Core.Model;
using Reacao.Editor.Document;
using Reacao.Editor.Editing;
using Xunit;
using Vector3 = Reacao.Core.Model.Vector3;

namespace Reacao.App.Tests;

/// <summary>
/// Avisos do que engana sem aviso (fila de 25/12): mola numa direção travada (vale o travamento) e Cp do túnel virtual
/// guardado antes de mudar os panos.
/// </summary>
public sealed class StaleWarningsTests : IDisposable
{
    private readonly Shell _s = new();

    public void Dispose() => _s.Dispose();

    private static ModelDocument Box()
    {
        var d = ModelDocument.Empty();
        var n = new Node(1, 0, 0, 0);
        d = d with { Nodes = d.Nodes.Add(1, n), Supports = d.Supports.Add(1, new Support(n, [true, true, true, false, false, false], [0, 0, 5000, 0, 0, 0])) };
        IReadOnlyList<Vector3> wall = [new(0, 0, 0), new(10, 0, 0), new(10, 0, 4), new(0, 0, 4)];
        d = d with { LoadPanels = d.LoadPanels.Add(1, new LoadPanel(1, wall)) };
        // Faces do túnel meia célula (0,25 m) para dentro do contorno do pano.
        var surface = new WindTunnelSurface([new(0.25, 0, 0.25), new(9.75, 0, 3.75)], [0.8, 0.7]);
        return d with { WindTunnel = [new WindTunnelDirection(0, "v2406", 30, new WindTunnelMesh(2, 40, 20, 10, 2), [new(1, 0.8, 0.01)]) { Building = surface }] };
    }

    [Fact]
    public void Mola_em_direcao_travada_e_Cp_do_tunel_velho_aparecem_na_conferencia()
    {
        var d = Box();
        var found = ModelScan.Escapes(d, _s.L);
        Assert.Contains(found, m => m.Code == "scan.springOnFixed");
        Assert.DoesNotContain(found, m => m.Code == "scan.tunnelStale"); // geometria igual à do túnel

        // Pano novo, sem Cp.
        IReadOnlyList<Vector3> roof = [new(0, 0, 4), new(10, 0, 4), new(10, 8, 4), new(0, 8, 4)];
        var withNew = d with { LoadPanels = d.LoadPanels.Add(2, new LoadPanel(2, roof)) };
        Assert.Equal([2], WindEdits.TunnelStale(withNew).NewPanels);
        Assert.Contains(ModelScan.Escapes(withNew, _s.L), m => m.Code == "scan.tunnelStale");

        // Parede esticada de 10 para 12 m depois do túnel.
        IReadOnlyList<Vector3> longer = [new(0, 0, 0), new(12, 0, 0), new(12, 0, 4), new(0, 0, 4)];
        var moved = d with { LoadPanels = d.LoadPanels.SetItem(1, new LoadPanel(1, longer)) };
        Assert.True(WindEdits.TunnelStale(moved).Moved);
        Assert.Equal(_s.L["scan.tunnelStale.moved"], ModelScan.Escapes(moved, _s.L).Single(m => m.Code == "scan.tunnelStale").Text);

        // Mola com a direção solta: sem aviso.
        var free = d with { Supports = d.Supports.SetItem(1, new Support(d.Nodes[1], [true, true, false, false, false, false], [0, 0, 5000, 0, 0, 0])) };
        Assert.DoesNotContain(ModelScan.Escapes(free, _s.L), m => m.Code == "scan.springOnFixed");
    }
}
