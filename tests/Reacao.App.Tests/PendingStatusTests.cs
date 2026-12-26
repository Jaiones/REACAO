using Reacao.App.ViewModels.Panes;
using Reacao.Catalogs;
using Reacao.Catalogs.Materials;
using Reacao.Catalogs.Profiles;
using Reacao.Core.IO;
using Reacao.Core.Model;
using Xunit;

namespace Reacao.App.Tests;

// Tirante W 200 x 15,0 tracionado com 100 kN sem ligação gravada: a área líquida fica igual à bruta (nota TRACAO_SEM_FUROS),
// então a barra "atende com pendência", em laranja no 3D, e o resumo de pendências aparece em cima da lista.
public sealed class PendingStatusTests : IDisposable
{
    private readonly Shell _s = new();

    public void Dispose() => _s.Dispose();

    [Fact]
    public async Task Tie_without_connection_passes_with_pending_items()
    {
        var profile = ProfileCatalogs.Gerdau.TryFind("W 200 x 15,0", out var p) ? p : throw new InvalidOperationException();
        var m = new StructuralModel();
        var a = m.AddNode(1, 0, 0, 0);
        var b = m.AddNode(2, 3, 0, 0);
        m.AddMember(new Member(1, a, b, profile.ToCoreSection(), SteelGrades.A572Grade50.ToCoreMaterial()));
        m.AddSupport(Support.Fixed(a));
        var q = new LoadCase("Q");
        q.Add(new NodalLoad(b, Fx: 100));
        m.AddLoadCase(q);
        m.AddCombination("ELU", (q, 1.0));
        _s.Vm.Session.OpenJson(ModelFile.ToJson(m));
        _s.Vm.RunAnalysisNow();
        Assert.True(_s.Vm.Registry.Run("design.steel"));
        await _s.Vm.LastOperation;

        var checks = _s.Vm.MemberChecks!;
        var row = Assert.Single(checks.Rows);
        Assert.Equal(_s.L["checks.status.Pending"], row.Status);
        Assert.Equal(MemberChecksViewModel.Pending, checks.Colors![1]);
        Assert.Contains(_s.L.Format("pend.pendingWhich", 1, "", "").Split(" (")[0], checks.Pendencies, StringComparison.Ordinal);
        // O apoio sem fundação entra pela mesma lista do assistente (DesignCoverage).
        Assert.Contains("1 apoio(s) sem fundação gravada", checks.Pendencies, StringComparison.Ordinal);
    }
}
