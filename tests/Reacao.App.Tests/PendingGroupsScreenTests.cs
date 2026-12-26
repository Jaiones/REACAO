using Reacao.Core.Diagnostics;
using Xunit;

namespace Reacao.App.Tests;

// Faixa de verificação: pendências iguais viram uma linha por motivo nas mensagens; clicar seleciona todas as peças.
public sealed class PendingGroupsScreenTests : IDisposable
{
    private readonly Shell _s = new();

    public void Dispose() => _s.Dispose();

    [Fact]
    public async Task Pending_reasons_are_grouped_and_one_click_selects_every_member()
    {
        _s.Vm.Session.OpenJson(Examples.Read("galpao-mezanino.reacao"));
        _s.Vm.RunAnalysisNow();
        await _s.Vm.OpenMemberChecksAsync();
        var checks = _s.Vm.MemberChecks!;
        var pending = checks.Rows.Where(r => checks.StatusOf(r.Result) == _s.L["checks.status.Pending"]).Select(r => r.Member).ToHashSet();
        Assert.NotEmpty(pending);

        var rows = _s.Vm.Dock.Messages!.Rows.Where(r => r.Text.Contains("Clique para selecionar todas", StringComparison.Ordinal)).ToList();
        Assert.NotEmpty(rows);
        // cada barra com pendência está em pelo menos um motivo
        Assert.Subset(rows.SelectMany(r => r.Entities).Where(e => e.Kind == EntityKind.Member).Select(e => e.Number).ToHashSet(), pending);

        var biggest = rows.MaxBy(r => r.Entities.Count)!;
        _s.Vm.ShowMessageEntities(biggest);
        Assert.Equal(biggest.Entities.Select(e => e.Number).Order(), _s.Vm.Interaction.Selection.Members.Order());
    }
}
