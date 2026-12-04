using Reacao.App.ViewModels;
using Reacao.Core.Model;
using Reacao.Editor.Editing;
using Reacao.Editor.Scene;
using Xunit;

namespace Reacao.App.Tests;

/// <summary>Placas pela tela (item 6 da segunda avaliação de 03/12, ADR 0029).</summary>
public sealed class PlatesWorkflowTests : IDisposable
{
    private readonly Shell _s = new();

    public void Dispose() => _s.Dispose();

    [Fact]
    public async Task Floor_slab_by_clicking_corners_then_pressure_and_analysis()
    {
        await _s.Vm.OpenExampleAsync();
        var d = _s.Vm.Session.Document;
        var x0 = d.Nodes.Values.Min(n => n.X);
        var x1 = d.Nodes.Values.Max(n => n.X);
        var y0 = d.Nodes.Values.Min(n => n.Y);
        var y1 = d.Nodes.Values.Max(n => n.Y);
        var nodesBefore = d.Nodes.Count;

        _s.Vm.Registry.Run("model.slab");
        Assert.Equal(ToolMode.Plate, _s.Vm.Interaction.Tool);
        var o = _s.Vm.Tools.Options;
        Assert.Equal("C30", o.PlateMaterial!.Name);
        Assert.Equal(MaterialKind.CastInPlaceConcrete, o.PlateMaterial.Kind);
        o.MeshSize = 3;
        var plane = WorkPlane.Horizontal(0);
        var t = _s.Vm.Tools;
        Vec3[] corners = [new(x0, y0, 0), new(x1, y0, 0), new(x1, y1, 0), new(x0, y1, 0)];
        foreach (var c in corners)
            t.Point(c, plane);
        Assert.Equal(4, _s.Vm.Interaction.Outline.Count);

        // Esc tira o último canto; clicar de novo e fechar no primeiro.
        t.Escape();
        Assert.Equal(3, _s.Vm.Interaction.Outline.Count);
        t.Point(corners[3], plane);
        t.Point(corners[0], plane);
        Assert.Empty(_s.Vm.Interaction.Outline);
        d = _s.Vm.Session.Document;
        Assert.NotEmpty(d.Shells);
        Assert.All(d.Shells.Values, s => Assert.Equal(4, s.Nodes.Count));
        Assert.StartsWith($"Placa gerada: {d.Shells.Count} elemento(s)", t.Message, StringComparison.Ordinal);
        Assert.True(d.Nodes.Count > nodesBefore);
        Assert.Contains(d.Shells.Values.SelectMany(s => s.Nodes), n => d.Supports.ContainsKey(n.Id)); // pés dos pilares reaproveitados

        // Pressão por janela sobre a placa, no caso ativo.
        _s.Vm.Registry.Run("loads.surface");
        o.SurfaceLoad = -2.5;
        t.Pick(SelectionSet.Of(nodes: d.Nodes.Values.Where(n => n.Z == 0).Select(n => n.Id)));
        var pressures = _s.Vm.Session.Document.LoadCases.Single(c => c.Key == _s.Vm.ActiveCaseKey).Loads.OfType<ShellPressure>().ToList();
        Assert.Equal(d.Shells.Count, pressures.Count);

        // O motor calcula o modelo com a placa.
        _s.Vm.RunAnalysisNow();
        Assert.Equal(ResultsState.Available, _s.Vm.Results);

        // Verificar conta as cascas.
        _s.Vm.Registry.Run("analysis.verify");
        Assert.Contains(_s.Vm.Dock.Messages!.Rows, r => r.IsOk && r.Text.StartsWith($"Cascas ({d.Shells.Count})", StringComparison.Ordinal));

        // Desfazer a pressão e a placa.
        _s.Vm.Registry.Run("edit.undo");
        _s.Vm.Registry.Run("edit.undo");
        Assert.Empty(_s.Vm.Session.Document.Shells);
    }

    [Fact]
    public async Task Mezzanine_across_wind_loaded_columns_is_tied_and_analysed()
    {
        // O caso que motivou o #74: laje a 3 m cruzando os pilares com vento. Antes ficava solta (mecanismo).
        await _s.Vm.OpenExampleAsync();
        var windBefore = _s.Vm.Session.Document.LoadCases.Sum(c => c.Loads.Count);
        _s.Vm.Registry.Run("model.slab");
        _s.Vm.Tools.Options.MeshSize = 2;
        var plane = WorkPlane.Horizontal(3);
        foreach (var p in new Vec3[] { new(0, 0, 3), new(20, 0, 3), new(20, 18, 3), new(0, 18, 3) })
            _s.Vm.Tools.Point(p, plane);
        _s.Vm.Tools.FinishPlate();
        Assert.DoesNotContain("ATENÇÃO", _s.Vm.Tools.Message);
        Assert.DoesNotContain("não foram divididas", _s.Vm.Tools.Message);

        var d = _s.Vm.Session.Document;
        var columnsAt3 = d.Members.Values.Count(m => m.Start.X == m.End.X && m.Start.Y == m.End.Y && (m.Start.Z == 3 || m.End.Z == 3));
        Assert.Equal(16, columnsAt3); // 8 pilares, cada um em dois trechos que se encontram na laje
        Assert.True(d.LoadCases.Sum(c => c.Loads.Count) > windBefore); // as cargas dos pilares foram para os trechos

        _s.Vm.RunAnalysisNow();
        Assert.Equal(ResultsState.Available, _s.Vm.Results);
    }
}
