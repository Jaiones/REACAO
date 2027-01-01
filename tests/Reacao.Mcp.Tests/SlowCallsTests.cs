using ModelContextProtocol.Protocol;
using Xunit;

namespace Reacao.Mcp.Tests;

/// <summary>
/// Chamada demorada responde "ainda calculando" antes do limite do cliente de IA, e a mesma chamada repetida recebe o
/// resultado inteiro, sem refazer o cálculo.
/// </summary>
[Collection(nameof(SlowCallsTests))]
public sealed class SlowCallsTests
{
    private static string Text(CallToolResult r) => ((TextContentBlock)r.Content.Single()).Text;

    [Fact]
    public async Task Calculo_demorado_responde_ainda_calculando_e_entrega_na_repeticao()
    {
        var before = SlowCalls.Wait;
        SlowCalls.Wait = TimeSpan.FromMilliseconds(200);
        try
        {
            var gate = new TaskCompletionSource();
            var runs = 0;
            async ValueTask<CallToolResult> Call(CancellationToken c)
            {
                Interlocked.Increment(ref runs);
                await gate.Task.WaitAsync(c);
                return new CallToolResult { Content = [new TextContentBlock { Text = "resultado" }] };
            }

            var key = "teste " + Guid.NewGuid();
            var first = await SlowCalls.Run(key, Call, TestContext.Current.CancellationToken);
            Assert.StartsWith(SlowCalls.StillRunningCode, Text(first));
            Assert.Null(first.IsError);

            gate.SetResult();
            var second = await SlowCalls.Run(key, Call, TestContext.Current.CancellationToken);
            Assert.Equal("resultado", Text(second));
            Assert.Equal(1, runs);

            // entregue uma vez, a próxima chamada calcula de novo (o arquivo pode ter mudado)
            Assert.Equal("resultado", Text(await SlowCalls.Run(key, Call, TestContext.Current.CancellationToken)));
            Assert.Equal(2, runs);
        }
        finally
        {
            SlowCalls.Wait = before;
        }
    }

    [Fact]
    public async Task Cancelar_para_o_calculo()
    {
        var stopped = new TaskCompletionSource();
        async ValueTask<CallToolResult> Call(CancellationToken c)
        {
            try
            {
                await Task.Delay(Timeout.Infinite, c);
            }
            finally
            {
                stopped.TrySetResult();
            }

            return new CallToolResult();
        }

        using var cts = new CancellationTokenSource(TimeSpan.FromMilliseconds(100));
        await Assert.ThrowsAnyAsync<OperationCanceledException>(async () => await SlowCalls.Run("cancelar " + Guid.NewGuid(), Call, cts.Token));
        await stopped.Task.WaitAsync(TimeSpan.FromSeconds(10), TestContext.Current.CancellationToken);
    }
}
