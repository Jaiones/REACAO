using System.IO.Pipes;
using System.Text;

namespace Reacao.App.Services;

/// <summary>
/// Uma janela só por usuário no Windows e no Linux: o duplo clique num .reacao com o programa aberto entrega o caminho
/// à janela que já existe (pelo pipe) e o processo novo termina, como o macOS já faz pelo evento de arquivo aberto.
/// </summary>
public sealed class SingleInstance : IDisposable
{
    private readonly Mutex _mutex;
    private readonly string _pipe;
    private readonly CancellationTokenSource _stop = new();

    /// <summary>Nome por usuário: duas pessoas logadas na mesma máquina têm cada uma a sua janela.</summary>
    public static string DefaultName => "Reacao-" + Environment.UserName;

    public SingleInstance(string name)
    {
        _pipe = name + "-abrir";
        _mutex = new Mutex(true, name + "-unico", out var first);
        IsFirst = first;
    }

    /// <summary>Esta é a primeira instância (a que fica com a janela).</summary>
    public bool IsFirst { get; }

    /// <summary>Caminho pedido por outra instância (vazio: só trazer a janela para a frente). Chega fora da thread da tela.</summary>
    public event Action<string>? Received;

    /// <summary>Na primeira instância: atende os pedidos das próximas até o descarte.</summary>
    public void Listen()
    {
        // O pipe nasce já aqui: com a máquina ocupada a tarefa demora a começar, e a segunda instância desistia de esperar.
        NamedPipeServerStream? ready = null;
        try
        {
            ready = Server();
        }
        catch (IOException)
        {
            // nome ainda preso pela instância que fechou agora: a tarefa tenta de novo
        }

        _ = Task.Run(() => ServeAsync(ready));
    }

    private NamedPipeServerStream Server() =>
        new(_pipe, PipeDirection.In, 1, PipeTransmissionMode.Byte, PipeOptions.Asynchronous);

    private async Task ServeAsync(NamedPipeServerStream? ready)
    {
        while (!_stop.IsCancellationRequested)
        {
            try
            {
                await using var server = ready ?? Server();
                ready = null;
                await server.WaitForConnectionAsync(_stop.Token);
                using var reader = new StreamReader(server, Encoding.UTF8);
                var path = await reader.ReadToEndAsync(_stop.Token);
                Received?.Invoke(path.Trim());
            }
            catch (OperationCanceledException)
            {
                return;
            }
            catch (IOException)
            {
                // pedido cortado no meio: espera o próximo
            }
        }
    }

    /// <summary>Nas próximas: entrega o caminho à primeira. Falso se ela não respondeu (aí esta abre a própria janela).</summary>
    public bool Send(string? path, int timeoutMs = 3000)
    {
        try
        {
            using var client = new NamedPipeClientStream(".", _pipe, PipeDirection.Out);
            client.Connect(timeoutMs);
            var bytes = Encoding.UTF8.GetBytes(path ?? "");
            client.Write(bytes);
            client.Flush();
            return true;
        }
        catch (Exception e) when (e is TimeoutException or IOException or UnauthorizedAccessException)
        {
            return false;
        }
    }

    public void Dispose()
    {
        _stop.Cancel();
        try
        {
            if (IsFirst)
                _mutex.ReleaseMutex();
        }
        catch (ApplicationException)
        {
            // descartado noutra thread: o sistema solta o mutex quando o processo termina
        }

        _mutex.Dispose();
    }
}
