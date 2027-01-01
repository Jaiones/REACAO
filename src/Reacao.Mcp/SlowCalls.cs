using System.Collections.Concurrent;
using System.Text.Json;
using ModelContextProtocol.Protocol;

namespace Reacao.Mcp;

/// <summary>
/// Chamada que passa do limite do cliente de IA (60 s em vários) não pode sumir: a primeira leitura do galpão da v1.0 leva
/// uns 77 s. Depois de <see cref="Wait"/> a ferramenta responde "ainda calculando" e o cálculo segue; a mesma chamada
/// repetida espera por ele de novo e devolve o resultado inteiro. Nada parcial sai como final.
/// </summary>
internal static class SlowCalls
{
    public const string StillRunningCode = "AINDA_CALCULANDO";

    /// <summary>Quanto a chamada espera antes de responder "ainda calculando".</summary>
    public static TimeSpan Wait { get; set; } = TimeSpan.FromSeconds(45);

    /// <summary>Resultado pronto e não buscado vale só por este tempo (o arquivo pode mudar depois).</summary>
    public static TimeSpan KeepDone { get; set; } = TimeSpan.FromMinutes(10);

    private sealed record Pending(Task<CallToolResult> Task, CancellationTokenSource Stop)
    {
        public DateTime? Done { get; set; }
    }

    private static readonly ConcurrentDictionary<string, Pending> Running = new();

    public static string Key(CallToolRequestParams? request) =>
        (request?.Name ?? "") + " " + JsonSerializer.Serialize(request?.Arguments ?? new Dictionary<string, JsonElement>());

    public static async ValueTask<CallToolResult> Run(string key, Func<CancellationToken, ValueTask<CallToolResult>> call, CancellationToken ct)
    {
        foreach (var (k, old) in Running)
            if (old.Done is { } d && DateTime.UtcNow - d > KeepDone)
                Running.TryRemove(k, out _);

        var pending = Running.GetOrAdd(key, k =>
        {
            var stop = new CancellationTokenSource();
            var p = new Pending(Task.Run(async () =>
            {
                Editor.Assistant.AssistantReports.Cancel.Value = stop.Token;
                return await call(stop.Token);
            }), stop);
            _ = p.Task.ContinueWith(_ => { p.Done = DateTime.UtcNow; }, TaskScheduler.Default);
            return p;
        });

        try
        {
            await Task.WhenAny(pending.Task, Task.Delay(Wait, ct));
        }
        catch (OperationCanceledException)
        {
        }

        if (ct.IsCancellationRequested && !pending.Task.IsCompleted)
        {
            // cancelado pelo usuário: o cálculo para também
            pending.Stop.Cancel();
            Running.TryRemove(new KeyValuePair<string, Pending>(key, pending));
            throw new OperationCanceledException(ct);
        }

        if (!pending.Task.IsCompleted)
            return new CallToolResult
            {
                Content = [new TextContentBlock { Text = $"{StillRunningCode}: o Reação ainda está calculando (modelo grande). Nada foi perdido e o resultado não é este: diga ao usuário que o cálculo continua e repita exatamente a mesma chamada, com os mesmos argumentos, para receber o resultado." }],
            };

        Running.TryRemove(new KeyValuePair<string, Pending>(key, pending));
        return await pending.Task;
    }
}
