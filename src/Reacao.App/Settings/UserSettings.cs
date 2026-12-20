using System.Text.Json;
using System.Text.Json.Serialization;

namespace Reacao.App.Settings;

/// <summary>Tema da interface.</summary>
[JsonConverter(typeof(JsonStringEnumConverter))]
public enum AppTheme
{
    Dark,
    Light,
}

/// <summary>
/// Preferências do usuário. É estado só de tela: fica fora do arquivo <c>.reacao</c> (ADR 0015 e ADR 0020, decisão 4).
/// </summary>
public sealed record UserSettings
{
    public AppTheme Theme { get; init; } = AppTheme.Dark;

    public string Language { get; init; } = "pt-BR";

    /// <summary>Mostrar na faixa os comandos de versões futuras (ADR 0020, decisão 7).</summary>
    public bool ShowFutureFeatures { get; init; } = true;

    /// <summary>Unidades de exibição (só a tela; o núcleo continua em kN e m).</summary>
    public Reacao.Editor.Scene.DisplayUnits Units { get; init; } = Reacao.Editor.Scene.DisplayUnits.Default;

    /// <summary>Python com o OpenSeesPy; vazio procura sozinho (variável REACAO_OPENSEES_PYTHON, python3, python, py).</summary>
    public string? OpenSeesPython { get; init; }

    /// <summary>Pasta do OpenFOAM ou o etc/bashrc dela; vazio procura sozinho (ADR 0230, decisão 9).</summary>
    public string? OpenFoamPath { get; init; }

    /// <summary>Projetos abertos ou salvos por último, o mais recente primeiro (até <see cref="MaxRecentFiles"/>).</summary>
    public IReadOnlyList<string> RecentFiles { get; init; } = [];

    /// <summary>Intervalo da cópia automática do projeto com alterações (minutos); 0 desliga.</summary>
    public int AutoSaveMinutes { get; init; } = 5;

    /// <summary>Vistas pela placa de vídeo (OpenGL, ADR 0020, decisão 2); desligado, tudo no Skia.</summary>
    public bool UseOpenGl { get; init; } = true;

    public const int MaxRecentFiles = 8;

    // A lista de recentes compara pelo conteúdo, para o registro continuar valendo como valor.
    public bool Equals(UserSettings? other) =>
        other is not null && Theme == other.Theme && Language == other.Language && ShowFutureFeatures == other.ShowFutureFeatures
        && Units == other.Units && OpenSeesPython == other.OpenSeesPython && RecentFiles.SequenceEqual(other.RecentFiles)
        && AutoSaveMinutes == other.AutoSaveMinutes && OpenFoamPath == other.OpenFoamPath && UseOpenGl == other.UseOpenGl;

    public override int GetHashCode() => HashCode.Combine(HashCode.Combine(Theme, Language, ShowFutureFeatures, Units, OpenSeesPython, RecentFiles.Count, AutoSaveMinutes, OpenFoamPath), UseOpenGl);
}

/// <summary>
/// Lê e grava as preferências em JSON na pasta de dados do usuário.
/// Arquivo ausente ou ilegível devolve os padrões, sem interromper a abertura do programa.
/// </summary>
public sealed class UserSettingsStore
{
    private static readonly JsonSerializerOptions Options = new() { WriteIndented = true };

    public UserSettingsStore(string? path = null)
    {
        Path = path ?? DefaultPath();
    }

    /// <summary>Caminho do arquivo de preferências.</summary>
    public string Path { get; }

    /// <summary>Pasta padrão: <c>%APPDATA%/Reacao/settings.json</c> (ou equivalente no Linux e no macOS).</summary>
    public static string DefaultPath() =>
        System.IO.Path.Combine(Environment.GetFolderPath(Environment.SpecialFolder.ApplicationData), "Reacao", "settings.json");

    public UserSettings Load()
    {
        try
        {
            if (!File.Exists(Path))
                return new UserSettings();
            return JsonSerializer.Deserialize<UserSettings>(File.ReadAllText(Path), Options) ?? new UserSettings();
        }
        catch (Exception e) when (e is JsonException or IOException or UnauthorizedAccessException or NotSupportedException)
        {
            return new UserSettings();
        }
    }

    public void Save(UserSettings settings)
    {
        Directory.CreateDirectory(System.IO.Path.GetDirectoryName(Path)!);
        File.WriteAllText(Path, JsonSerializer.Serialize(settings, Options));
    }
}
