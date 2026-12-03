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

    /// <summary>
    /// Motor da análise (Reação, OpenSees ou Comparação). Provisório nas preferências até o projeto ter lugar para o
    /// motor oficial (issue #55).
    /// </summary>
    [JsonConverter(typeof(JsonStringEnumConverter<Reacao.Editor.Results.AnalysisEngine>))]
    public Reacao.Editor.Results.AnalysisEngine Engine { get; init; } = Reacao.Editor.Results.AnalysisEngine.Reacao;

    /// <summary>Python com o OpenSeesPy; vazio procura sozinho (variável REACAO_OPENSEES_PYTHON, python3, python, py).</summary>
    public string? OpenSeesPython { get; init; }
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
