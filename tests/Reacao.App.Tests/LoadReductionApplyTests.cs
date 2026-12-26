using Reacao.Core.IO;
using Reacao.Core.Model;
using Xunit;

namespace Reacao.App.Tests;

// Redução da NBR 6120 no dimensionamento (Motor, Analysis.LoadReduction): a caixa da tela grava a opção no projeto, com
// desfazer, e o aviso troca de "só consulta" para o que ela muda.
public sealed class LoadReductionApplyTests : IDisposable
{
    private readonly Shell _s = new();

    public void Dispose() => _s.Dispose();

    [Fact]
    public void Checkbox_records_the_option_and_changes_the_notice()
    {
        var m = new StructuralModel();
        var steel = new Material("aço", 200e6, 0, 77e6);
        var s = new Section("P", 1e-2, 1e-4, 1e-4, 1e-6);
        for (var k = 0; k <= 2; k++)
            m.AddNode(k + 1, 0, 0, 3 * k);
        for (var k = 0; k < 2; k++)
            m.AddMember(new Member(k + 1, m.GetNode(k + 1), m.GetNode(k + 2), s, steel));
        m.AddSupport(new Support(m.GetNode(1), [true, true, true, true, true, true]));
        var q = new LoadCase("Q");
        q.Add(new NodalLoad(m.GetNode(3), Fz: -100));
        m.AddLoadCase(q);
        _s.Vm.Session.OpenJson(ModelFile.ToJson(m));
        _s.Vm.RunAnalysisNow();
        Assert.True(_s.Vm.Registry.Run("results.loadReduction"));
        var r = _s.Vm.LoadReduction!;
        Assert.False(r.Applied);
        Assert.StartsWith("Só consulta", r.Notice, StringComparison.Ordinal);

        r.Applied = true;

        Assert.True(_s.Vm.Session.Document.Analysis.LoadReduction);
        Assert.StartsWith("Aplicada", r.Notice, StringComparison.Ordinal);
        _s.Vm.Session.History.Undo();
        Assert.False(_s.Vm.Session.Document.Analysis.LoadReduction);
    }
}
