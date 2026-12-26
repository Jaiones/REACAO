using Xunit;

namespace Reacao.App.Tests;

// Folha da barra pela tela: sem barra selecionada pede uma; com a barra, grava o HTML com esforços, verificação e pontas.
public sealed class MemberSheetCommandTests : IDisposable
{
    private readonly Shell _s = new();

    public void Dispose() => _s.Dispose();

    [Fact]
    public async Task Sheet_of_the_selected_member_is_written()
    {
        _s.Vm.Session.OpenJson(Examples.Read("galpao-20x18.reacao"));
        _s.Vm.RunAnalysisNow();
        Assert.Null(await _s.Vm.OpenMemberSheetAsync());
        Assert.Equal(_s.L["memberSheet.select"], _s.Vm.Message);

        var path = await _s.Vm.OpenMemberSheetAsync(1);

        try
        {
            var html = File.ReadAllText(path!);
            Assert.Contains("<h2>Esforços</h2>", html, StringComparison.Ordinal);
            Assert.Contains("<h2>Verificação</h2>", html, StringComparison.Ordinal);
            Assert.Contains("<h2>Ligações e fundações das pontas</h2>", html, StringComparison.Ordinal);
            Assert.Contains("<svg", html, StringComparison.Ordinal);
        }
        finally
        {
            File.Delete(path!);
        }
    }
}
