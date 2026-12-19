using Reacao.App.ViewModels.Panes;
using Xunit;

namespace Reacao.App.Tests;

/// <summary>Aba Configuração › Análise: P-Delta das combinações, a tolerância (formato 7) e o máximo de
/// iterações (formato 13, roadmap 4.3b) e as divisões por barra (4.3c), gravados no arquivo.</summary>
public sealed class PDeltaSettingsTests : IDisposable
{
    private readonly Shell _s = new();

    public void Dispose() => _s.Dispose();

    [Fact]
    public async Task PDelta_switch_and_tolerance_are_edited_with_undo_and_saved()
    {
        await _s.Vm.OpenExampleAsync();
        _s.Vm.Registry.Run("criteria.analysis");
        var criteria = _s.Vm.Criteria!;
        var on = criteria.AnalysisFields.OfType<ChoiceField>().Single(f => f.Label == "Combinações com P-Delta");
        on.Selected = on.Items.Single(i => Equals(i.Value, true));
        Assert.True(_s.Vm.Session.Document.Analysis.PDelta.Enabled);

        var tol = criteria.AnalysisFields.OfType<TextField>().Single(f => f.Label == "Tolerância do esforço normal");
        tol.Text = "0";
        tol.CommitCommand.Execute(null);
        Assert.NotEmpty(tol.Error);
        Assert.Equal(1e-9, _s.Vm.Session.Document.Analysis.PDelta.Tolerance);
        tol = criteria.AnalysisFields.OfType<TextField>().Single(f => f.Label == "Tolerância do esforço normal");
        tol.Text = "1E-6";
        tol.CommitCommand.Execute(null);
        Assert.Equal(1e-6, _s.Vm.Session.Document.Analysis.PDelta.Tolerance);

        var iter = criteria.AnalysisFields.OfType<TextField>().Single(f => f.Label == "Máximo de iterações");
        Assert.Equal("50", iter.Text);
        iter.Text = "0";
        iter.CommitCommand.Execute(null);
        Assert.NotEmpty(iter.Error);
        Assert.Equal(50, _s.Vm.Session.Document.Analysis.PDelta.MaxIterations);
        iter = criteria.AnalysisFields.OfType<TextField>().Single(f => f.Label == "Máximo de iterações");
        iter.Text = "20";
        iter.CommitCommand.Execute(null);
        Assert.Equal(20, _s.Vm.Session.Document.Analysis.PDelta.MaxIterations);

        // Divisões por barra (4.3c): 1 a 100, gravadas no arquivo.
        var div = criteria.AnalysisFields.OfType<TextField>().Single(f => f.Label.StartsWith("Divisões por barra"));
        Assert.Equal("1", div.Text);
        div.Text = "101";
        div.CommitCommand.Execute(null);
        Assert.NotEmpty(div.Error);
        div = criteria.AnalysisFields.OfType<TextField>().Single(f => f.Label.StartsWith("Divisões por barra"));
        div.Text = "4";
        div.CommitCommand.Execute(null);
        Assert.Equal(4, _s.Vm.Session.Document.Analysis.MemberDivisions);

        var json = Reacao.Core.IO.ModelFile.ToJson(Reacao.Editor.Document.ModelBridge.ToModel(_s.Vm.Session.Document));
        var back = Reacao.Core.IO.ModelFile.FromJson(json).Analysis.PDelta;
        Assert.Equal((true, 1e-6, 20), (back.Enabled, back.Tolerance, back.MaxIterations));
        Assert.Equal(4, Reacao.Core.IO.ModelFile.FromJson(json).Analysis.MemberDivisions);

        _s.Vm.Registry.Run("edit.undo");
        Assert.Equal(1, _s.Vm.Session.Document.Analysis.MemberDivisions);
        _s.Vm.Registry.Run("edit.undo");
        Assert.Equal(50, _s.Vm.Session.Document.Analysis.PDelta.MaxIterations);
        _s.Vm.Registry.Run("edit.undo");
        _s.Vm.Registry.Run("edit.undo");
        Assert.False(_s.Vm.Session.Document.Analysis.PDelta.Enabled);
    }
}
