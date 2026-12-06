using Reacao.App.ViewModels.Panes;
using Xunit;

namespace Reacao.App.Tests;

// Item 12 da avaliação: gerador de eixos e níveis, pelos botões Eixos e Níveis da faixa.
public sealed class ReferencesTests : IDisposable
{
    private readonly Shell _s = new();

    public void Dispose() => _s.Dispose();

    [Fact]
    public async Task Generator_creates_axes_and_levels_that_name_the_views()
    {
        await _s.Vm.OpenExampleAsync();
        Assert.Equal(Reacao.App.Commands.CommandStatus.Ready, _s.Vm.Registry.Get("model.grid").Status);
        // Eixos e níveis em telas separadas (avaliação de 06/12, item 3).
        _s.Vm.Registry.Run("model.grid");
        var r = _s.Vm.AxesPane!;
        Assert.Contains(r, _s.Vm.Dock.Views!.VisibleDockables!);
        Assert.Null(_s.Vm.LevelsPane);

        var d = _s.Vm.Session.Document;
        var xs = d.Nodes.Values.Select(n => n.X).Distinct().Order().ToList();
        var ys = d.Nodes.Values.Select(n => n.Y).Distinct().Order().ToList();
        var top = d.Nodes.Values.Max(n => n.Z);
        r.AxesX.Spacings = string.Join(' ', xs.Zip(xs.Skip(1), (a, b) => (b - a).ToString(System.Globalization.CultureInfo.InvariantCulture)));
        r.AxesY.Spacings = string.Join(' ', ys.Zip(ys.Skip(1), (a, b) => (b - a).ToString(System.Globalization.CultureInfo.InvariantCulture)));
        r.AxesX.Origin = xs[0];
        r.AxesY.Origin = ys[0];
        Assert.True(r.CanApply);
        Assert.Equal(xs.Count + ys.Count, r.PreviewAxes.Count);
        Assert.True(r.Apply());
        d = _s.Vm.Session.Document;
        Assert.Equal(xs.Count + ys.Count, d.GridAxes.Count);
        Assert.Equal("A", d.GridAxes[xs.Count].Name);
        Assert.Empty(d.Levels);

        _s.Vm.Registry.Run("model.levels");
        var lv = _s.Vm.LevelsPane!;
        Assert.NotSame(r, lv);
        lv.LevelsGroup.Spacings = top.ToString(System.Globalization.CultureInfo.InvariantCulture);
        lv.GroundName = "Térreo";
        Assert.Equal(["Térreo", "Pav 2"], lv.PreviewLevels.Select(l => l.Name));
        Assert.True(lv.Apply());
        d = _s.Vm.Session.Document;
        Assert.Equal(2, d.Levels.Count);
        Assert.Equal(xs.Count + ys.Count, d.GridAxes.Count); // os eixos ficaram

        // Apagar níveis não mexe nos eixos.
        lv.Clear();
        Assert.Empty(_s.Vm.Session.Document.Levels);
        Assert.Equal(xs.Count + ys.Count, _s.Vm.Session.Document.GridAxes.Count);
        _s.Vm.Registry.Run("edit.undo");

        // As plantas passam a mostrar o nome do nível; o painel Projeto lista os eixos.
        _s.Vm.OpenView(Reacao.App.ViewModels.Panes.ViewKind.Plan);
        var plan = _s.Vm.ActiveView!;
        Assert.Contains(plan.Planes, p => p.Label.StartsWith("Pav 2 (+", StringComparison.Ordinal));
        Assert.Equal(xs.Count + ys.Count, int.Parse(_s.Vm.Dock.Project.Sections.Single(x => x.Header == "REFERÊNCIAS").Items.Single(i => i.Label == "Eixos").Count,
            System.Globalization.CultureInfo.InvariantCulture));

        // Espaçamento inválido não gera.
        r.AxesX.Spacings = "3x";
        Assert.False(r.CanApply);
        Assert.False(r.Apply());

        _s.Vm.Registry.Run("edit.undo");
        _s.Vm.Registry.Run("edit.undo");
        Assert.Empty(_s.Vm.Session.Document.GridAxes);
    }
}
