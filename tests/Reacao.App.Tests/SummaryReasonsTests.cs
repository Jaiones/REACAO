using Avalonia.Headless.XUnit;
using Xunit;

namespace Reacao.App.Tests;

// Pedido do coordenador (02/01/2027): peça com pendência ou "não verificada" não pode aparecer só no memorial. A laje
// com pendência das nervuradas do prédio de Paiva só estava na tabela do memorial, e a viga com pendência aparecia no
// resumo só com a verificação que governa ("98 % — Abertura de fissuras"), sem o motivo nem o que fazer.
public sealed class SummaryReasonsTests : IDisposable
{
    private readonly Shell _s = new();

    public void Dispose() => _s.Dispose();

    [AvaloniaFact]
    public async Task Slab_without_service_combinations_is_listed_with_the_reason()
    {
        // Laje lisa só com ELU e uma combinação "ELS" sem natureza de serviço: flecha e fissuras não são verificadas.
        _s.Vm.Session.OpenJson(Reacao.Core.IO.ModelFile.ToJson(ResultsCoherenceAllScreensTests.FlatSlab()));
        _s.Vm.RunAnalysisNow();

        await _s.Vm.OpenProjectSummaryAsync();

        var row = Assert.Single(_s.Vm.ProjectSummary!.Items, i => i.Name == "L1" && i.Group == "Lajes e punção");
        Assert.Equal(_s.L["summary.pending"], row.Status); // laranja, não "não atende"
        Assert.Contains("combinações quase permanente e frequente", row.Why, StringComparison.Ordinal);
    }

    [AvaloniaFact]
    public async Task Pending_bar_shows_the_pending_note_and_what_to_do()
    {
        // Pilar de concreto que não detalha a suspensão etc. não serve: usa-se a laje mista sem m-k (SEM_MK, pendência registrada).
        _s.Vm.Session.OpenJson(Reacao.Core.IO.ModelFile.ToJson(ResultsCoherenceAllScreensTests.DeckModel()));
        _s.Vm.RunAnalysisNow();

        await _s.Vm.OpenProjectSummaryAsync();

        var row = Assert.Single(_s.Vm.ProjectSummary!.Items, i => i.Name.StartsWith("Laje L1 (", StringComparison.Ordinal));
        Assert.Equal(_s.L["summary.pending"], row.Status);
        Assert.Contains(Reacao.Codes.Design.PendingReasons.Of("SEM_MK").Action, row.Why, StringComparison.Ordinal);
    }
}
