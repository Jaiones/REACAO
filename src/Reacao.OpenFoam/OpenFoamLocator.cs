using System.Text.RegularExpressions;

namespace Reacao.OpenFoam;

/// <summary>Linha de distribuição do OpenFOAM (ADR 0230, decisão 8).</summary>
public enum OpenFoamLine
{
    /// <summary>OpenCFD/ESI (openfoam.com), versões vAAMM.</summary>
    OpenCfd,

    /// <summary>OpenFOAM Foundation (openfoam.org), versões numeradas.</summary>
    Foundation,
}

/// <summary>Como o Reação chega à instalação.</summary>
public enum OpenFoamHost
{
    /// <summary>Linux nativo (ou outra instalação com bash no caminho).</summary>
    Native,

    /// <summary>Distribuição do WSL no Windows (localização pelo <c>wsl.exe</c> fica para a F.3).</summary>
    Wsl,

    /// <summary>blueCFD-Core, compilação nativa no Windows.</summary>
    BlueCfd,
}

/// <summary>Instalação achada: o <c>etc/bashrc</c> que prepara o ambiente, a linha, a versão e se está na lista testada.</summary>
public sealed record OpenFoamInstallation(string Bashrc, OpenFoamLine Line, string Version, OpenFoamHost Host)
{
    /// <summary>Distribuição do WSL (só quando <see cref="Host"/> é <see cref="OpenFoamHost.Wsl"/>).</summary>
    public string? Distro { get; init; }

    /// <summary>Versão dentro da lista testada (OpenCFD ≥ v2406, Foundation ≥ 12; ADR 0230, decisão 8).</summary>
    public bool IsTested => Line == OpenFoamLine.OpenCfd
        ? int.TryParse(Version.TrimStart('v'), out var v) && v >= 2406
        : Version == "dev" || int.TryParse(Version.Split('.')[0], out var n) && n >= 12;
}

/// <summary>
/// Acha a instalação do OpenFOAM pelo sistema de arquivos, na ordem da ADR 0230 (decisão 9): caminho informado,
/// variável <c>REACAO_OPENFOAM</c>, <c>WM_PROJECT_DIR</c>, pacotes do Linux e blueCFD-Core no Windows. A versão sai da
/// linha <c>WM_PROJECT_VERSION=</c> do <c>etc/bashrc</c>; nada é executado aqui.
/// </summary>
public static class OpenFoamLocator
{
    private static readonly Regex VersionLine = new(@"^\s*(?:export\s+)?WM_PROJECT_VERSION=['""]?([^'""\s;]+)", RegexOptions.Multiline);

    /// <summary>
    /// Procura a instalação. <paramref name="configured"/> é o caminho das configurações do App (a pasta da instalação
    /// ou o próprio <c>etc/bashrc</c>). <paramref name="environment"/> e <paramref name="roots"/> existem para os testes;
    /// nulos, valem as variáveis do processo e as pastas padrão do sistema.
    /// </summary>
    public static OpenFoamInstallation? Locate(
        string? configured = null, Func<string, string?>? environment = null, IReadOnlyList<string>? roots = null)
    {
        environment ??= Environment.GetEnvironmentVariable;
        foreach (var explicitPath in new[] { configured, environment("REACAO_OPENFOAM"), environment("WM_PROJECT_DIR") })
        {
            if (string.IsNullOrWhiteSpace(explicitPath)) continue;
            var found = Inspect(explicitPath);
            if (found is not null) return found;
        }

        return Candidates(roots ?? DefaultRoots())
            .Select(Inspect)
            .OfType<OpenFoamInstallation>()
            .OrderByDescending(i => i.IsTested)
            .ThenByDescending(i => SortKey(i.Version))
            .FirstOrDefault();
    }

    /// <summary>Lê uma instalação a partir da pasta dela ou do <c>etc/bashrc</c>; nulo se não for uma.</summary>
    public static OpenFoamInstallation? Inspect(string path)
    {
        var bashrc = File.Exists(path) ? path : Path.Combine(path, "etc", "bashrc");
        if (!File.Exists(bashrc)) return null;
        var match = VersionLine.Match(File.ReadAllText(bashrc));
        if (!match.Success) return null;
        var version = match.Groups[1].Value;
        // OpenCFD numera vAAMM; a Foundation usa números (12, 13) ou "dev".
        var line = Regex.IsMatch(version, @"^v\d{4}") ? OpenFoamLine.OpenCfd : OpenFoamLine.Foundation;
        var host = bashrc.Contains("blueCFD", StringComparison.OrdinalIgnoreCase) ? OpenFoamHost.BlueCfd : OpenFoamHost.Native;
        return new OpenFoamInstallation(Path.GetFullPath(bashrc), line, version, host);
    }

    // Pastas que guardam instalações: pacotes OpenCFD (/usr/lib/openfoam/openfoam2606), Foundation (/opt/openfoam12)
    // e blueCFD-Core (C:\Program Files\blueCFD-Core-2024\OpenFOAM-12).
    private static IEnumerable<string> Candidates(IEnumerable<string> roots)
    {
        foreach (var root in roots.Where(Directory.Exists))
        {
            foreach (var dir in Directory.EnumerateDirectories(root))
            {
                var name = Path.GetFileName(dir);
                if (name.StartsWith("openfoam", StringComparison.OrdinalIgnoreCase)) yield return dir;
                else if (name.StartsWith("blueCFD-Core", StringComparison.OrdinalIgnoreCase))
                    foreach (var inner in Directory.EnumerateDirectories(dir, "OpenFOAM-*")) yield return inner;
            }
        }
    }

    private static IReadOnlyList<string> DefaultRoots() => OperatingSystem.IsWindows()
        ? [Environment.GetFolderPath(Environment.SpecialFolder.ProgramFiles)]
        : ["/usr/lib/openfoam", "/opt"];

    private static int SortKey(string version) =>
        version == "dev" ? int.MaxValue : int.TryParse(version.TrimStart('v').Split('.')[0], out var n) ? n : 0;
}
