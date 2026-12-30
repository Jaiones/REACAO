using Reacao.Connections.Design;
using Reacao.Core.IO;
using Reacao.Core.Model;
using Reacao.Editor.Editing;
using Reacao.Editor.Results;
using Xunit;

namespace Reacao.App.Tests;

// Verificação das ligações na aba Resultados (Interface B): a lista é a de ConnectionChecks.Run (a conta é da frente
// Ligações, conferida em ConnectionsModuleTests), com o aproveitamento da pior verificação da trilha. Pórtico do
// ConnectionsModuleTests: viga de 6 m com 20 kN/m (ELU 1,4) ligada ao pilar por chapa de cisalhamento.
public sealed class ConnectionResultsTests : IDisposable
{
    private readonly Shell _s = new();

    public void Dispose() => _s.Dispose();

    private void Calculate()
    {
        var model = ModelFile.FromJson(ConnectionsModuleTests.Frame());
        model.AddSupport(new Support(model.GetNode(3), [true, true, true, true, true, true]));
        model.AddSupport(new Support(model.GetNode(2), [true, true, true, true, false, false]));
        var q = new LoadCase("Q");
        q.Add(new MemberUniformLoad(model.GetMember(2), LoadDirection.GlobalZ, -20));
        model.AddLoadCase(q);
        model.AddCombination("ELU", (q, 1.4));
        _s.Vm.Session.OpenJson(ModelFile.ToJson(model));
        _s.Vm.Interaction.Selection = SelectionSet.Empty with { Members = [2, 1] };
        Assert.True(_s.Vm.Registry.Run("model.connections"));
        _s.Vm.Connections!.CreateCommand.Execute(null); // chapa de cisalhamento
        _s.Vm.RunAnalysisNow();
    }

    [Fact]
    public async Task Results_tab_lists_each_connection_with_its_trail_and_selects_the_node()
    {
        Calculate();

        Assert.True(_s.Vm.Registry.Run("design.connections"));
        await _s.Vm.LastOperation;
        var vm = _s.Vm.ConnectionChecks!;
        Assert.Same(_s.Vm.Dock.Bottom, vm.Owner);

        var direct = Assert.Single(ConnectionChecks.Run(_s.Vm.LastResults.Model!, new ResultDesignForces(_s.Vm.LastResults)));
        var row = Assert.Single(vm.Rows);
        Assert.Equal(direct.Connection.Id, row.Id);
        Assert.Equal(1, row.Node);
        Assert.Equal("ELU", row.Combination);
        Assert.Equal(direct.Shear.ToString("0.0", _s.L.Culture), row.Shear);
        Assert.Equal(Math.Round(direct.Trail!.All().Where(s => s.Verdict is not null).Max(s => s.Verdict!.Utilization), 3), row.Utilization);
        Assert.Equal(direct.Trail.ToText(), row.Trail);

        vm.Selected = row;
        Assert.Equal([1], _s.Vm.Interaction.Selection.Nodes);
    }

    // Ligações iguais: uma linha com a mais solicitada e as que ela cobre; desmarcar a caixa mostra todas.
    [Fact]
    public async Task Equal_connections_share_a_row_until_ungrouped()
    {
        var m = ModelFile.FromJson(ConnectionsModuleTests.Frame());
        var column = m.GetMember(1);
        var g = new LoadCase("G") { Nature = LoadNature.Permanent };
        var bases = new List<SteelConnection>();
        for (var i = 0; i < 3; i++)
        {
            var (foot, top) = (m.AddNode(100 + 2 * i, 50 + 5 * i, 0, 0), m.AddNode(101 + 2 * i, 50 + 5 * i, 0, 3));
            m.AddSupport(Support.Fixed(foot));
            m.AddMember(new Member(100 + i, foot, top, column.Section, column.Material));
            g.Add(new NodalLoad(top, Fx: 2, Fz: -100 * (i + 1)));
            bases.Add(new ColumnBaseConnection(100 + i, foot.Id, 100 + i, 1, 4, 0.025, 0.05, 0.15, 0.05, "MR250", "ASTM A36", 25e3));
        }

        m.AddSupport(new Support(m.GetNode(3), [true, true, true, true, true, true]));
        m.AddSupport(new Support(m.GetNode(2), [true, true, true, true, true, true]));
        m.AddLoadCase(g);
        m.AddCombination("ELU", (g, 1.4));
        m.Connections = [.. bases];
        _s.Vm.Session.OpenJson(ModelFile.ToJson(m));
        _s.Vm.RunAnalysisNow();
        Assert.True(_s.Vm.Registry.Run("design.connections"));
        await _s.Vm.LastOperation;
        var vm = _s.Vm.ConnectionChecks!;
        var group = Assert.Single(vm.Rows);
        Assert.Equal("3: 100 a 102", group.Alike);
        vm.Selected = group;
        Assert.Equal([100, 102, 104], _s.Vm.Interaction.Selection.Nodes.Order());

        vm.Grouped = false;
        Assert.Equal(3, vm.Rows.Count);
        Assert.Equal(vm.Rows.Max(r => r.Utilization), group.Utilization);
        Assert.All(vm.Rows, r => Assert.Empty(r.Alike));
    }

    // Ligação que não pode ser verificada: a situação diz isso e o motivo inteiro fica no painel da conta.
    [Fact]
    public async Task Connection_not_checked_shows_the_whole_reason()
    {
        Calculate();
        var json = ModelFile.ToJson(_s.Vm.LastResults.Model!);
        Assert.Contains("A325", json);
        _s.Vm.Session.OpenJson(System.Text.RegularExpressions.Regex.Replace(json, "\"[^\"]*A325[^\"]*\"", "\"parafuso desconhecido\""));
        _s.Vm.RunAnalysisNow();
        Assert.True(_s.Vm.Registry.Run("design.connections"));
        await _s.Vm.LastOperation;
        var row = Assert.Single(_s.Vm.ConnectionChecks!.Rows);
        Assert.Equal(_s.L["checks.status.NotChecked"], row.Status);
        var problem = ConnectionChecks.Run(_s.Vm.LastResults.Model!, new ResultDesignForces(_s.Vm.LastResults)).Single().Problem;
        Assert.False(string.IsNullOrEmpty(problem));
        Assert.Equal(problem, row.Trail);
    }
}
