using Reacao.App.Services;
using Reacao.App.ViewModels;
using Reacao.App.ViewModels.Panes;
using Reacao.Catalogs;
using Reacao.Catalogs.Profiles;
using Reacao.Core.IO;
using Reacao.Core.Model;
using Reacao.Editor.Editing;
using Xunit;

namespace Reacao.App.Tests;

// Comparar com o cálculo anterior: a viga de ProfileSwapTests (W 460 x 52,0, 6 m, 20 kN/m) verificada, trocada por um
// perfil mais leve e calculada de novo; o quadro mostra a massa caindo, o deslocamento subindo e o aproveitamento anterior.
public sealed class CompareRunsTests : IDisposable
{
    private readonly Shell _s = new();

    public void Dispose() => _s.Dispose();

    private sealed class Capture : IDialogs
    {
        public IReadOnlyList<RunComparisonRow>? Rows { get; private set; }

        public Task<SaveChoice> AskSaveChangesAsync(string projectName) => Task.FromResult(SaveChoice.Cancel);

        public Task ShowErrorAsync(string title, string message) => Task.CompletedTask;

        public Task<Section?> PickSectionAsync(string? current, CatalogReference? composite = null, bool lying = false) => Task.FromResult<Section?>(null);

        public Task ShowRunComparisonAsync(string title, IReadOnlyList<RunComparisonRow> rows)
        {
            Rows = rows;
            return Task.CompletedTask;
        }
    }

    [Fact]
    public async Task Previous_and_current_runs_side_by_side()
    {
        var dialogs = new Capture();
        _s.Vm.Dialogs = dialogs;
        _s.Vm.Session.OpenJson(GroupOptimizeTests.Beams());
        _s.Vm.RunAnalysisNow();
        Assert.True(_s.Vm.Registry.Run("results.compareRuns"));
        await _s.Vm.LastOperation;
        Assert.Null(dialogs.Rows); // um cálculo só: nada a comparar

        Assert.True(_s.Vm.Registry.Run("design.steel"));
        await _s.Vm.LastOperation;
        var lighter = ProfileCatalogs.Gerdau.TryFind("W 410 x 38,8", out var p) ? p.ToCoreSection() : throw new InvalidOperationException();
        _s.Vm.Session.History.Execute(PropertyEdits.SetMembers([1, 2], new MemberChanges { Section = lighter }));
        _s.Vm.RunAnalysisNow();
        Assert.True(_s.Vm.Registry.Run("results.compareRuns"));
        await _s.Vm.LastOperation;

        var rows = dialogs.Rows!;
        Assert.Equal(3, rows.Count);
        Assert.StartsWith("-", rows[0].Change, StringComparison.Ordinal); // massa cai
        Assert.StartsWith("+", rows[1].Change, StringComparison.Ordinal); // deslocamento sobe
        Assert.EndsWith("%", rows[2].Before, StringComparison.Ordinal); // verificado antes
        Assert.Equal(_s.L["runs.notChecked"], rows[2].After); // ainda não verificado depois
    }
}
