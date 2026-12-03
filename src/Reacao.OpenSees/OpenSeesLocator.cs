using System.Globalization;
using System.Text.Json;
using Reacao.Core.Diagnostics;

namespace Reacao.OpenSees;

/// <summary>
/// O OpenSees na máquina do usuário: o Python com o pacote <c>openseespy</c> ou um executável do OpenSees (Tcl)
/// indicado pelo usuário. O Reação não traz nem instala nada por conta própria (ADR 0017, item 2).
/// </summary>
/// <param name="PythonCommand">Comando ou caminho do Python (ou do executável do OpenSees, se <see cref="IsExecutable"/>).</param>
/// <param name="PythonArguments">Argumentos que vão antes do script (por exemplo <c>-3</c> para o lançador <c>py</c> do Windows).</param>
/// <param name="PythonVersion">Versão do Python; nulo num executável do OpenSees.</param>
/// <param name="PackageVersion">Versão do pacote <c>openseespy</c> instalado; nulo se não está instalado.</param>
/// <param name="OpenSeesVersion">Versão que o próprio OpenSees informa; nulo se não carregou.</param>
/// <param name="ImportError">Erro ao carregar o pacote instalado, quando houve.</param>
public sealed record OpenSeesInstallation(
    string PythonCommand,
    IReadOnlyList<string> PythonArguments,
    string? PythonVersion,
    string? PackageVersion,
    string? OpenSeesVersion,
    string? ImportError = null)
{
    /// <summary>Verdadeiro quando é um executável do OpenSees (Tcl), não o Python.</summary>
    public bool IsExecutable { get; init; }

    /// <summary>Verdadeiro quando o OpenSees responde (o OpenSeesPy carrega ou o executável informa a versão) e a ponte consegue rodar modelos.</summary>
    public bool IsUsable => OpenSeesVersion is not null;

    /// <summary>Linguagem do script que esta instalação roda: Python no OpenSeesPy, Tcl no executável.</summary>
    public ScriptLanguage Language => IsExecutable ? ScriptLanguage.Tcl : ScriptLanguage.Python;

    /// <summary>Identificação do motor para os resultados e a comparação.</summary>
    public EngineInfo Engine => new(
        EngineInfo.OpenSeesName,
        OpenSeesVersion ?? "não instalado",
        IsExecutable ? "executável Tcl " + PythonCommand : $"OpenSeesPy {PackageVersion ?? "?"}, Python {PythonVersion ?? "?"}");

    /// <summary>Diagnóstico do que falta para a instalação servir.</summary>
    public Diagnostic MissingDiagnostic() =>
        IsExecutable ? BridgeDiagnostics.Create(BridgeDiagnostics.ExecutableNotFound, ("caminho", PythonCommand))
        : PackageVersion is null ? BridgeDiagnostics.Create(BridgeDiagnostics.NotInstalled, ("python", PythonVersion ?? PythonCommand))
        : BridgeDiagnostics.Create(BridgeDiagnostics.ImportFailed, ("erro", ImportError ?? "erro desconhecido"));
}

/// <summary>Resultado da busca: a instalação (nula se não há Python) e os diagnósticos.</summary>
public sealed record LocateResult(OpenSeesInstallation? Installation, IReadOnlyList<Diagnostic> Diagnostics)
{
    /// <summary>Verdadeiro quando há OpenSeesPy pronto para rodar.</summary>
    public bool IsUsable => Installation?.IsUsable == true;
}

/// <summary>Versão instalada e a mais recente publicada no PyPI.</summary>
public sealed record UpdateCheck(string? Installed, string? Latest, bool NewerAvailable, IReadOnlyList<Diagnostic> Diagnostics);

/// <summary>
/// Localizador: acha o Python e o OpenSeesPy (ou confere um executável do OpenSees indicado), informa as versões e
/// consulta no PyPI se há versão nova.
/// </summary>
public static class OpenSeesLocator
{
    /// <summary>Variável de ambiente com o caminho do Python a usar (tem preferência sobre a busca).</summary>
    public const string PythonEnvironmentVariable = "REACAO_OPENSEES_PYTHON";

    /// <summary>Endereço da consulta da última versão publicada.</summary>
    public const string PyPiUrl = "https://pypi.org/pypi/openseespy/json";

    private const string Marker = "REACAO_JSON:";

    private const string ProbePython = """
import json, platform, sys
r = {"python": platform.python_version(), "executavel": sys.executable, "pacote": None}
try:
    from importlib.metadata import version
    r["pacote"] = version("openseespy")
except Exception:
    pass
print("REACAO_JSON:" + json.dumps(r))
""";

    private const string ProbeOpenSees = """
import json
r = {"opensees": None, "erro": None}
try:
    import openseespy.opensees as ops
    r["opensees"] = str(ops.version())
except BaseException as e:
    r["erro"] = "%s: %s" % (type(e).__name__, e)
print("REACAO_JSON:" + json.dumps(r))
""";

    private static readonly TimeSpan ProbeTimeout = TimeSpan.FromSeconds(60);

    /// <summary>
    /// Procura o Python (o indicado, o da variável <see cref="PythonEnvironmentVariable"/>, <c>python3</c>,
    /// <c>python</c> e, no Windows, <c>py -3</c>) e confere o OpenSeesPy nele. Fica com o primeiro Python que tem o
    /// OpenSeesPy funcionando; se nenhum tem, com o primeiro Python encontrado.
    /// </summary>
    public static async Task<LocateResult> LocateAsync(string? pythonPath = null, CancellationToken cancellationToken = default)
    {
        OpenSeesInstallation? first = null;
        foreach (var (command, arguments) in Candidates(pythonPath))
        {
            var found = await ProbeAsync(command, arguments, cancellationToken).ConfigureAwait(false);
            if (found is null)
            {
                continue;
            }

            if (found.IsUsable)
            {
                return new LocateResult(found, Array.Empty<Diagnostic>());
            }

            first ??= found;
        }

        return first is null
            ? new LocateResult(null, new[] { BridgeDiagnostics.Create(BridgeDiagnostics.PythonNotFound) })
            : new LocateResult(first, new[] { first.MissingDiagnostic() });
    }

    internal static IEnumerable<(string Command, string[] Arguments)> Candidates(string? pythonPath)
    {
        if (!string.IsNullOrWhiteSpace(pythonPath))
        {
            yield return (pythonPath, Array.Empty<string>());
            yield break; // caminho indicado pelo usuário: não troca por outro em silêncio
        }

        var environment = Environment.GetEnvironmentVariable(PythonEnvironmentVariable);
        if (!string.IsNullOrWhiteSpace(environment))
        {
            yield return (environment, Array.Empty<string>());
        }

        yield return ("python3", Array.Empty<string>());
        yield return ("python", Array.Empty<string>());
        if (OperatingSystem.IsWindows())
        {
            yield return ("py", new[] { "-3" });
        }
    }

    internal static async Task<OpenSeesInstallation?> ProbeAsync(string command, string[] arguments, CancellationToken cancellationToken)
    {
        var python = await RunProbeAsync(command, arguments, ProbePython, cancellationToken).ConfigureAwait(false);
        if (python is null)
        {
            return null;
        }

        using (python)
        {
            var version = python.RootElement.GetProperty("python").GetString();
            var package = python.RootElement.GetProperty("pacote");
            if (package.ValueKind != JsonValueKind.String)
            {
                return new OpenSeesInstallation(command, arguments, version, null, null);
            }

            using var opensees = await RunProbeAsync(command, arguments, ProbeOpenSees, cancellationToken).ConfigureAwait(false);
            if (opensees is null)
            {
                return new OpenSeesInstallation(command, arguments, version, package.GetString(), null, "o Python terminou ao carregar o pacote");
            }

            var loaded = opensees.RootElement.GetProperty("opensees");
            var error = opensees.RootElement.GetProperty("erro");
            return new OpenSeesInstallation(
                command,
                arguments,
                version,
                package.GetString(),
                loaded.ValueKind == JsonValueKind.String ? loaded.GetString() : null,
                error.ValueKind == JsonValueKind.String ? error.GetString() : null);
        }
    }

    private static async Task<JsonDocument?> RunProbeAsync(string command, string[] arguments, string code, CancellationToken cancellationToken)
    {
        var output = await ProcessRunner.RunAsync(command, arguments.Append("-c").Append(code), null, ProbeTimeout, cancellationToken).ConfigureAwait(false);
        cancellationToken.ThrowIfCancellationRequested();
        var line = output.StandardOutput.Split('\n').Select(l => l.Trim()).LastOrDefault(l => l.StartsWith(Marker, StringComparison.Ordinal));
        if (!output.Started || line is null)
        {
            return null;
        }

        try
        {
            return JsonDocument.Parse(line[Marker.Length..]);
        }
        catch (JsonException)
        {
            return null;
        }
    }

    /// <summary>
    /// Confere um executável do OpenSees (Tcl) indicado pelo usuário e lê a versão. A instalação devolvida roda os
    /// modelos por script Tcl (<see cref="OpenSeesInstallation.Language"/>).
    /// </summary>
    public static async Task<LocateResult> LocateExecutableAsync(string executablePath, CancellationToken cancellationToken = default)
    {
        ArgumentException.ThrowIfNullOrWhiteSpace(executablePath);
        var directory = Path.Combine(Path.GetTempPath(), "reacao-opensees-" + Guid.NewGuid().ToString("N"));
        Directory.CreateDirectory(directory);
        try
        {
            var script = Path.Combine(directory, "versao.tcl");
            await File.WriteAllTextAsync(script, "puts \"REACAO_VERSAO:[version]\"\nexit\n", cancellationToken).ConfigureAwait(false);
            var output = await ProcessRunner.RunAsync(executablePath, new[] { script }, directory, ProbeTimeout, cancellationToken).ConfigureAwait(false);
            cancellationToken.ThrowIfCancellationRequested();
            const string marker = "REACAO_VERSAO:";
            var line = (output.StandardOutput + "\n" + output.StandardError).Split('\n').Select(l => l.Trim()).LastOrDefault(l => l.StartsWith(marker, StringComparison.Ordinal));
            if (!output.Started || line is null)
            {
                return new LocateResult(null, new[] { BridgeDiagnostics.Create(BridgeDiagnostics.ExecutableNotFound, ("caminho", executablePath)) });
            }

            var installation = new OpenSeesInstallation(executablePath, Array.Empty<string>(), null, null, line[marker.Length..].Trim()) { IsExecutable = true };
            return new LocateResult(installation, Array.Empty<Diagnostic>());
        }
        finally
        {
            try
            {
                Directory.Delete(directory, recursive: true);
            }
            catch (Exception ex) when (ex is IOException or UnauthorizedAccessException)
            {
                // pasta temporária ainda em uso
            }
        }
    }

    /// <summary>
    /// Consulta no PyPI a versão mais recente do OpenSeesPy e diz se é mais nova que a instalada. Sem rede, devolve
    /// <c>OPENSEES_PYPI_INDISPONIVEL</c> e segue: a falta da consulta não impede o uso.
    /// </summary>
    public static async Task<UpdateCheck> CheckForUpdateAsync(OpenSeesInstallation? installation, HttpClient http, CancellationToken cancellationToken = default)
    {
        ArgumentNullException.ThrowIfNull(http);
        var installed = installation?.PackageVersion;
        try
        {
            using var response = await http.GetAsync(PyPiUrl, cancellationToken).ConfigureAwait(false);
            response.EnsureSuccessStatusCode();
            using var document = JsonDocument.Parse(await response.Content.ReadAsStringAsync(cancellationToken).ConfigureAwait(false));
            var latest = document.RootElement.GetProperty("info").GetProperty("version").GetString();
            var newer = installed is not null && latest is not null && CompareVersions(latest, installed) > 0;
            var diagnostics = newer
                ? new[] { BridgeDiagnostics.Create(BridgeDiagnostics.NewerVersion, ("nova", latest!), ("instalada", installed!)) }
                : Array.Empty<Diagnostic>();
            return new UpdateCheck(installed, latest, newer, diagnostics);
        }
        catch (Exception ex) when (ex is HttpRequestException or JsonException or KeyNotFoundException or InvalidOperationException || (ex is TaskCanceledException && !cancellationToken.IsCancellationRequested))
        {
            return new UpdateCheck(installed, null, false, new[] { BridgeDiagnostics.Create(BridgeDiagnostics.PyPiUnavailable, ("erro", ex.Message)) });
        }
    }

    /// <summary>Compara versões do tipo <c>3.8.0.0</c> pelos números, da esquerda para a direita.</summary>
    public static int CompareVersions(string a, string b)
    {
        static int[] Parts(string v) => v.Split('.', '-', '+')
            .Select(p => new string(p.TakeWhile(char.IsDigit).ToArray()))
            .TakeWhile(p => p.Length > 0)
            .Select(p => int.Parse(p, CultureInfo.InvariantCulture))
            .ToArray();
        var x = Parts(a);
        var y = Parts(b);
        for (var i = 0; i < Math.Max(x.Length, y.Length); i++)
        {
            var c = (i < x.Length ? x[i] : 0).CompareTo(i < y.Length ? y[i] : 0);
            if (c != 0)
            {
                return c;
            }
        }

        return 0;
    }
}
