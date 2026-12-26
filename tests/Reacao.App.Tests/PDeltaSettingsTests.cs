using Reacao.Catalogs;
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
        Assert.Equal(1e-6, _s.Vm.Session.Document.Analysis.PDelta.Tolerance);
        tol = criteria.AnalysisFields.OfType<TextField>().Single(f => f.Label == "Tolerância do esforço normal");
        tol.Text = "1E-4";
        tol.CommitCommand.Execute(null);
        Assert.Equal(1e-4, _s.Vm.Session.Document.Analysis.PDelta.Tolerance);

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
        Assert.Equal((true, 1e-4, 20), (back.Enabled, back.Tolerance, back.MaxIterations));
        Assert.Equal(4, Reacao.Core.IO.ModelFile.FromJson(json).Analysis.MemberDivisions);

        _s.Vm.Registry.Run("edit.undo");
        Assert.Equal(1, _s.Vm.Session.Document.Analysis.MemberDivisions);
        _s.Vm.Registry.Run("edit.undo");
        Assert.Equal(50, _s.Vm.Session.Document.Analysis.PDelta.MaxIterations);
        _s.Vm.Registry.Run("edit.undo");
        _s.Vm.Registry.Run("edit.undo");
        Assert.False(_s.Vm.Session.Document.Analysis.PDelta.Enabled);
    }

    // Rigidez geométrica única (#1312 do Motor): caixa desligada por padrão, com a explicação ao lado; ligada, o cálculo
    // diz na mensagem que o P-Delta foi aproximado (ou mostra o aviso de compressão inteiro).
    [Fact]
    public async Task Single_geometric_stiffness_box_is_off_by_default_and_the_run_says_it_was_used()
    {
        // Pórtico simples sem barra de um só sentido (a rigidez única só vale aí), com carga vertical e horizontal.
        var model = new Reacao.Core.Model.StructuralModel();
        var steel = Reacao.Catalogs.Materials.SteelGrades.MR250.ToCoreMaterial();
        var sec = new Reacao.Core.Model.Section("CS 300 x 62", 0.006, 1e-4, 1e-5, 1e-7);
        var a = model.AddNode(1, 0, 0, 0);
        var b = model.AddNode(2, 0, 0, 4);
        var c = model.AddNode(3, 6, 0, 4);
        var d = model.AddNode(4, 6, 0, 0);
        model.AddMember(new Reacao.Core.Model.Member(1, a, b, sec, steel));
        var beam = new Reacao.Core.Model.Member(2, b, c, sec, steel);
        model.AddMember(beam);
        model.AddMember(new Reacao.Core.Model.Member(3, d, c, sec, steel));
        model.AddSupport(new Reacao.Core.Model.Support(a, [true, true, true, true, true, true]));
        model.AddSupport(new Reacao.Core.Model.Support(d, [true, true, true, true, true, true]));
        var g = new Reacao.Core.Model.LoadCase("G");
        g.Add(new Reacao.Core.Model.MemberUniformLoad(beam, Reacao.Core.Model.LoadDirection.GlobalZ, -20));
        var w = new Reacao.Core.Model.LoadCase("W");
        w.Add(new Reacao.Core.Model.NodalLoad(b, 10, 0, 0, 0, 0, 0));
        model.AddLoadCase(g);
        model.AddLoadCase(w);
        model.AddCombination("ELU1", (g, 1.4), (w, 0.84));
        model.AddCombination("ELU2", (g, 1.0), (w, 1.4));
        _s.Vm.Session.OpenJson(Reacao.Core.IO.ModelFile.ToJson(model));
        _s.Vm.Registry.Run("criteria.analysis");
        var criteria = _s.Vm.Criteria!;
        var single = criteria.AnalysisFields.OfType<ChoiceField>().Single(f => f.Label == "Rigidez geométrica");
        Assert.Equal(false, single.Selected!.Value);
        Assert.Contains(criteria.AnalysisFields.OfType<ReadOnlyField>(), f => f.Value.Contains("4 a 5 vezes mais rápido", StringComparison.Ordinal));

        single.Selected = single.Items.Single(i => Equals(i.Value, true));
        Assert.True(_s.Vm.Session.Document.Analysis.PDelta.SingleGeometricStiffness);

        await _s.Vm.RunAnalysisAsync(secondOrder: true);
        Assert.True(_s.Vm.LastResults!.SecondOrder);
        Assert.True(_s.Vm.Message.Contains("rigidez geométrica única", StringComparison.Ordinal)
            || _s.Vm.Message.Contains("Atenção, P-Delta com rigidez única:", StringComparison.Ordinal),
            _s.Vm.Message + " | " + string.Join(" / ", _s.Vm.LastResults.Messages.Select(m => m.Code + ": " + m.Text)));

        _s.Vm.Registry.Run("edit.undo");
        Assert.False(_s.Vm.Session.Document.Analysis.PDelta.SingleGeometricStiffness);
    }
}
