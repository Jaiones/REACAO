using Reacao.App.Settings;
using Reacao.Core.IO;
using Reacao.Editor.Session;

namespace Reacao.App.ViewModels;

// Ambiente da máquina (5.4h): arquivos recentes e cópia automática. Ficam nas preferências, fora do .reacao.
public sealed partial class MainWindowViewModel
{
    public IReadOnlyList<string> RecentFiles => _settings.RecentFiles;

    public void OpenRecent(string path) => Track(OpenProjectAsync(path));

    public void OpenLastProject()
    {
        if (RecentFiles.Count > 0)
            OpenRecent(RecentFiles[0]);
    }

    private void RememberRecent(string path)
    {
        var full = Path.GetFullPath(path);
        Update(_settings with
        {
            RecentFiles = RecentFiles.Where(p => !string.Equals(p, full, StringComparison.Ordinal)).Prepend(full).Take(UserSettings.MaxRecentFiles).ToList(),
        });
        Ribbon.RefreshState();
    }

    private void ForgetRecent(string path)
    {
        var full = Path.GetFullPath(path);
        if (!RecentFiles.Contains(full))
            return;
        Update(_settings with { RecentFiles = RecentFiles.Where(p => p != full).ToList() });
        Ribbon.RefreshState();
    }

    /// <summary>Pasta das cópias automáticas, ao lado das preferências.</summary>
    public string AutoSaveFolder => Path.Combine(Path.GetDirectoryName(_store.Path)!, "autosave");

    /// <summary>
    /// Grava uma cópia do projeto com alterações na pasta de cópias automáticas, sem tocar no arquivo do usuário nem
    /// no estado de "salvo". Devolve o caminho gravado, ou nulo quando não havia o que gravar.
    /// </summary>
    public string? AutoSave()
    {
        if (!Session.IsDirty)
            return null;
        try
        {
            Directory.CreateDirectory(AutoSaveFolder);
            var path = Path.Combine(AutoSaveFolder, (Session.FileName ?? ExampleName ?? _l["title.untitled"]) + ModelFile.Extension);
            DocumentSession.WriteSafely(path, ModelFile.ToJson(Session.BuildModel())); // cópia pela metade não serve de rede de segurança
            Message = _l.Format("environment.autosaved", path);
            return path;
        }
        catch (Exception e) when (e is IOException or UnauthorizedAccessException or InvalidOperationException)
        {
            return null; // a cópia é só uma rede de segurança: falhar não pode atrapalhar o trabalho
        }
    }

    public int AutoSaveMinutes => _settings.AutoSaveMinutes;
}
