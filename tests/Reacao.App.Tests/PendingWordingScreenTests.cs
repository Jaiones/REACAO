using Xunit;

namespace Reacao.App.Tests;

// "Atende com pendência" e "não verificada" nunca podem aparecer como "atende" (coordenador, 26/12): o rótulo da barra no
// 3D mostrava só a porcentagem, e a troca de perfil escrevia "atende" num perfil com pendência.
public sealed class PendingWordingScreenTests : IDisposable
{
    private readonly Shell _s = new();

    public void Dispose() => _s.Dispose();

    [Fact]
    public async Task Hover_label_of_a_member_with_pending_says_so()
    {
        _s.Vm.Session.OpenJson(Examples.Read("galpao-mezanino.reacao"));
        _s.Vm.RunAnalysisNow();
        await _s.Vm.OpenMemberChecksAsync();
        var checks = _s.Vm.MemberChecks!;
        var pending = checks.Rows.First(r => checks.StatusOf(r.Result) == _s.L["checks.status.Pending"]);
        Assert.Contains(_s.L["checks.status.Pending"], checks.HoverNotes[pending.Member], StringComparison.Ordinal);
        var ok = checks.Rows.FirstOrDefault(r => checks.StatusOf(r.Result) == _s.L["checks.status.Ok"]);
        if (ok is not null)
            Assert.DoesNotContain(_s.L["checks.status.Ok"], checks.HoverNotes[ok.Member].Split(" · ")[2], StringComparison.Ordinal);
    }
}
