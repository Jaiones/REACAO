using Reacao.App.Modules.Fundacoes;
using Reacao.Core.IO;
using Reacao.Core.Model;
using Reacao.Editor.Editing;
using Xunit;

namespace Reacao.App.Tests;

// Ajuste das sapatas na janela de Fundações: as contas são as de FoundationDesigner.Resize (testadas na frente Concreto);
// aqui só a ligação da tela: propõe sem gravar, grava ao aplicar e desfaz num passo.
public sealed class FootingResizeScreenTests : IDisposable
{
    private readonly Shell _s = new();

    public void Dispose() => _s.Dispose();

    [Fact]
    public void Undersized_footing_is_proposed_bigger_and_saved_only_on_apply()
    {
        var m = new StructuralModel();
        var steel = new Material("S", 200e6, 0.3, 78.5);
        var n1 = m.AddNode(1, 0, 0, 0);
        var n2 = m.AddNode(2, 0, 0, 3);
        var s = new Section("P", 0.01, 1e-4, 1e-4, 1e-6);
        m.AddMember(new Member(1, n1, n2, s, steel));
        m.AddSupport(new Support(n1, [true, true, true, true, true, true]));
        var g = new LoadCase("G");
        g.Add(new NodalLoad(n2, 0, 0, -300));
        m.AddLoadCase(g);
        m.AddCombination("ELS", (g, 1.0));
        m.AddCombination("ELU", (g, 1.4));
        _s.Vm.Session.OpenJson(ModelFile.ToJson(m));
        // 300 kN em 0,8 × 0,8 m dá ~470 kPa no solo, contra 200 kPa admissíveis.
        var small = new Foundation(1, FoundationKind.Footing, [new(1, 0.2, 0.2)], 0.8, 0.8, 0.4, 0.05, 25_000) { SoilPressure = 200 };
        Assert.True(_s.Vm.Session.History.Execute(FoundationEdits.Set(small)));
        Assert.True(_s.Vm.Registry.Run("model.foundations"));
        var f = _s.Vm.Foundations!;

        f.ResizeCommand.Execute(null);
        Assert.Equal(_s.L["foundations.error.noResults"], f.Error);
        _s.Vm.RunAnalysisNow();
        f.ResizeCommand.Execute(null);
        Assert.Equal("", f.Error);
        var row = Assert.Single(f.Resizes);
        Assert.True(row.Ok, row.Text);
        Assert.StartsWith("Sapata 1: 0,8 × 0,8 × 0,4 m → ", row.Text, StringComparison.Ordinal);
        Assert.Equal(0.8, _s.Vm.Session.Document.Foundations[0].A); // ainda nada gravado

        Assert.True(f.CanApplyResize);
        f.ApplyResizeCommand.Execute(null);
        var after = _s.Vm.Session.Document.Foundations[0];
        Assert.True(after.A * after.B >= 300 / 200.0, $"{after.A} × {after.B}");
        Assert.Empty(f.Resizes);

        _s.Vm.Registry.Run("edit.undo");
        Assert.Equal(0.8, _s.Vm.Session.Document.Foundations[0].A);
    }
}
