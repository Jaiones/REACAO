using System.ComponentModel;
using System.Diagnostics;
using System.Text;

namespace Reacao.OpenSees;

/// <summary>Saída de um processo externo.</summary>
/// <param name="Started">Falso quando o executável não foi encontrado ou não pôde ser iniciado.</param>
/// <param name="ExitCode">Código de saída; nulo se o processo não começou ou foi interrompido.</param>
public sealed record ProcessOutput(bool Started, int? ExitCode, string StandardOutput, string StandardError, bool TimedOut, bool Canceled, TimeSpan Duration)
{
    /// <summary>Fim da saída de erro (ou da saída padrão, se a de erro vier vazia), para pôr numa mensagem.</summary>
    public string Tail(int maxLength = 600)
    {
        var text = string.IsNullOrWhiteSpace(StandardError) ? StandardOutput : StandardError;
        text = text.Trim();
        return text.Length <= maxLength ? text : "…" + text[^maxLength..];
    }
}

/// <summary>Roda um processo separado com tempo limite e cancelamento, capturando as duas saídas.</summary>
internal static class ProcessRunner
{
    public static async Task<ProcessOutput> RunAsync(
        string fileName,
        IEnumerable<string> arguments,
        string? workingDirectory,
        TimeSpan timeout,
        CancellationToken cancellationToken)
    {
        var info = new ProcessStartInfo(fileName)
        {
            RedirectStandardOutput = true,
            RedirectStandardError = true,
            RedirectStandardInput = true,
            UseShellExecute = false,
            CreateNoWindow = true,
            StandardOutputEncoding = Encoding.UTF8,
            StandardErrorEncoding = Encoding.UTF8,
        };
        if (workingDirectory is not null)
        {
            info.WorkingDirectory = workingDirectory;
        }

        foreach (var a in arguments)
        {
            info.ArgumentList.Add(a);
        }

        info.Environment["PYTHONIOENCODING"] = "utf-8";
        info.Environment["PYTHONUTF8"] = "1";
        info.Environment["PYTHONDONTWRITEBYTECODE"] = "1";

        var watch = Stopwatch.StartNew();
        using var process = new Process { StartInfo = info };
        try
        {
            if (!process.Start())
            {
                return new ProcessOutput(false, null, string.Empty, string.Empty, false, false, watch.Elapsed);
            }
        }
        catch (Exception ex) when (ex is Win32Exception or InvalidOperationException or IOException)
        {
            return new ProcessOutput(false, null, string.Empty, ex.Message, false, false, watch.Elapsed);
        }

        process.StandardInput.Close();
        var stdout = process.StandardOutput.ReadToEndAsync(CancellationToken.None);
        var stderr = process.StandardError.ReadToEndAsync(CancellationToken.None);
        using var limit = CancellationTokenSource.CreateLinkedTokenSource(cancellationToken);
        if (timeout > TimeSpan.Zero && timeout != Timeout.InfiniteTimeSpan)
        {
            limit.CancelAfter(timeout);
        }

        var timedOut = false;
        var canceled = false;
        try
        {
            await process.WaitForExitAsync(limit.Token).ConfigureAwait(false);
        }
        catch (OperationCanceledException)
        {
            canceled = cancellationToken.IsCancellationRequested;
            timedOut = !canceled;
            try
            {
                process.Kill(entireProcessTree: true);
            }
            catch (Exception ex) when (ex is InvalidOperationException or Win32Exception or NotSupportedException)
            {
                // o processo terminou entre o aviso e a interrupção
            }

            await process.WaitForExitAsync(CancellationToken.None).ConfigureAwait(false);
        }

        var output = await stdout.ConfigureAwait(false);
        var error = await stderr.ConfigureAwait(false);
        return new ProcessOutput(true, timedOut || canceled ? null : process.ExitCode, output, error, timedOut, canceled, watch.Elapsed);
    }
}
