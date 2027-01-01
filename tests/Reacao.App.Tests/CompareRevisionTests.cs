using Reacao.App.Services;
using Reacao.App.ViewModels;
using Reacao.Catalogs;
using Reacao.Catalogs.Profiles;
using Reacao.Codes.Memorial;
using Reacao.Core.Model;
using Reacao.Editor.Editing;
using Xunit;

namespace Reacao.App.Tests;

// Comparar com outra revisão gravada: a viga de ProfileSwapTests (W 460 x 52,0, 6 m, 20 kN/m) gravada como revisão 1,
// trocada pelo W 410 x 38,8 no projeto aberto. A revisão 1 é calculada e verificada na hora; o quadro mostra o perfil
// trocado e o aproveitamento subindo, e o memorial do mesmo cálculo ganha o capítulo da comparação.
public sealed class CompareRevisionTests : IDisposable
{
    private readonly Shell _s = new();
    private readonly string _file = Path.Combine(Path.GetTempPath(), $"revisao-{Guid.NewGuid():N}.reacao");

    public void Dispose()
    {
        _s.Dispose();
        File.Delete(_file);
    }

    private sealed class Capture : IDialogs
    {
        public IReadOnlyList<RunComparisonRow>? Rows { get; private set; }

        public Task<SaveChoice> AskSaveChangesAsync(string projectName) => Task.FromResult(SaveChoice.Cancel);

        public Task ShowErrorAsync(string title, string message) => throw new InvalidOperationException(message);

        public Task<Section?> PickSectionAsync(string? current, CatalogReference? composite = null, bool lying = false) => Task.FromResult<Section?>(null);

        public Task ShowRunComparisonAsync(string title, IReadOnlyList<RunComparisonRow> rows)
        {
            Rows = rows;
            return Task.CompletedTask;
        }
    }

    [Fact]
    public async Task Previous_revision_is_analysed_and_compared_on_screen_and_in_the_memorial()
    {
        var dialogs = new Capture();
        _s.Vm.Dialogs = dialogs;
        File.WriteAllText(_file, GroupOptimizeTests.Beams());
        _s.Vm.Session.OpenJson(GroupOptimizeTests.Beams());
        var lighter = ProfileCatalogs.Gerdau.TryFind("W 410 x 38,8", out var p) ? p.ToCoreSection() : throw new InvalidOperationException();
        _s.Vm.Session.History.Execute(PropertyEdits.SetMembers([1, 2], new MemberChanges { Section = lighter }));
        _s.Vm.RunAnalysisNow();

        var c = await _s.Vm.CompareRevisionAsync(_file);

        Assert.NotNull(c);
        Assert.Contains(c.Model, x => x.What == "Barra 1: seção" && x.Before.StartsWith("W 460", StringComparison.Ordinal) && x.After == "W 410 x 38,8");
        var beam = c.Utilization.Single(u => u.Element == "Barra 1");
        Assert.True(beam.After > beam.Before); // perfil mais leve, mesmo vão e carga
        Assert.Contains(dialogs.Rows!, r => r.Quantity == _s.L.Format("revision.utilization", "Barra 1") && r.Change.StartsWith('+'));

        _s.Vm.OpenMemorial();
        var (set, model) = _s.Vm.Memorial!.Source!();
        var doc = _s.Vm.Memorial.Builder!(model, set, ApostilaLevel.Summary, null, null, TestContext.Current.CancellationToken);
        var chapter = doc.Opening.Single(o => o.Title == "Comparação entre revisões");
        Assert.Contains(Path.GetFileName(_file), chapter.Paragraphs[0], StringComparison.Ordinal);

        // Modelo editado depois da comparação: o capítulo era do cálculo anterior e sai do memorial.
        _s.Vm.Session.History.Undo();
        _s.Vm.RunAnalysisNow();
        (set, model) = _s.Vm.Memorial.Source!();
        Assert.DoesNotContain(_s.Vm.Memorial.Builder!(model, set, ApostilaLevel.Summary, null, null, TestContext.Current.CancellationToken).Opening,
            o => o.Title == "Comparação entre revisões");
    }
}
