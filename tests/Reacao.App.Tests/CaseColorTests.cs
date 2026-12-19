using Reacao.Core.IO;
using Reacao.Editor.Document;
using Reacao.Editor.Editing;
using Xunit;

namespace Reacao.App.Tests;

// Cor livre por caso de carga (formato 17): na tela dos casos, nas setas do caso ativo e no painel Projeto.
public sealed class CaseColorTests : IDisposable
{
    private readonly Shell _s = new();

    public void Dispose() => _s.Dispose();

    [Fact]
    public async Task Free_case_colour_reaches_arrows_lists_and_file()
    {
        await _s.Vm.OpenExampleAsync();
        _s.Vm.Registry.Run("loads.manager");
        var m = _s.Vm.LoadCases!;
        var key = _s.Vm.ActiveCaseKey!.Value;
        m.Selected = m.Cases.Single(c => c.Key == key);
        var i = _s.Vm.Session.Document.LoadCases.FindIndex(c => c.Key == key);

        m.Editor!.Color = "#12ab34";
        var entry = _s.Vm.Session.Document.LoadCases[i];
        Assert.Equal("#12AB34", entry.Color);
        Assert.Equal(0xFF12AB34u, _s.Vm.Display.ActiveCaseColor);
        Assert.Equal("#FF12AB34", m.Cases.Single(c => c.Key == key).Swatch);
        _s.Vm.Dock.Project.SelectSegmentCommand.Execute(_s.Vm.Dock.Project.Segments[2]);
        Assert.Contains(_s.Vm.Dock.Project.Sections[0].Items, x => x.Swatch == "#FF12AB34");
        var back = ModelFile.FromJson(ModelFile.ToJson(ModelBridge.ToModel(_s.Vm.Session.Document)));
        Assert.Equal("#12AB34", back.LoadCases.Single(c => c.Name == entry.Name).Color);

        m.Editor!.Color = "verde"; // não é cor: nada muda
        Assert.Equal("#12AB34", _s.Vm.Session.Document.LoadCases[i].Color);
        m.Editor!.Color = "";
        Assert.Null(_s.Vm.Session.Document.LoadCases[i].Color);
        Assert.Equal(CasePalette.Of(i), _s.Vm.Display.ActiveCaseColor);
    }
}
