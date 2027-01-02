using Reacao.Core.Diagnostics;

namespace Reacao.OpenSees;

/// <summary>Opções da execução do OpenSees.</summary>
public sealed record RunOptions
{
    /// <summary>Tempo limite quando <see cref="Timeout"/> é nulo.</summary>
    public static readonly TimeSpan DefaultTimeout = TimeSpan.FromMinutes(10);

    /// <summary>
    /// Tempo limite do processo; passado dele o OpenSees é interrompido. Nulo: 10 minutos, mais 1 minuto por mil nós em
    /// cada análise de 2ª ordem quando a execução é pela <see cref="OpenSeesBridge"/>.
    /// </summary>
    public TimeSpan? Timeout { get; init; }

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
    public const string TclScriptFileName = "modelo_opensees.tcl";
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
        if (!installation.IsUsable)
        {
            return new OpenSeesRunOutput(null, null, new[] { installation.MissingDiagnostic() });
        }

        var temporary = options.Directory is null;
        var directory = options.Directory ?? Path.Combine(Path.GetTempPath(), "reacao-opensees-" + Guid.NewGuid().ToString("N"));
        Directory.CreateDirectory(directory);
        try
        {
            var scriptPath = Path.Combine(directory, installation.IsExecutable ? TclScriptFileName : ScriptFileName);
            var resultPath = Path.Combine(directory, ResultFileName);
            File.Delete(resultPath);
            await File.WriteAllTextAsync(scriptPath, script, new System.Text.UTF8Encoding(false), cancellationToken).ConfigureAwait(false);
            var output = await ProcessRunner.RunAsync(
                installation.PythonCommand,
                installation.PythonArguments.Append(scriptPath).Append(resultPath),
                directory,
                (options.Timeout ?? RunOptions.DefaultTimeout),
                cancellationToken).ConfigureAwait(false);
            if (!output.Started && installation.IsExecutable)
            {
                return new OpenSeesRunOutput(null, output, new[] { BridgeDiagnostics.Create(BridgeDiagnostics.ExecutableNotFound, ("caminho", installation.PythonCommand)) });
            }

            return await InterpretAsync(output, resultPath, (options.Timeout ?? RunOptions.DefaultTimeout)).ConfigureAwait(false);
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
            output.StandardError.Split('\n').Select(l => l.Trim()).Where(l => l.Length > 0 && !IsBanner(l)).Distinct());
        var diagnostics = messages.Length == 0
            ? Array.Empty<Diagnostic>()
            : new[] { BridgeDiagnostics.Create(BridgeDiagnostics.ProcessMessages, ("saida", messages.Length <= 1500 ? messages : messages[..1500] + "…")) };
        return new OpenSeesRunOutput(json, output, diagnostics);
    }

    /// <summary>
    /// Linhas fixas que o OpenSees escreve na saída de erro em toda execução (a abertura do executável, os créditos
    /// da casca e o fim do processo): não são avisos sobre o modelo. O aviso de zeroLength com comprimento também não
    /// é: a ponte liga assim, de propósito, os nós das cascas sobre base elástica (as demais molas unem nós coincidentes).
    /// </summary>
    internal static bool IsBanner(string line) =>
        line.StartsWith("Process 0 Terminating", StringComparison.Ordinal)
        || line.Contains("Open System For Earthquake Engineering Simulation", StringComparison.OrdinalIgnoreCase)
        || line.Contains("Pacific Earthquake Engineering Research Center", StringComparison.OrdinalIgnoreCase)
        || line.Contains("Regents of the University of California", StringComparison.OrdinalIgnoreCase)
        || line.Contains("All Rights Reserved", StringComparison.OrdinalIgnoreCase)
        || line.Contains("Copyright and Disclaimer", StringComparison.OrdinalIgnoreCase)
        || line.StartsWith("Version ", StringComparison.Ordinal)
        || line.StartsWith("Using ASDShellQ4 - Developed by", StringComparison.Ordinal)
        || line.StartsWith("WARNING ZeroLength::setDomain(): Element", StringComparison.Ordinal);
}
