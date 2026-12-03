using Reacao.Core.Diagnostics;

namespace Reacao.OpenSees;

/// <summary>Opções da execução do OpenSees.</summary>
public sealed record RunOptions
{
    /// <summary>Tempo limite do processo; passado dele o OpenSees é interrompido. Padrão: 10 minutos.</summary>
    public TimeSpan Timeout { get; init; } = TimeSpan.FromMinutes(10);

    /// <summary>
    /// Pasta em que o script e o arquivo de resultados são gravados e ficam guardados. Nulo = pasta temporária,
    /// apagada no fim.
    /// </summary>
    public string? Directory { get; init; }
}

/// <summary>Saída de uma execução: o JSON de resultados (quando houve), a saída do processo e os diagnósticos.</summary>
public sealed record OpenSeesRunOutput(string? ResultJson, ProcessOutput? Process, IReadOnlyList<Diagnostic> Diagnostics)
{
    public bool Succeeded => ResultJson is not null;
}

/// <summary>
/// Executor: grava o script, roda o Python do usuário como processo separado (com tempo limite e cancelamento) e
/// devolve o arquivo JSON de resultados. Não há ligação de código com o OpenSees (ADR 0017, item 2). Erros e avisos
/// saem como diagnósticos (<see cref="BridgeDiagnostics"/>); o cancelamento também, sem exceção.
/// </summary>
public static class OpenSeesRunner
{
    public const string ScriptFileName = "modelo_opensees.py";
    public const string ResultFileName = "resultado_opensees.json";

    public static async Task<OpenSeesRunOutput> RunAsync(
        OpenSeesInstallation installation,
        string script,
        RunOptions? options = null,
        CancellationToken cancellationToken = default)
    {
        ArgumentNullException.ThrowIfNull(installation);
        ArgumentNullException.ThrowIfNull(script);
        options ??= new RunOptions();
        if (installation.IsExecutable)
        {
            return new OpenSeesRunOutput(null, null, new[] { BridgeDiagnostics.Create(BridgeDiagnostics.ExecutableCannotRun) });
        }

        if (!installation.IsUsable)
        {
            return new OpenSeesRunOutput(null, null, new[] { installation.MissingDiagnostic() });
        }

        var temporary = options.Directory is null;
        var directory = options.Directory ?? Path.Combine(Path.GetTempPath(), "reacao-opensees-" + Guid.NewGuid().ToString("N"));
        Directory.CreateDirectory(directory);
        try
        {
            var scriptPath = Path.Combine(directory, ScriptFileName);
            var resultPath = Path.Combine(directory, ResultFileName);
            File.Delete(resultPath);
            await File.WriteAllTextAsync(scriptPath, script, new System.Text.UTF8Encoding(false), cancellationToken).ConfigureAwait(false);
            var output = await ProcessRunner.RunAsync(
                installation.PythonCommand,
                installation.PythonArguments.Append(scriptPath).Append(resultPath),
                directory,
                options.Timeout,
                cancellationToken).ConfigureAwait(false);
            return await InterpretAsync(output, resultPath, options.Timeout).ConfigureAwait(false);
        }
        catch (OperationCanceledException)
        {
            return new OpenSeesRunOutput(null, null, new[] { BridgeDiagnostics.Create(BridgeDiagnostics.Canceled) });
        }
        finally
        {
            if (temporary)
            {
                try
                {
                    Directory.Delete(directory, recursive: true);
                }
                catch (Exception ex) when (ex is IOException or UnauthorizedAccessException)
                {
                    // pasta temporária ainda em uso: o sistema limpa depois
                }
            }
        }
    }

    internal static async Task<OpenSeesRunOutput> InterpretAsync(ProcessOutput output, string resultPath, TimeSpan timeout)
    {
        if (!output.Started)
        {
            return new OpenSeesRunOutput(null, output, new[] { BridgeDiagnostics.Create(BridgeDiagnostics.PythonNotFound) });
        }

        if (output.Canceled)
        {
            return new OpenSeesRunOutput(null, output, new[] { BridgeDiagnostics.Create(BridgeDiagnostics.Canceled) });
        }

        if (output.TimedOut)
        {
            return new OpenSeesRunOutput(null, output, new[] { BridgeDiagnostics.Create(BridgeDiagnostics.Timeout, ("segundos", timeout.TotalSeconds)) });
        }

        if (output.ExitCode != 0)
        {
            return new OpenSeesRunOutput(null, output, new[] { BridgeDiagnostics.Create(BridgeDiagnostics.ProcessFailed, ("codigo", output.ExitCode ?? -1), ("saida", output.Tail())) });
        }

        if (!File.Exists(resultPath))
        {
            return new OpenSeesRunOutput(null, output, new[] { BridgeDiagnostics.Create(BridgeDiagnostics.ResultMissing) });
        }

        var json = await File.ReadAllTextAsync(resultPath).ConfigureAwait(false);

        // O OpenSees avisa na saída de erro quando ignora algo (por exemplo, um tipo de carga que o elemento não tem)
        // e segue em frente. O aviso vai para os diagnósticos, para nada passar em silêncio.
        var messages = string.Join(
            "\n",
            output.StandardError.Split('\n').Select(l => l.Trim()).Where(l => l.Length > 0 && !l.StartsWith("Process 0 Terminating", StringComparison.Ordinal)).Distinct());
        var diagnostics = messages.Length == 0
            ? Array.Empty<Diagnostic>()
            : new[] { BridgeDiagnostics.Create(BridgeDiagnostics.ProcessMessages, ("saida", messages.Length <= 1500 ? messages : messages[..1500] + "…")) };
        return new OpenSeesRunOutput(json, output, diagnostics);
    }
}
