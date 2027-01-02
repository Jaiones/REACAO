using Reacao.Editor.Catalog;

namespace Reacao.App.Settings;

/// <summary>
/// Cargas do usuário (<c>cargas-usuario.json</c>, na pasta das preferências): valem em todos os projetos e podem ser copiadas
/// para outra máquina.
/// </summary>
public sealed class UserLoadStore(string path)
{
    public const string FileName = "cargas-usuario.json";

    public static UserLoadStore Beside(UserProfileStore profiles) =>
        new(System.IO.Path.Combine(System.IO.Path.GetDirectoryName(profiles.Path)!, FileName));

    public string Path { get; } = path;

    /// <summary>Lê as cargas; arquivo ausente dá lista vazia, e o ilegível, lista vazia com a mensagem do erro.</summary>
    public (IReadOnlyList<UserLoad> Loads, string? Error) Load()
    {
        try
        {
            return File.Exists(Path) ? (LoadLibrary.FromJson(File.ReadAllText(Path)), null) : ([], null);
        }
        catch (Exception e) when (e is InvalidDataException or IOException or UnauthorizedAccessException)
        {
            return ([], e.Message);
        }
    }

    /// <summary>Grava a lista; devolve a mensagem do erro, ou nulo se deu certo.</summary>
    public string? Save(IReadOnlyList<UserLoad> loads)
    {
        try
        {
            Directory.CreateDirectory(System.IO.Path.GetDirectoryName(Path)!);
            var temp = Path + ".tmp";
            File.WriteAllText(temp, LoadLibrary.ToJson(loads));
            File.Move(temp, Path, overwrite: true);
            return null;
        }
        catch (Exception e) when (e is IOException or UnauthorizedAccessException)
        {
            return e.Message;
        }
    }
}
