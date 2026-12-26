using Reacao.Editor.Assistant;
using Xunit;

namespace Reacao.App.Tests;

/// <summary>
/// O assistente e a tela dizem o mesmo sobre o mesmo modelo: nos exemplos do repositório, cada barra tem no
/// reacao_verificacoes o aproveitamento e a situação (atende, atende com pendência, não atende, não verificada) das
/// abas de verificação de aço, concreto e madeira, e a lista do que fica fora é a mesma da tela.
/// </summary>
public sealed class AssistantMatchesScreenTests : IDisposable
{
    private readonly Shell _s = new();

    public void Dispose() => _s.Dispose();

    [Theory]
    [InlineData("galpao-20x18.reacao")]
    [InlineData("galpao-mezanino.reacao")]
    public async Task Assistente_e_tela_dao_a_mesma_situacao_em_cada_barra(string example)
    {
        _s.Vm.Session.OpenJson(Examples.Read(example));
        _s.Vm.RunAnalysisNow();
        Assert.True(_s.Vm.HasResults, string.Join("\n", _s.Vm.LastResults.Messages.Select(m => m.Text)));
        await _s.Vm.OpenMemberChecksAsync();
        await _s.Vm.OpenConcreteChecksAsync();
        await _s.Vm.OpenTimberChecksAsync();
        var screen = new[] { _s.Vm.MemberChecks!, _s.Vm.ConcreteChecks!, _s.Vm.TimberChecks! }
            .SelectMany(vm => vm.Rows.Select(r => (r.Member, r.Utilization, Status: vm.StatusOf(r.Result))))
            .OrderBy(r => r.Member).ToList();

        // A mesma conta do reacao_verificacoes (o servidor MCP só abre o arquivo e chama esta), no documento da tela.
        var assistant = AssistantReports.Checks(_s.Vm.Session.Document, example, limite: 100_000);
        var rows = assistant.Barras.Select(b => (Member: b.No, Utilization: b.Aproveitamento is { } u ? Math.Round(u, 3) : (double?)null, Status: b.Situacao))
            .OrderBy(r => r.Member).ToList();

        Assert.NotEmpty(screen);
        Assert.Equal(screen.Select(r => r.Member), rows.Select(r => r.Member));
        foreach (var (s, a) in screen.Zip(rows))
        {
            Assert.Equal(s.Status, a.Status);
            Assert.Equal(s.Utilization, a.Utilization);
        }

        // A tela verifica as lajes na aba Lajes; fora isso, a lista do que fica de fora é a mesma.
        foreach (var line in Reacao.Editor.Reports.DesignCoverage.Outside(Reacao.Editor.Document.ModelBridge.ToModel(_s.Vm.Session.Document), slabsChecked: true))
        {
            Assert.Contains(line, assistant.Fora ?? []);
            Assert.Contains(Reacao.Editor.Reports.ProjectMemorial.WithoutTools(line), _s.Vm.MemberChecks!.Pendencies); // a tela tira os nomes das ferramentas da IA
        }
    }
}
