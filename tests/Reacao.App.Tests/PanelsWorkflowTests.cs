using Reacao.App.ViewModels;
using Reacao.App.ViewModels.Panes;
using Reacao.Editor.Editing;
using Reacao.Editor.Results;
using Reacao.Editor.Scene;
using Xunit;

namespace Reacao.App.Tests;

/// <summary>Panos de carga pela tela (ADR 0031): pano numa água do telhado do galpão, carga e Calcular.</summary>
public sealed class PanelsWorkflowTests : IDisposable
{
    private readonly Shell _s = new();

    public void Dispose() => _s.Dispose();

    private double VerticalReactions(int caseKey)
    {
        var d = _s.Vm.Session.Document;
        var set = AnalysisRunner.Run(d, 1);
        var name = d.LoadCases.Single(c => c.Key == caseKey).Name;
        var state = set.States.First(s => s.Name == name).State!;
        return d.Supports.Keys.Sum(id => state.Reaction(id).Fz);
    }

    [Fact]
    public async Task Roof_panel_by_corners_takes_its_load_to_the_frames()
    {
        await _s.Vm.OpenExampleAsync();
        var d = _s.Vm.Session.Document;
        var key = _s.Vm.ActiveCaseKey!.Value;
        var ridge = d.Nodes.Values.Max(n => n.Z);
        var eave = d.Nodes.Values.Where(n => n.X == 0 && n.Y == 0).Max(n => n.Z);
        var xr = d.Nodes.Values.Where(n => n.Z == ridge).Min(n => n.X);
        var before = VerticalReactions(key);

        _s.Vm.Registry.Run("loads.panel");
        Assert.Equal(ToolMode.LoadPanel, _s.Vm.Interaction.Tool);
        var o = _s.Vm.Tools.Options;
        o.PanelLoad = -0.25;
        Vec3[] corners = [new(0, 0, eave), new(xr, 0, ridge), new(xr, 18, ridge), new(0, 18, eave)];
        var plane = WorkPlane.Horizontal(eave);
        foreach (var c in corners)
            _s.Vm.Tools.Point(c, plane);
        _s.Vm.Tools.Point(corners[0], plane); // fecha no primeiro canto
        d = _s.Vm.Session.Document;
        var panel = Assert.Single(d.LoadPanels.Values);
        Assert.Equal(-0.25, PanelEdits.LoadIn(d, panel.Id, key));
        Assert.StartsWith("Pano P1 criado com -0,25 kN/m²", _s.Vm.Tools.Message, StringComparison.Ordinal);
        Assert.Single(o.Panels);

        // A carga chega aos apoios pelo Calcular: 0,25 kN/m² × área inclinada da água.
        var area = PanelEdits.Area(panel);
        Assert.Equal(0.25 * area, VerticalReactions(key) - before, 3);
        _s.Vm.RunAnalysisNow();
        Assert.Equal(ResultsState.Available, _s.Vm.Results);

        // O pano aparece na vista com a carga do caso ativo; apagar pela lista.
        var f = _s.Vm.ActiveView!.BuildFrame(1000, 700);
        Assert.Equal(-0.25, Assert.Single(f.Panels).Load);
        o.Panels[0].DeleteCommand.Execute(null);
        Assert.Empty(_s.Vm.Session.Document.LoadPanels);
        Assert.Empty(o.Panels);
    }

    [Fact]
    public async Task Panels_are_listed_in_the_project_pane_selected_edited_drawn_and_deleted()
    {
        await _s.Vm.OpenExampleAsync();
        var d = _s.Vm.Session.Document;
        var key = _s.Vm.ActiveCaseKey!.Value;
        var ridge = d.Nodes.Values.Max(n => n.Z);
        var eave = d.Nodes.Values.Where(n => n.X == 0 && n.Y == 0).Max(n => n.Z);
        var xr = d.Nodes.Values.Where(n => n.Z == ridge).Min(n => n.X);
        _s.Vm.Session.History.Execute(PanelEdits.Add([new(0, 0, eave), new(xr, 0, ridge), new(xr, 18, ridge), new(0, 18, eave)],
            Reacao.Core.Model.PanelDistribution.TwoWay, null, key, -0.25));

        // Painel Projeto → Elementos → Panos; o clique seleciona o pano.
        var pane = _s.Vm.Dock.Project;
        var header = pane.Sections.SelectMany(x => x.Items).Single(i => i.Group == "panels");
        Assert.Equal("Panos", header.Label);
        pane.Toggle(header);
        var row = pane.Sections.SelectMany(x => x.Items).Single(i => i.Key == "select:panel:1");
        Assert.StartsWith("P1 · duas direções · 182,9 m²", row.Label, StringComparison.Ordinal);
        _s.Vm.ActivateProjectItem(row.Key);
        Assert.Equal([1], _s.Vm.Interaction.Selection.Panels.ToList());

        // Inspetor: título, área, distribuição e carga no caso ativo; a lista de cargas da seleção traz a do pano.
        var p = _s.Vm.Dock.Properties;
        Assert.Equal("Pano P1", p.SelectionTitle);
        Assert.Contains(p.SelectionLoads, r => r.Text == "Pano P1 · -0,25 kN/m²");
        var load = p.Fields.OfType<TextField>().Single(f => f.Label == "q no caso ativo");
        load.Text = "-0,5";
        load.CommitCommand.Execute(null);
        Assert.Equal(-0.5, PanelEdits.LoadIn(_s.Vm.Session.Document, 1, key));
        var mode = p.Fields.OfType<ChoiceField>().Single(f => f.Label == "Distribuição");
        mode.Selected = mode.Items.Single(i => Equals(i.Value, "y"));
        Assert.Equal(Reacao.Core.Model.PanelDistribution.OneWay, _s.Vm.Session.Document.LoadPanels[1].Distribution);

        // Com as cargas à vista, o pano manda setas para as barras da água.
        _s.Vm.StatusBar.Toggle("status.loads");
        var f = _s.Vm.ActiveView!.BuildFrame(1000, 700);
        Assert.NotEmpty(f.Arrows);
        Assert.Single(f.Panels);

        // Delete apaga o pano selecionado (e as cargas dele).
        _s.Vm.Registry.Run("edit.delete");
        Assert.Empty(_s.Vm.Session.Document.LoadPanels);
        Assert.DoesNotContain(pane.Sections.SelectMany(x => x.Items), i => i.Key.StartsWith("select:panel:", StringComparison.Ordinal));
    }
}
