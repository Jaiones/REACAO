using Reacao.OpenSees;
using Xunit;

namespace Reacao.OpenSees.Tests;

/// <summary>
/// O OpenSeesPy desta máquina, procurado uma vez só. Os testes da categoria "OpenSees" chamam <see cref="Require"/>:
/// sem o OpenSeesPy, são pulados; com <c>REACAO_OPENSEES_OBRIGATORIO=1</c> (job semanal do CI), falham.
/// </summary>
internal static class OpenSeesAvailability
{
    public const string Category = "OpenSees";
    public const string RequiredVariable = "REACAO_OPENSEES_OBRIGATORIO";

    private static readonly Lazy<LocateResult> Located = new(() => OpenSeesLocator.LocateAsync().GetAwaiter().GetResult());

    public static LocateResult Result => Located.Value;

    public static bool Required => Environment.GetEnvironmentVariable(RequiredVariable) is "1" or "true";

    public const string TclVariable = "REACAO_OPENSEES_TCL";
    public const string TclPythonVariable = "REACAO_OPENSEES_TCL_PYTHON";

    /// <summary>Verdadeiro com um OpenSees.exe indicado em <c>REACAO_OPENSEES_TCL</c>; falso com o executável simulado.</summary>
    public static bool OfficialTcl => !string.IsNullOrWhiteSpace(Environment.GetEnvironmentVariable(TclVariable));

    private static readonly Lazy<LocateResult?> LocatedTcl = new(LocateTcl);

    /// <summary>
    /// O executável do OpenSees (Tcl) para os testes: o indicado em <c>REACAO_OPENSEES_TCL</c> ou, com
    /// <c>REACAO_OPENSEES_TCL_PYTHON</c> (um Python com tkinter e OpenSeesPy), o executável simulado de
    /// <c>Tcl/opensees_tcl.py</c>: interpretador Tcl de verdade com os comandos do OpenSees ligados ao OpenSeesPy.
    /// </summary>
    public static OpenSeesInstallation RequireTcl()
    {
        var located = LocatedTcl.Value;
        Assert.SkipWhen(located is null && !Required, "Executável do OpenSees (Tcl) não indicado (REACAO_OPENSEES_TCL ou REACAO_OPENSEES_TCL_PYTHON).");
        Assert.True(located?.IsUsable == true, "Executável do OpenSees (Tcl) obrigatório e não encontrado: " + string.Join(" | ", located?.Diagnostics.Select(d => d.Message) ?? Array.Empty<string>()));
        return located!.Installation!;
    }

    private static LocateResult? LocateTcl()
    {
        var executable = Environment.GetEnvironmentVariable(TclVariable);
        if (string.IsNullOrWhiteSpace(executable))
        {
            var python = Environment.GetEnvironmentVariable(TclPythonVariable);
            if (string.IsNullOrWhiteSpace(python))
            {
                return null;
            }

            var shim = Path.Combine(AppContext.BaseDirectory, "Tcl", "opensees_tcl.py");
            var directory = Path.Combine(Path.GetTempPath(), "reacao-opensees-tcl");
            Directory.CreateDirectory(directory);
            if (OperatingSystem.IsWindows())
            {
                executable = Path.Combine(directory, "opensees_tcl.cmd");
                File.WriteAllText(executable, $"@\"{python}\" \"{shim}\" %*\r\n");
            }
            else
            {
                executable = Path.Combine(directory, "opensees_tcl");
                File.WriteAllText(executable, $"#!/bin/sh\nexec \"{python}\" \"{shim}\" \"$@\"\n");
                File.SetUnixFileMode(executable, UnixFileMode.UserRead | UnixFileMode.UserWrite | UnixFileMode.UserExecute);
            }
        }

        return OpenSeesLocator.LocateExecutableAsync(executable).GetAwaiter().GetResult();
    }

    /// <summary>O Python desta máquina (com ou sem OpenSeesPy), ou pula o teste.</summary>
    public static OpenSeesInstallation RequirePython()
    {
        Assert.SkipWhen(Result.Installation is null && !Required, "Python não encontrado nesta máquina.");
        Assert.NotNull(Result.Installation);
        return Result.Installation!;
    }

    /// <summary>O OpenSeesPy desta máquina, ou pula o teste (ou falha, se for obrigatório).</summary>
    public static OpenSeesInstallation Require()
    {
        Assert.SkipWhen(!Result.IsUsable && !Required, "OpenSeesPy não instalado nesta máquina (python -m pip install openseespy).");
        Assert.True(Result.IsUsable, "OpenSeesPy obrigatório e não encontrado: " + string.Join(" | ", Result.Diagnostics.Select(d => d.Message)));
        return Result.Installation!;
    }
}
