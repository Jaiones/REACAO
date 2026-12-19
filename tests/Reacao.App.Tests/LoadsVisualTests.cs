using Reacao.App.ViewModels;
using Reacao.App.ViewModels.Panes;
using Reacao.Core.Model;
using Reacao.Editor.Editing;
using Xunit;

namespace Reacao.App.Tests;

// Itens 15, 17, 18 e 20 da avaliação: janela visual de carga, cores dos casos e gerenciador de casos.
public sealed class LoadsVisualTests : IDisposable
{
    private readonly Shell _s = new();

    public void Dispose() => _s.Dispose();

    private ToolOptions O => _s.Vm.Tools.Options;

    [Fact]
    public async Task Member_load_window_picks_type_axes_and_direction_by_buttons()
    {
        await _s.Vm.OpenExampleAsync();
        _s.Vm.StartTool(ToolMode.MemberLoad);
        Assert.Equal(8, O.LoadTypeTiles.Count); // com o alongamento imposto (ADR 0028), momento distribuído e gradiente (5.4c)
        Assert.Equal(6, O.DirectionTiles.Count);
        Assert.True(O.DirectionTiles.Single(t => t.Label == "−Z").IsSelected); // gravidade é o padrão

        O.PickLoadTileCommand.Execute(O.LoadTypeTiles.Single(t => Equals(t.Value, MemberLoadType.Trapezoidal)));
        Assert.True(O.IsTrapezoidal);
        O.PickAxesCommand.Execute("local");
        Assert.Equal("+y", O.DirectionTiles[2].Label);
        O.PickLoadTileCommand.Execute(O.DirectionTiles.Single(t => t.Label == "+y"));
        O.LoadValue = 1;
        O.LoadEndValue = 3;
        O.LoadStart = 0;
        O.LoadEnd = 0.5;

        var key = _s.Vm.ActiveCaseKey!.Value;
        var count = _s.Vm.Session.Document.LoadCases.First(c => c.Key == key).Loads.Count;
        _s.Vm.Tools.Pick(SelectionSet.Of(members: [_s.Vm.Session.Document.Members.Keys.First()]));
        var added = Assert.IsType<MemberDistributedLoad>(_s.Vm.Session.Document.LoadCases.First(c => c.Key == key).Loads[count]);
        Assert.Equal(LoadDirection.LocalY, added.Direction);
        Assert.Equal(1, added.StartValue);
        Assert.Equal(3, added.EndValue);

        // A cor e o nome do caso ativo aparecem na janela.
        Assert.NotNull(_s.Vm.Dock.Properties.LoadBrush);
        Assert.StartsWith("Caso ativo: ", _s.Vm.Dock.Properties.ActiveCaseText, StringComparison.Ordinal);
        Assert.Equal(CasePalette.Of(0), _s.Vm.Display.ActiveCaseColor);
    }

    [Fact]
    public async Task Case_manager_creates_cases_with_their_nature_and_makes_them_active()
    {
        await _s.Vm.OpenExampleAsync();
        _s.Vm.Registry.Run("loads.manager");
        var m = _s.Vm.LoadCases!;
        Assert.Contains(m, _s.Vm.Dock.Views!.VisibleDockables!);
        var before = m.Cases.Count;
        Assert.All(m.Cases, c => Assert.StartsWith("#FF", c.Swatch, StringComparison.Ordinal));

        m.Add(m.NewCase.Single(t => t.Nature == LoadNature.Wind));
        Assert.Equal(before + 1, m.Cases.Count);
        var wind = _s.Vm.Session.Document.LoadCases[^1];
        Assert.Equal(LoadNature.Wind, wind.Nature);
        Assert.StartsWith("V", wind.Name, StringComparison.Ordinal);
        Assert.Equal(wind.Key, _s.Vm.ActiveCaseKey); // já fica ativo para lançar as cargas
        Assert.Equal(wind.Key, m.Selected!.Key);
        Assert.True(m.Natures.Single(t => t.Nature == LoadNature.Wind).IsSelected);
        Assert.Contains("NBR 6123", m.NatureHelp);

        // Trocar a natureza pelos botões.
        m.SetNature(m.Natures.Single(t => t.Nature == LoadNature.Variable));
        Assert.Equal(LoadNature.Variable, _s.Vm.Session.Document.LoadCases[^1].Nature);

        // A lista de casos do painel Projeto mostra a cor de cada caso.
        _s.Vm.Dock.Project.SelectSegmentCommand.Execute(_s.Vm.Dock.Project.Segments[2]);
        Assert.Contains(_s.Vm.Dock.Project.Sections[0].Items, i => i.HasSwatch);

        m.Delete();
        Assert.Equal(before, _s.Vm.Session.Document.LoadCases.Count);
    }
}
