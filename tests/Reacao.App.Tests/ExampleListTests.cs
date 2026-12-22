using Reacao.App.ViewModels;
using Xunit;

namespace Reacao.App.Tests;

// Exemplos da aba Arquivo (pedido do João, 19/12): cada um abre pelo menu do botão Abrir exemplo, com nome próprio, e
// calcula sem passo a mais. Os modelos saem dos geradores (ExampleModelsTests, no Editor).
public sealed class ExampleListTests : IDisposable
{
    private readonly Shell _s = new();

    public void Dispose() => _s.Dispose();

    [Fact]
    public async Task Every_example_is_in_the_menu_and_opens_ready_to_calculate()
    {
        var menu = _s.Vm.Registry.Get("file.openExample").DynamicMenu!();
        Assert.Equal(MainWindowViewModel.ExampleList.Count, menu.Count);
        foreach (var (file, key) in MainWindowViewModel.ExampleList)
        {
            var watch = System.Diagnostics.Stopwatch.StartNew();
            await _s.Vm.OpenExampleAsync(file);
            Assert.True(watch.Elapsed.TotalSeconds < 10, $"{file} levou {watch.Elapsed.TotalSeconds:0.0} s para abrir");
            Assert.Equal(_s.L[key], _s.Vm.ExampleName);
            Assert.NotEmpty(_s.Vm.Session.Document.Combinations);
            _s.Vm.RunAnalysisNow();
            Assert.True(_s.Vm.HasResults, file);
        }
    }
}
