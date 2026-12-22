using Reacao.App.ViewModels.Panes;
using Xunit;

namespace Reacao.App.Tests;

/// <summary>Caixa do efeito construtivo em Configuração > Motor e cálculo (AnalysisSettings.ConstructionSequence, Motor #811).</summary>
public sealed class ConstructionSequenceSettingTests : IDisposable
{
    private readonly Shell _s = new();

    public void Dispose() => _s.Dispose();

    [Fact]
    public async Task Construction_sequence_is_switched_on_with_its_help_and_undoes_in_one_step()
    {
        await _s.Vm.OpenExampleAsync();
        _s.Vm.Registry.Run("criteria.analysis");
        var c = _s.Vm.Criteria!;
        var box = c.AnalysisFields.OfType<ChoiceField>().Single(f => f.Label == "Carga permanente por etapa");
        Assert.Contains(c.AnalysisFields.OfType<ReadOnlyField>(), f => f.Value.Contains("pavimento a pavimento"));
        Assert.False(_s.Vm.Session.Document.Analysis.ConstructionSequence);

        box.Selected = box.Items.Single(i => Equals(i.Value, true));
        Assert.True(_s.Vm.Session.Document.Analysis.ConstructionSequence);

        _s.Vm.Registry.Run("edit.undo");
        Assert.False(_s.Vm.Session.Document.Analysis.ConstructionSequence);
    }
}
