using Reacao.Editor.Editing;
using Xunit;

namespace Reacao.App.Tests;

// Diagramas só nas barras selecionadas (havendo seleção) e rótulos de resultado sem sobreposição.
public sealed class DiagramSelectionTests : IDisposable
{
    private readonly Shell _s = new();

    public void Dispose() => _s.Dispose();

    [Fact]
    public async Task Selection_limits_the_diagrams_and_labels_do_not_overlap()
    {
        await _s.Vm.OpenExampleAsync();
        _s.Vm.RunAnalysisNow();
        _s.Vm.Registry.Run("results.diagrams");
        var all = _s.Vm.Views[0].BuildFrame(1000, 700);
        var members = all.DiagramFills.Select(f => f.MemberId).Distinct().ToList();
        Assert.True(members.Count > 2);

        _s.Vm.Interaction.Selection = SelectionSet.Of(members: [members[0], members[1]]);
        var some = _s.Vm.Views[0].BuildFrame(1000, 700);
        Assert.Equal(new[] { members[0], members[1] }.Order(), some.DiagramFills.Select(f => f.MemberId).Distinct().Order());
        Assert.True(some.ResultLabels.Count <= all.ResultLabels.Count);

        _s.Vm.Interaction.Selection = SelectionSet.Empty;
        var labels = _s.Vm.Views[0].BuildFrame(1000, 700).ResultLabels;
        for (var i = 0; i < labels.Count; i++)
            for (var j = i + 1; j < labels.Count; j++)
                Assert.False(Math.Abs(labels[i].P.X - labels[j].P.X) < Reacao.Editor.Scene.FrameBuilder.LabelWidth
                    && Math.Abs(labels[i].P.Y - labels[j].P.Y) < Reacao.Editor.Scene.FrameBuilder.LabelHeight);
    }
}
