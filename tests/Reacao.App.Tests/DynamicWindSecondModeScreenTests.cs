using Reacao.Core.Model;
using Xunit;

namespace Reacao.App.Tests;

// Tela do vento dinâmico com o 2º modo (NBR 6123:2023, 9.4 e 9.4.4): a torre de DynamicWindSecondModeTests (30 t por
// pavimento) grava os casos do 1º e do 2º modo num passo só, e o resumo avisa que a combinação é dos efeitos, pela RSS.
public sealed class DynamicWindSecondModeScreenTests : IDisposable
{
    private readonly Shell _s = new();

    public void Dispose() => _s.Dispose();

    [Fact]
    public async Task Both_mode_cases_are_saved_and_the_srss_note_shows()
    {
        _s.Vm.Session.OpenJson(DynamicWindScreenTests.Tower(10, 30));
        Assert.True(_s.Vm.Registry.Run("loads.dynamicWind"));
        var vm = _s.Vm.DynamicWind!;
        vm.Width = "10";
        vm.Type = vm.Types.First(t => t.Value >= 0.01);

        await vm.ComputeAsync();
        vm.SaveCommand.Execute(null);

        var saved = _s.Vm.Session.Document.LoadCases.Where(c => c.Nature == LoadNature.Wind).ToList();
        Assert.Equal(2, saved.Count);
        Assert.Contains(saved, c => c.Name.Contains("2º modo", StringComparison.Ordinal));
        Assert.Contains("raiz da soma dos quadrados", vm.Summary, StringComparison.Ordinal);
        _s.Vm.Session.History.Undo();
        Assert.DoesNotContain(_s.Vm.Session.Document.LoadCases, c => c.Nature == LoadNature.Wind);
    }
}
