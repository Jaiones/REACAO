using System.Runtime.CompilerServices;
using Reacao.App.ViewModels;
using Reacao.Editor.Results;
using Xunit;

namespace Reacao.App.Tests;

// O cálculo de um prédio passa de 1 GB: o do projeto fechado, o das telas fechadas e o guardado para comparar ficavam na
// memória com o projeto seguinte aberto.
public sealed class ResultsReleasedTests : IDisposable
{
    private readonly Shell _s = new();

    public void Dispose() => _s.Dispose();

    [Fact]
    public async Task Another_project_releases_the_results_of_the_previous_one()
    {
        var results = await Work();
        await _s.Vm.NewProjectAsync();
        Assert.False(_s.Vm.HasResults);
        Assert.Null(_s.Vm.MemberChecks);
        await AssertReleased(results);
        await _s.Vm.CompareRunsAsync(); // sem cálculo anterior: não compara com o de outro projeto
        Assert.Equal(_s.L["runs.needTwo"], _s.Vm.Message);
    }

    [Fact]
    public async Task Closed_checks_release_their_results()
    {
        var results = await Work();
        _s.Vm.Dock.CloseDockable(_s.Vm.MemberChecks!);
        // Dois cálculos ficam para a comparação; o das telas fechadas não pode ser um terceiro.
        _s.Vm.RunAnalysisNow();
        _s.Vm.RunAnalysisNow();
        await _s.Vm.OpenMemberChecksAsync();
        await AssertReleased(results);
    }

    [MethodImpl(MethodImplOptions.NoInlining)]
    private async Task<WeakReference<ResultSet>> Work()
    {
        var vm = _s.Vm;
        await vm.OpenExampleAsync();
        vm.RunAnalysisNow();
        await vm.OpenMemberChecksAsync();
        vm.OpenFoundations();
        vm.OpenMemorial();
        await vm.Memorial!.BuildAsync();
        return new(vm.LastResults);
    }

    private static async Task AssertReleased(WeakReference<ResultSet> results)
    {
        for (var i = 0; i < 50 && results.TryGetTarget(out _); i++)
        {
            await Task.Delay(20, TestContext.Current.CancellationToken);
            GC.Collect();
            GC.WaitForPendingFinalizers();
        }

        Assert.False(results.TryGetTarget(out _));
    }
}
