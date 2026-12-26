using Reacao.Core.Model;
using Reacao.Editor.Editing;
using Xunit;

namespace Reacao.App.Tests;

/// <summary>Vento direto nas barras (Seção 8 da NBR 6123, MemberWindLoads da frente Vento) pela tela de cálculos do vento.</summary>
public sealed class MemberWindScreenTests : IDisposable
{
    private readonly Shell _s = new();

    public void Dispose() => _s.Dispose();

    [Fact]
    public async Task Isolated_bars_get_one_wind_case_per_direction_in_their_own_alternative_group()
    {
        // Pórtico do gerador: seções do catálogo, com as dimensões que a área de sombra pede.
        _s.Vm.Registry.Run("file.new");
        _s.Vm.Registry.Run("model.generators");
        Assert.True(_s.Vm.Generators!.Generate());
        await Task.CompletedTask;
        Assert.True(_s.Vm.Registry.Run("loads.wind"));
        var t = _s.Vm.Wind!.Tools;

        // Sem vento gravado e sem barras escolhidas, a tela diz o que falta.
        t.GenerateMemberWindCommand.Execute(null);
        Assert.Contains("vento", t.MemberWindResult, StringComparison.OrdinalIgnoreCase);
        _s.Vm.Session.History.Execute(WindEdits.Set(new WindSettings { V0 = 30, Category = "III", S3Group = 3, Cpi = [0.2, -0.3] }));
        t.GenerateMemberWindCommand.Execute(null);
        Assert.Equal("Selecione as barras no modelo antes de gerar.", t.MemberWindResult);

        var columns = _s.Vm.Session.Document.Members.Values.Where(m => m.Start.Z != m.End.Z).Select(m => m.Id).ToList();
        _s.Vm.Interaction.Selection = SelectionSet.Of(members: columns);
        t.MemberWindKind = t.MemberWindKinds.Single(k => k.Value == 3);
        t.MemberWindDirections = "0 90";
        var before = _s.Vm.Session.Document.LoadCases.Count;
        t.GenerateMemberWindCommand.Execute(null);

        var d = _s.Vm.Session.Document;
        var cases = d.LoadCases.Where(c => c.Name.StartsWith("Vento nas barras", StringComparison.Ordinal)).ToList();
        Assert.Equal(["Vento nas barras 0°", "Vento nas barras 90°"], cases.Select(c => c.Name));
        Assert.All(cases, c => Assert.Equal(LoadNature.Wind, c.Nature));
        Assert.True(cases.All(c => c.Loads.Count > 0), t.MemberWindResult);
        Assert.Equal(before + 2, d.LoadCases.Count);
        Assert.Equal(cases.Select(c => c.Key), d.LoadGroups.Single(g => g.Name == WindEdits.MemberGroupName).CaseKeys);
        Assert.Contains("área de sombra", t.MemberWindResult);

        // Gerar de novo refaz no lugar.
        t.GenerateMemberWindCommand.Execute(null);
        Assert.Equal(before + 2, _s.Vm.Session.Document.LoadCases.Count);
    }

    // Ponte (Seção 11): as forças por metro viram quatro casos nas vigas selecionadas, no grupo alternativo, com desfazer.
    [Fact]
    public void Bridge_deck_forces_become_wind_cases_on_the_selected_girders()
    {
        _s.Vm.Registry.Run("file.new");
        _s.Vm.Registry.Run("model.generators");
        Assert.True(_s.Vm.Generators!.Generate());
        Assert.True(_s.Vm.Registry.Run("loads.wind"));
        var t = _s.Vm.Wind!.Tools;
        _s.Vm.Session.History.Execute(WindEdits.Set(new WindSettings { V0 = 30, Category = "III", S3Group = 3, Cpi = [0.2, -0.3] }));
        // Vigas horizontais de uma mesma direção fazem o papel das longarinas.
        var beams = _s.Vm.Session.Document.Members.Values.Where(m => m.Start.Z == m.End.Z).ToList();
        var dir = beams.GroupBy(m => Math.Abs(m.End.X - m.Start.X) > Math.Abs(m.End.Y - m.Start.Y)).OrderByDescending(g => g.Count()).First().Select(m => m.Id).ToList();
        _s.Vm.Interaction.Selection = SelectionSet.Of(members: dir);
        var before = _s.Vm.Session.Document.LoadCases.Count;
        t.ApplyBridgeCommand.Execute(null);

        var d = _s.Vm.Session.Document;
        var cases = d.LoadCases.Where(c => c.Name.StartsWith("Vento na ponte", StringComparison.Ordinal)).ToList();
        Assert.True(cases.Count == 4, t.BridgeResult);
        Assert.All(cases, c => Assert.Equal(LoadNature.Wind, c.Nature));
        Assert.All(cases, c => Assert.StartsWith("NBR 6123, 11.3", c.Description));
        Assert.Equal(cases.Select(c => c.Key), d.LoadGroups.Single(g => g.Name == WindEdits.MemberGroupName).CaseKeys);
        Assert.Contains("4 casos lançados", t.BridgeResult);

        _s.Vm.Registry.Run("edit.undo");
        Assert.Equal(before, _s.Vm.Session.Document.LoadCases.Count);
    }

    // Acréscimo de largura ao vento (formato 45): gravado nas barras pela tela, com desfazer, e somado na carga das barras isoladas.
    [Fact]
    public void Extra_width_is_saved_on_the_members_and_raises_the_isolated_bar_load()
    {
        _s.Vm.Registry.Run("file.new");
        _s.Vm.Registry.Run("model.generators");
        Assert.True(_s.Vm.Generators!.Generate());
        Assert.True(_s.Vm.Registry.Run("loads.wind"));
        var t = _s.Vm.Wind!.Tools;
        _s.Vm.Session.History.Execute(WindEdits.Set(new WindSettings { V0 = 30, Category = "III", S3Group = 3, Cpi = [0.2, -0.3] }));
        var columns = _s.Vm.Session.Document.Members.Values.Where(m => m.Start.Z != m.End.Z).Select(m => m.Id).ToList();
        _s.Vm.Interaction.Selection = SelectionSet.Of(members: columns);
        t.MemberWindKind = t.MemberWindKinds.Single(k => k.Value == 3);
        t.MemberWindDirections = "0";
        double Total() => _s.Vm.Session.Document.LoadCases.Single(c => c.Name.StartsWith("Vento nas barras", StringComparison.Ordinal))
            .Loads.OfType<MemberUniformLoad>().Sum(l => Math.Abs(l.Value));
        t.GenerateMemberWindCommand.Execute(null);
        var before = Total();

        t.MemberExtraWidth = "100";
        t.ApplyMemberExtraWidthCommand.Execute(null);
        Assert.All(columns, id => Assert.Equal(0.1, _s.Vm.Session.Document.Members[id].WindExtraWidth, 12));
        t.GenerateMemberWindCommand.Execute(null);
        Assert.True(Total() > before * 1.05, $"{Total()} x {before}");

        _s.Vm.Registry.Run("edit.undo"); // desfaz a geração
        _s.Vm.Registry.Run("edit.undo"); // desfaz o acréscimo
        Assert.All(columns, id => Assert.Equal(0, _s.Vm.Session.Document.Members[id].WindExtraWidth));
    }
}
