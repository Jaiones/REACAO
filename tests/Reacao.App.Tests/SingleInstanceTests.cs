using Reacao.App.Services;
using Xunit;

namespace Reacao.App.Tests;

/// <summary>Duplo clique num .reacao com o programa aberto: a segunda instância entrega o caminho à primeira e termina.</summary>
public sealed class SingleInstanceTests
{
    [Fact]
    public async Task Segunda_instancia_entrega_o_caminho_a_primeira()
    {
        var name = "ReacaoTeste-" + Guid.NewGuid().ToString("N");
        using var first = new SingleInstance(name);
        Assert.True(first.IsFirst);
        var got = new TaskCompletionSource<string>(TaskCreationOptions.RunContinuationsAsynchronously);
        first.Received += p => got.TrySetResult(p);
        first.Listen();

        using var second = new SingleInstance(name);
        Assert.False(second.IsFirst);
        Assert.True(second.Send("/projetos/galpão 10 × 20.reacao"));
        Assert.Equal("/projetos/galpão 10 × 20.reacao", await got.Task.WaitAsync(TimeSpan.FromSeconds(10), TestContext.Current.CancellationToken));
    }

    [Fact]
    public void O_pipe_ja_atende_quando_Listen_volta()
    {
        // Máquina ocupada (CI em 26/12): a tarefa que atende só começa depois; a segunda instância não pode desistir.
        for (var i = 0; i < 50; i++)
        {
            var name = "ReacaoTeste-" + Guid.NewGuid().ToString("N");
            using var first = new SingleInstance(name);
            first.Listen();
            using var second = new SingleInstance(name);
            Assert.True(second.Send("x", timeoutMs: 0));
        }
    }

    [Fact]
    public void Sem_primeira_instancia_respondendo_a_segunda_abre_a_propria_janela()
    {
        using var alone = new SingleInstance("ReacaoTeste-" + Guid.NewGuid().ToString("N"));
        Assert.False(alone.Send("x.reacao", timeoutMs: 200));
    }
}
