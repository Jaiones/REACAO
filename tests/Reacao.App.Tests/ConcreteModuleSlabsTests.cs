using Reacao.App.Modules.Concreto;
using Reacao.Core.Model;
using Reacao.Editor.Editing;
using Xunit;

namespace Reacao.App.Tests;

// Aba Lajes do módulo Concreto no exemplo completo (laje maciça de 12 cm em C30 do mezanino): As necessária pelas
// cascas (contas de SlabChecks, conferidas em Reacao.Editor.Tests), malhas automáticas de SlabDetailing (conferidas em
// SlabDetailingTests) e malha digitada gravada no arquivo (formato 34).
public sealed class ConcreteModuleSlabsTests : IDisposable
{
    private readonly Shell _s = new();

    public void Dispose() => _s.Dispose();

    [Fact]
    public async Task Slab_tab_shows_meshes_and_saves_edited_layer()
    {
        await _s.Vm.OpenExampleAsync(Reacao.App.ViewModels.MainWindowViewModel.FullExample);
        _s.Vm.RunAnalysisNow();
        Assert.True(_s.Vm.Registry.Run("criteria.concrete"));
        var vm = _s.Vm.ConcreteModule!;

        vm.TabIndex = ConcreteModuleViewModel.SlabsTab; // só calcula com a aba à vista
        var slab = Assert.Single(vm.Slabs);
        Assert.Equal(slab, vm.SelectedSlab);
        Assert.NotEmpty(vm.SlabRequiredText);
        Assert.NotEmpty(vm.SlabBottomXDiameter);
        Assert.NotEmpty(vm.SlabChecks);
        Assert.NotEmpty(vm.SlabSummary);

        vm.SlabBottomXDiameter = "10";
        vm.SlabBottomXSpacing = "15";
        vm.ApplySlabBarsCommand.Execute(null);
        Assert.Equal(new SlabBars(0.010, 0.15), ReinforcementEdits.OfSlab(_s.Vm.Session.Document, slab.Id)!.BottomX);
        Assert.Equal("10", vm.SlabBottomXDiameter);
        Assert.Equal("15", vm.SlabBottomXSpacing);

        vm.SlabBottomYDiameter = "8";
        vm.SlabBottomYSpacing = "";
        vm.ApplySlabBarsCommand.Execute(null);
        Assert.NotEmpty(vm.SlabMessage); // camada pela metade é recusada

        vm.AutoSlabBarsCommand.Execute(null);
        Assert.Null(ReinforcementEdits.OfSlab(_s.Vm.Session.Document, slab.Id));
    }
}
