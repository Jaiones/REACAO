using System.Net;
using System.Text.RegularExpressions;
using Reacao.Core.Diagnostics;

namespace Reacao.OpenSees;

/// <summary>
/// Termos de uso do OpenSees a mostrar antes da instalação (ADR 0017, itens 2 e 7). O texto da licença é da
/// Universidade da Califórnia e não fica no repositório do Reação: a interface mostra o endereço oficial, o resumo
/// escrito com palavras próprias e, havendo rede, o texto baixado na hora (<see cref="OpenSeesLicense.FetchAsync"/>).
/// </summary>
/// <param name="Url">Endereço oficial dos termos.</param>
/// <param name="SummaryPtBr">Resumo em português, com palavras próprias. Não substitui o texto oficial.</param>
/// <param name="SummaryEnUs">O mesmo resumo em inglês.</param>
/// <param name="FullText">Texto oficial baixado do endereço; nulo se ainda não foi baixado ou não havia rede.</param>
public sealed record OpenSeesTerms(string Url, string SummaryPtBr, string SummaryEnUs, string? FullText = null);

/// <summary>Registro de que o usuário viu os termos e aceitou. Só nasce de <see cref="OpenSeesLicense.Accept"/>.</summary>
public sealed class TermsAcceptance
{
    internal TermsAcceptance(OpenSeesTerms terms, DateTimeOffset acceptedAt)
    {
        Terms = terms;
        AcceptedAt = acceptedAt;
    }

    /// <summary>Os termos que foram mostrados.</summary>
    public OpenSeesTerms Terms { get; }

    public DateTimeOffset AcceptedAt { get; }
}

/// <summary>Termos de uso do OpenSees e o aceite do usuário.</summary>
public static partial class OpenSeesLicense
{
    public const string Url = "https://opensees.berkeley.edu/OpenSees/copyright.php";

    /// <summary>Os termos a mostrar: endereço oficial e resumo. O texto oficial vem de <see cref="FetchAsync"/>.</summary>
    public static OpenSeesTerms Terms { get; } = new(
        Url,
        "O OpenSees é um programa externo, com direitos da Universidade da Califórnia (The Regents of the University of California) e licença própria, " +
        "diferente da licença do Reação. Em resumo: entidades educacionais, de pesquisa e sem fins lucrativos podem usar, copiar, modificar e distribuir, " +
        "só para fins não comerciais; as demais podem usar, copiar e modificar só para uso interno. Incluir o OpenSees em produto distribuído comercialmente " +
        "pede autorização do escritório de licenciamento da universidade, e o uso em projetos pagos pode exigir licença comercial. O programa é fornecido " +
        "sem garantia. O Reação não distribui o OpenSees nem concede direito algum sobre ele: ao instalar, é você quem aceita os termos, que devem ser lidos " +
        "no endereço oficial.",
        "OpenSees is an external program, copyrighted by The Regents of the University of California, with its own license, different from Reação's. " +
        "In short: educational, research and non-profit entities may use, copy, modify and distribute it for non-commercial purposes only; other entities " +
        "may use, copy and modify it for internal use only. Including OpenSees in a commercially distributed product requires permission from the " +
        "university's licensing office, and use in paid projects may require a commercial license. The program is provided without warranty. Reação does " +
        "not distribute OpenSees nor grant any right over it: by installing, you are the one accepting the terms, which must be read at the official address.");

    /// <summary>
    /// Baixa o texto oficial dos termos para a interface mostrar. Sem rede, devolve os termos só com o endereço e o
    /// resumo (o usuário ainda pode abrir o endereço no navegador).
    /// </summary>
    public static async Task<OpenSeesTerms> FetchAsync(HttpClient http, CancellationToken cancellationToken = default)
    {
        ArgumentNullException.ThrowIfNull(http);
        try
        {
            var html = await http.GetStringAsync(Url, cancellationToken).ConfigureAwait(false);
            var text = WebUtility.HtmlDecode(Tags().Replace(Scripts().Replace(html, " "), " "));
            text = Blank().Replace(text, " ").Trim();
            return text.Length == 0 ? Terms : Terms with { FullText = text };
        }
        catch (Exception ex) when (ex is HttpRequestException || (ex is TaskCanceledException && !cancellationToken.IsCancellationRequested))
        {
            return Terms;
        }
    }

    /// <summary>
    /// Registra o aceite. Chame só depois de mostrar ao usuário <paramref name="shown"/> (o endereço, o resumo e, se
    /// houver, o texto oficial) e de ele confirmar.
    /// </summary>
    public static TermsAcceptance Accept(OpenSeesTerms shown, DateTimeOffset acceptedAt)
    {
        ArgumentNullException.ThrowIfNull(shown);
        return new TermsAcceptance(shown, acceptedAt);
    }

    [GeneratedRegex("<(script|style)[^>]*>.*?</\\1>", RegexOptions.Singleline | RegexOptions.IgnoreCase)]
    private static partial Regex Scripts();

    [GeneratedRegex("<[^>]+>")]
    private static partial Regex Tags();

    [GeneratedRegex("\\s+")]
    private static partial Regex Blank();
}

/// <summary>Resultado da instalação ou atualização.</summary>
public sealed record InstallResult(bool Succeeded, LocateResult? Located, ProcessOutput? Process, IReadOnlyList<Diagnostic> Diagnostics);

/// <summary>
/// Instala ou atualiza o OpenSeesPy no Python do usuário com <c>python -m pip install --upgrade openseespy</c>, só
/// depois do aceite dos termos de uso do OpenSees.
/// </summary>
public static class OpenSeesInstaller
{
    /// <summary>Os argumentos do pip, depois do comando do Python.</summary>
    public static IReadOnlyList<string> PipArguments { get; } = new[] { "-m", "pip", "install", "--upgrade", "openseespy" };

    /// <param name="python">O Python em que instalar (de <see cref="OpenSeesLocator.LocateAsync"/>, mesmo sem o OpenSeesPy).</param>
    /// <param name="acceptance">O aceite dos termos (<see cref="OpenSeesLicense.Accept"/>); sem ele nada é instalado.</param>
    public static async Task<InstallResult> InstallOrUpdateAsync(
        OpenSeesInstallation python,
        TermsAcceptance? acceptance,
        TimeSpan? timeout = null,
        CancellationToken cancellationToken = default)
    {
        ArgumentNullException.ThrowIfNull(python);
        if (acceptance is null)
        {
            return new InstallResult(false, null, null, new[] { BridgeDiagnostics.Create(BridgeDiagnostics.TermsNotAccepted) });
        }

        if (python.IsExecutable)
        {
            return new InstallResult(false, null, null, new[] { BridgeDiagnostics.Create(BridgeDiagnostics.ExecutableCannotRun) });
        }

        var output = await ProcessRunner.RunAsync(
            python.PythonCommand,
            python.PythonArguments.Concat(PipArguments),
            null,
            timeout ?? TimeSpan.FromMinutes(15),
            cancellationToken).ConfigureAwait(false);
        if (!output.Started)
        {
            return new InstallResult(false, null, output, new[] { BridgeDiagnostics.Create(BridgeDiagnostics.PythonNotFound) });
        }

        if (output.Canceled)
        {
            return new InstallResult(false, null, output, new[] { BridgeDiagnostics.Create(BridgeDiagnostics.Canceled) });
        }

        if (output.TimedOut || output.ExitCode != 0)
        {
            return new InstallResult(false, null, output, new[] { BridgeDiagnostics.Create(BridgeDiagnostics.InstallFailed, ("codigo", output.ExitCode ?? -1), ("saida", output.Tail())) });
        }

        var located = await OpenSeesLocator.LocateAsync(python.PythonCommand, cancellationToken).ConfigureAwait(false);
        if (python.PythonArguments.Count > 0)
        {
            var probed = await OpenSeesLocator.ProbeAsync(python.PythonCommand, python.PythonArguments.ToArray(), cancellationToken).ConfigureAwait(false);
            located = probed is null
                ? new LocateResult(null, new[] { BridgeDiagnostics.Create(BridgeDiagnostics.PythonNotFound) })
                : new LocateResult(probed, probed.IsUsable ? Array.Empty<Diagnostic>() : new[] { probed.MissingDiagnostic() });
        }

        return new InstallResult(located.IsUsable, located, output, located.Diagnostics);
    }
}
