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
            var path = AutoSavePath;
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

    private string AutoSavePath => Path.Combine(AutoSaveFolder, (Session.FileName ?? ExampleName ?? _l["title.untitled"]) + ModelFile.Extension);

    /// <summary>
    /// Cópias automáticas que ficaram de uma sessão que não fechou bem (queda ou falta de luz), a mais nova primeiro. A
    /// cópia some quando o projeto é salvo ou fechado normalmente.
    /// </summary>
    public IReadOnlyList<string> RecoverableCopies =>
        Directory.Exists(AutoSaveFolder)
            ? new DirectoryInfo(AutoSaveFolder).GetFiles("*" + ModelFile.Extension).OrderByDescending(f => f.LastWriteTimeUtc).Select(f => f.FullName).ToList()
            : [];

    /// <summary>Apaga a cópia automática do projeto aberto (depois de salvar ou ao fechar sem perder nada).</summary>
    public void DropAutoSave(string? path = null)
    {
        try
        {
            File.Delete(path ?? AutoSavePath);
        }
        catch (Exception e) when (e is IOException or UnauthorizedAccessException)
        {
            // Fica a cópia velha: na próxima vez ela aparece para recuperar, sem perder nada.
        }
    }

    /// <summary>Na abertura do programa, avisa na barra de mensagens que há cópia para recuperar.</summary>
    public void AnnounceRecoverableCopies()
    {
        if (RecoverableCopies.Count > 0)
            Message = _l.Format("environment.recoverable", RecoverableCopies.Count);
    }

    public void RecoverLastCopy()
    {
        if (RecoverableCopies.Count > 0)
            RecoverCopy(RecoverableCopies[0]);
    }

    public void RecoverCopy(string path) => Track(RecoverCopyAsync(path));

    /// <summary>
    /// Abre a cópia automática como projeto novo, não salvo e com alterações, para o usuário salvar onde quiser. A cópia
    /// só é apagada depois que ele salvar.
    /// </summary>
    public async Task RecoverCopyAsync(string path)
    {
        if (!await ConfirmDiscardAsync())
            return;
        try
        {
            var json = await File.ReadAllTextAsync(path);
            _refitViews = true;
            Session.OpenRecovered(json);
            ExampleName = Path.GetFileNameWithoutExtension(path);
            Ribbon.IsLocked = false;
            RefreshTexts();
            Message = _l.Format("environment.recovered", path);
        }
        catch (Exception e) when (e is InvalidDataException or IOException or UnauthorizedAccessException or InvalidOperationException or ArgumentException)
        {
            await Dialogs.ShowErrorAsync(_l["dialog.openError.title"], e.Message);
        }
    }
}
