using Reacao.App.ViewModels.Panes;
using Xunit;

namespace Reacao.App.Tests;

// Tabelas: colar do Excel, preencher em sequência e filtro pelo que está na vista (exemplo do galpão).
public sealed class TablesPasteFillTests : IDisposable
{
    private readonly Shell _s = new();

    public void Dispose() => _s.Dispose();

    [Fact]
    public async Task Paste_block_and_fill_series_are_one_undo_step_each()
    {
        await _s.Vm.OpenExampleAsync();
        _s.Vm.Registry.Run("view.tables");
        var t = _s.Vm.Tables!;
        var (a, b) = (t.Nodes[0].Id, t.Nodes[1].Id);
        var before = _s.Vm.Session.Document;

        t.Paste(0, "X", "1,5\t2\r\n3\t4\r\n");
        var d = _s.Vm.Session.Document;
        Assert.Equal((1.5, 2.0, 3.0, 4.0), (d.Nodes[a].X, d.Nodes[a].Y, d.Nodes[b].X, d.Nodes[b].Y));
        Assert.Equal(before.Nodes[a].Z, d.Nodes[a].Z);
        _s.Vm.Registry.Run("edit.undo");
        Assert.Same(before, _s.Vm.Session.Document);

        t.Paste(0, "X", "1\tabc");
        Assert.Contains("abc", t.Message);
        Assert.Same(before, _s.Vm.Session.Document);

        t.SelectedRows = [t.Nodes[2], t.Nodes[0], t.Nodes[1]];
        t.FillColumn = t.FillColumns.Single(c => c.Value == "Z");
        t.FillStart = "10";
        t.FillStep = "0,5";
        t.FillCommand.Execute(null);
        d = _s.Vm.Session.Document;
        Assert.Equal(new[] { 10, 10.5, 11 }, t.Nodes.Take(3).Select(n => d.Nodes[n.Id].Z)); // na ordem da tabela
        _s.Vm.Registry.Run("edit.undo");
        Assert.Same(before, _s.Vm.Session.Document);

        // Cargas: a primeira do caso G é uniforme em barra; colar muda o valor.
        t.SelectedTab = (int)TableTab.Loads;
        t.Paste(0, "Value1", "-2,5");
        Assert.Equal(-2.5, t.Loads.First(l => l.IsEditable).Value1);
    }

    [Fact]
    public async Task Only_in_view_keeps_the_rows_of_the_active_plan()
    {
        await _s.Vm.OpenExampleAsync();
        _s.Vm.ActivateProjectItem("view:plan:6");
        _s.Vm.Registry.Run("view.tables");
        var t = _s.Vm.Tables!;
        var all = (t.Nodes.Count, t.Members.Count);
        t.OnlyInView = true;
        var d = _s.Vm.Session.Document;
        Assert.InRange(t.Nodes.Count, 1, all.Item1 - 1);
        Assert.All(t.Nodes, n => Assert.Equal(6, d.Nodes[n.Id].Z, 6));
        Assert.All(t.Members, m => Assert.Equal(6, d.Nodes[d.Members[m.Id].Start.Id].Z, 6));
        t.OnlyInView = false;
        Assert.Equal(all, (t.Nodes.Count, t.Members.Count));
    }
}
