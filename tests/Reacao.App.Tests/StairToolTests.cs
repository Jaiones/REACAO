using Reacao.App.ViewModels;
using Reacao.App.ViewModels.Panes;
using Reacao.Core.Model;
using Reacao.Editor.Editing;
using Reacao.Editor.Scene;
using Xunit;

namespace Reacao.App.Tests;

/// <summary>Ferramenta Escada: cliques, prévia, seleção com as medidas nas Propriedades e a edição delas.</summary>
public sealed class StairToolTests : IDisposable
{
    private readonly Shell _s = new();

    public void Dispose() => _s.Dispose();

    [Fact]
    public async Task Clicks_launch_the_stair_and_the_properties_edit_it()
    {
        await _s.Vm.OpenExampleAsync();
        Assert.True(_s.Vm.Registry.Run("model.stair"));
        var t = _s.Vm.Tools;
        t.Options.StairRise = 2.8;
        var plane = WorkPlane.Horizontal(0);
        Assert.Equal(_s.L["tool.stair.prompt0"], _s.Vm.Interaction.Prompt);
        Assert.True(t.Point(new Vec3(20, 0, 0), plane));
        Assert.Equal(16, Assert.Single(_s.Vm.Interaction.StairPreview!(new Vec3(20, 4.2, 0))).Risers); // prévia sem gravar
        Assert.Empty(_s.Vm.Session.Document.Stairs);
        Assert.True(t.Point(new Vec3(20, 4.2, 0), plane));

        var stair = Assert.Single(_s.Vm.Session.Document.Stairs);
        Assert.Contains("ATENÇÃO", t.Message, StringComparison.Ordinal); // nada embaixo dos apoios
        Assert.Equal([stair.Id], _s.Vm.Interaction.Selection.Stairs);

        // Em U: três cliques, dois lances num passo só.
        t.Options.PickStairCommand.Execute(t.Options.StairTiles.Single(x => (StairShape)x.Value == StairShape.U));
        Assert.True(t.Point(new Vec3(30, 0, 0), plane));
        Assert.True(t.Point(new Vec3(30, 4, 0), plane));
        Assert.Equal(_s.L["tool.stair.prompt2"], _s.Vm.Interaction.Prompt);
        Assert.True(t.Point(new Vec3(31.2, 0, 0), plane));
        Assert.Equal(3, _s.Vm.Session.Document.Stairs.Count);
        _s.Vm.Session.History.Undo();
        Assert.Single(_s.Vm.Session.Document.Stairs);

        // Blondel: 17,5 e 28 dão 63 cm; com piso de 35 o painel avisa na hora.
        Assert.Equal("", t.Options.StairStepWarning);
        t.Options.StairTread = 35;
        Assert.Contains("70", t.Options.StairStepWarning, StringComparison.Ordinal);
        t.Options.StairTread = 28;

        t.Escape();
        _s.Vm.Interaction.Selection = SelectionSet.Of(stairs: [stair.Id]);
        TextField Field(string key) => _s.Vm.Dock.Properties.Fields.OfType<TextField>().Single(f => f.Label == _s.L[key]);
        var width = Field("stairTool.width");
        width.Text = "1,5";
        width.CommitCommand.Execute(null);
        Assert.Equal(1.5, _s.Vm.Session.Document.Stairs[0].Width);
        // 16 espelhos em 2,8 m e 4,2 m: 17,5 × 28. Com 12, 23,3 × 38,2: avisa e sugere os 16 de volta.
        Assert.Empty(_s.Vm.Dock.Properties.Fields.OfType<WarningField>());
        var risers = Field("properties.stair.risers");
        risers.Text = "12";
        risers.CommitCommand.Execute(null);
        Assert.Contains("16", Assert.Single(_s.Vm.Dock.Properties.Fields.OfType<WarningField>()).Text, StringComparison.Ordinal);
        var landing = Field("properties.stair.end");
        landing.Text = "9"; // maior que o vão: não muda
        landing.CommitCommand.Execute(null);
        Assert.Equal(0, _s.Vm.Session.Document.Stairs[0].EndLanding);
    }
}
