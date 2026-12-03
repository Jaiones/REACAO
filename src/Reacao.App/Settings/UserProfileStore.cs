using Reacao.Editor.Catalog;

namespace Reacao.App.Settings;

/// <summary>
/// Catálogo de perfis do usuário (<c>perfis-usuario.json</c>, na mesma pasta das preferências). O arquivo segue o formato
/// dos catálogos embutidos (<c>docs/catalogos.md</c>) e pode ser copiado para outra máquina ou editado à mão.
/// </summary>
public sealed class UserProfileStore(string path)
{
    public const string FileName = "perfis-usuario.json";

    /// <summary>Arquivo ao lado das preferências.</summary>
    public static UserProfileStore Beside(UserSettingsStore settings) =>
        new(System.IO.Path.Combine(System.IO.Path.GetDirectoryName(settings.Path)!, FileName));

    public string Path { get; } = path;

    /// <summary>Lê os perfis; arquivo ausente dá lista vazia. Arquivo ilegível dá lista vazia e a mensagem do erro.</summary>
    public (IReadOnlyList<UserProfile> Profiles, string? Error) Load()
    {
        try
        {
            return File.Exists(Path) ? (UserProfiles.FromJson(File.ReadAllText(Path)), null) : ([], null);
        }
        catch (Exception e) when (e is InvalidDataException or IOException or UnauthorizedAccessException)
        {
            return ([], e.Message);
        }
    }

    /// <summary>Grava a lista (substitui o arquivo); devolve a mensagem do erro, ou nulo se deu certo.</summary>
    public string? Save(IReadOnlyList<UserProfile> profiles)
    {
        try
        {
            Directory.CreateDirectory(System.IO.Path.GetDirectoryName(Path)!);
            var temp = Path + ".tmp";
            File.WriteAllText(temp, UserProfiles.ToJson(profiles));
            File.Move(temp, Path, overwrite: true);
            return null;
        }
        catch (Exception e) when (e is IOException or UnauthorizedAccessException)
        {
            return e.Message;
        }
    }
}
