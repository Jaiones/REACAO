using Avalonia.Headless.XUnit;
using Reacao.App.ViewModels.Panes;
using Reacao.Core.Model;
using Xunit;

namespace Reacao.App.Tests;

// Pedido do coordenador (02/01/2027): toda pendência tem de aparecer também no 3D. As barras ganhavam cor pela
// verificação; as lajes ficavam com a cor do concreto, e a laje com pendência só aparecia no memorial e no resumo.
public sealed class SlabColors3DTests : IDisposable
{
    private readonly Shell _s = new();

    public void Dispose() => _s.Dispose();

    [AvaloniaTheory]
    [InlineData(false)]
    [InlineData(true)]
    public async Task Slab_takes_the_color_of_its_check_in_the_3D(bool service)
    {
        var model = ResultsCoherenceAllScreensTests.FlatSlab();
        if (service)
        {
            // Com as combinações de serviço, flecha e fissuras verificadas: a laje atende.
            var g = model.LoadCases.Single();
            model.AddCombination(new LoadCombination("QP", [(g, 1.0)]) { Kind = CombinationKind.ServiceQuasiPermanent });
            model.AddCombination(new LoadCombination("FREQ", [(g, 1.0)]) { Kind = CombinationKind.ServiceFrequent });
        }

        _s.Vm.Session.OpenJson(Reacao.Core.IO.ModelFile.ToJson(model));
        _s.Vm.RunAnalysisNow();
        Assert.True(_s.Vm.Registry.Run("design.concrete"));
        await _s.Vm.LastOperation;

        var colors = _s.Vm.Display.PlateColorOverride;
        Assert.NotNull(colors);
        Assert.Equal(service ? MemberChecksViewModel.Bands[0] : MemberChecksViewModel.Pending, colors[1]);

        // Fechar a faixa devolve a cor normal.
        _s.Vm.ConcreteChecks!.ClearColorsCommand.Execute(null);
        Assert.Null(_s.Vm.Display.PlateColorOverride);
    }
}
