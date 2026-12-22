using Xunit;

namespace Reacao.App.Tests;

// Abas Lajes e Punção da tela "Concreto NBR 6118" no exemplo completo (laje maciça de 12 cm em C30 apoiada nas vigas do
// mezanino). As contas são de SlabChecks (conferidas em Reacao.Editor.Tests.SlabChecksTests); aqui só se confere que a
// tela mostra a laje e que a parede não entra.
public sealed class ConcreteSlabTabsTests : IDisposable
{
    private readonly Shell _s = new();

    public void Dispose() => _s.Dispose();

    [Fact]
    public async Task Concrete_screen_lists_the_mezzanine_slab()
    {
        await _s.Vm.OpenExampleAsync(Reacao.App.ViewModels.MainWindowViewModel.FullExample);
        _s.Vm.RunAnalysisNow();
        Assert.True(_s.Vm.Registry.Run("design.concrete"));
        await _s.Vm.LastOperation;

        var row = Assert.Single(_s.Vm.ConcreteChecks!.SlabRows);
        Assert.Equal("Laje do mezanino", row.Slab);
        Assert.Equal("12", row.Thickness);
        Assert.Equal("atende", row.Status);
        Assert.NotEmpty(row.AsBottom);
        // A laje apoia nas vigas: nenhum pilar sem viga no nó, então não há punção.
        Assert.Empty(_s.Vm.ConcreteChecks.PunchingRows);
        Assert.False(_s.Vm.ConcreteChecks.HasRibbed); // o exemplo não tem nervurada
    }
}
