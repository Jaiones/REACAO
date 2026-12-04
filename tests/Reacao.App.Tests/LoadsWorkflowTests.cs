using Reacao.App.ViewModels;
using Reacao.Core.Model;
using Reacao.Editor.Editing;
using Reacao.Editor.Scene;
using Xunit;

namespace Reacao.App.Tests;

/// <summary>Cargas pela tela (item 4 da segunda avaliação de 03/12, ADR 0028).</summary>
public sealed class LoadsWorkflowTests : IDisposable
{
    private readonly Shell _s = new();

    public void Dispose() => _s.Dispose();

    private int Active => _s.Vm.ActiveCaseKey!.Value;

    private LoadCaseEntryView Case(int key) => new(_s.Vm.Session.Document.LoadCases.Single(c => c.Key == key));

    private sealed record LoadCaseEntryView(Reacao.Editor.Document.LoadCaseEntry E)
    {
        public IReadOnlyList<object> Loads => E.Loads;
    }

    [Fact]
    public async Task Nodal_tool_with_moments_and_prescribed_displacement_and_temperature_sign()
    {
        await _s.Vm.OpenExampleAsync();
        var d = _s.Vm.Session.Document;
        var supported = d.Supports.Keys.First();
        var free = d.Nodes.Keys.First(id => !d.Supports.ContainsKey(id));
        var before = Case(Active).Loads.Count;

        _s.Vm.Registry.Run("loads.nodal");
        var o = _s.Vm.Tools.Options;
        o.Fz = 0;
        o.My = 3;
        _s.Vm.Tools.Pick(SelectionSet.Of(nodes: [free]));
        var nodal = Case(Active).Loads.OfType<NodalLoad>().Last();
        Assert.Equal((free, 3.0), (nodal.Node.Id, nodal.My));

        o.Prescribed = true;
        Assert.False(o.IsNodalForce);
        o.Uz = -15; // mm
        _s.Vm.Tools.Pick(SelectionSet.Of(nodes: [supported, free]));
        var settlement = Assert.Single(Case(Active).Loads.OfType<SupportDisplacement>());
        Assert.Equal((supported, -0.015), (settlement.Node.Id, settlement.Uz));
        Assert.Contains("1 nó(s) sem apoio", _s.Vm.Tools.Message);
        Assert.Equal(before + 2, Case(Active).Loads.Count);

        // Temperatura positiva aquece, mesmo com o sentido padrão "para baixo" guardado.
        _s.Vm.Registry.Run("loads.member");
        o.LoadType = MemberLoadType.Temperature;
        o.LoadValue = 20;
        Assert.Equal(20, Assert.IsType<MemberTemperatureLoad>(o.LoadSpec.Build(d.Members.Values.First())).Uniform);
        o.LoadValue = -20;
        Assert.Equal(-20, Assert.IsType<MemberTemperatureLoad>(o.LoadSpec.Build(d.Members.Values.First())).Uniform);
    }

    [Fact]
    public async Task Inspector_lists_deletes_and_copies_the_loads_of_the_selection()
    {
        await _s.Vm.OpenExampleAsync();
        var d = _s.Vm.Session.Document;
        var g = Active;
        var member = d.LoadCases.Single(c => c.Key == g).Loads.Select(l => l switch
        {
            MemberUniformLoad u => u.Member.Id,
            MemberDistributedLoad t => t.Member.Id,
            _ => 0,
        }).First(id => id > 0);
        var p = _s.Vm.Dock.Properties;
        _s.Vm.Interaction.Selection = SelectionSet.Of(members: [member]);
        Assert.True(p.HasSelectionLoads);
        var count = p.SelectionLoads.Count;
        Assert.Contains(p.SelectionLoads, r => r.Text.StartsWith($"Barra {member} · ", StringComparison.Ordinal));

        // Copiar para outro caso.
        var target = p.CopyTarget!;
        var targetBefore = Case(target.Value).Loads.Count;
        var inActive = p.SelectionLoads.Count(r => r.Ref.CaseKey == g);
        p.CopyLoadsCommand.Execute(null);
        Assert.Equal(targetBefore + inActive, Case(target.Value).Loads.Count);
        Assert.Equal(count + inActive, p.SelectionLoads.Count);
        Assert.StartsWith($"{inActive} carga(s) copiada(s)", p.LoadsMessage, StringComparison.Ordinal);

        // Apagar uma pela lista, depois as do caso ativo, depois todas.
        p.SelectionLoads.First(r => r.Ref.CaseKey == target.Value).DeleteCommand.Execute(null);
        Assert.Equal(count + inActive - 1, p.SelectionLoads.Count);
        p.DeleteActiveCaseLoadsCommand.Execute(null);
        Assert.DoesNotContain(p.SelectionLoads, r => r.Ref.CaseKey == g);
        p.DeleteAllLoadsCommand.Execute(null);
        Assert.False(p.HasSelectionLoads);
        _s.Vm.Registry.Run("edit.undo");
        Assert.True(p.HasSelectionLoads);
    }

    [Fact]
    public async Task Case_manager_duplicates_and_edits_the_description()
    {
        await _s.Vm.OpenExampleAsync();
        _s.Vm.Registry.Run("loads.manager");
        var m = _s.Vm.LoadCases!;
        var original = m.Selected!;
        m.Editor!.Description = "  telhas e terças  ";
        Assert.Equal("telhas e terças", _s.Vm.Session.Document.LoadCases.Single(c => c.Key == original.Key).Description);

        var count = _s.Vm.Session.Document.LoadCases.Count;
        m.DuplicateCommand.Execute(null);
        Assert.Equal(count + 1, _s.Vm.Session.Document.LoadCases.Count);
        Assert.Equal($"{original.Name} (cópia)", m.Selected!.Name);
        Assert.Equal(original.Loads, m.Selected.Loads);
        Assert.Equal(m.Selected.Key, _s.Vm.ActiveCaseKey);
        Assert.Equal("telhas e terças", m.Editor!.Description);
    }
}
