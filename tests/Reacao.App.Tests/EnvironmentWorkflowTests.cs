using Avalonia.Headless.XUnit;
using Reacao.Core.IO;
using Reacao.Editor.Editing;
using Xunit;

namespace Reacao.App.Tests;

/// <summary>Ambiente da máquina (5.4h): arquivos recentes e cópia automática.</summary>
public sealed class EnvironmentWorkflowTests : IDisposable
{
    private readonly string _dir = Directory.CreateTempSubdirectory("reacao-app-env-").FullName;
    private readonly Shell _shell = new();
    private readonly FakeDialogs _d = new();

    public EnvironmentWorkflowTests()
    {
        _shell.Vm.Dialogs = _d;
        _shell.Vm.Files = _d;
    }

    public void Dispose()
    {
        _shell.Dispose();
        Directory.Delete(_dir, recursive: true);
    }

    private async Task<string> SaveExampleAs(string name)
    {
        await _shell.Vm.OpenExampleAsync();
        var path = Path.Combine(_dir, name);
        _d.SavePaths.Enqueue(path);
        Assert.True(await _shell.Vm.SaveProjectAsync(saveAs: true));
        return path;
    }

    [Fact]
    public async Task Saved_project_goes_to_the_top_of_recents_and_persists()
    {
        var a = await SaveExampleAs("a.reacao");
        var b = await SaveExampleAs("b.reacao");
        await SaveExampleAs("a.reacao");
        Assert.Equal([a, b], _shell.Vm.RecentFiles);
        Assert.Equal([a, b], _shell.Store.Load().RecentFiles);
    }

    [Fact]
    public async Task Missing_recent_is_dropped_after_the_open_error()
    {
        var a = await SaveExampleAs("a.reacao");
        File.Delete(a);
        _shell.Vm.OpenRecent(a);
        await _shell.Vm.LastOperation;
        Assert.Single(_d.Errors);
        Assert.Empty(_shell.Vm.RecentFiles);
    }

    /// <summary>Duplo clique no .reacao (10.4): espera a janela, porque o arquivo pode chegar antes dela.</summary>
    [AvaloniaFact]
    public async Task File_sent_by_the_system_opens_when_the_window_shows()
    {
        var a = await SaveExampleAs("a.reacao");
        var b = await SaveExampleAs("b.reacao");
        var window = new Avalonia.Controls.Window();
        App.OpenFromSystem(window, _shell.Vm, a);
        Assert.Equal(b, _shell.Vm.Session.FilePath);
        window.Show();
        await _shell.Vm.LastOperation;
        Assert.Equal(a, _shell.Vm.Session.FilePath);

        App.OpenFromSystem(window, _shell.Vm, b);
        await _shell.Vm.LastOperation;
        Assert.Equal(b, _shell.Vm.Session.FilePath);
        window.Close();
    }

    [Fact]
    public async Task Autosave_writes_a_copy_only_when_dirty_and_keeps_the_dirty_state()
    {
        var a = await SaveExampleAs("a.reacao");
        Assert.Null(_shell.Vm.AutoSave());

        _shell.Vm.Session.History.Execute(ModelEdits.MoveNodes([2], 0, 0, 0.5));
        var copy = _shell.Vm.AutoSave();
        Assert.NotNull(copy);
        Assert.StartsWith(_shell.Vm.AutoSaveFolder, copy);
        Assert.Equal(47, ModelFile.Load(copy).Members.Count);
        Assert.True(_shell.Vm.IsDirty);
        Assert.NotEqual(File.ReadAllText(a), File.ReadAllText(copy)); // o arquivo do usuário fica como estava
    }

    [Fact]
    public async Task Copy_left_by_a_crash_is_announced_recovered_as_unsaved_and_dropped_after_saving()
    {
        var a = await SaveExampleAs("a.reacao");
        _shell.Vm.Session.History.Execute(ModelEdits.MoveNodes([2], 0, 0, 0.5));
        var copy = _shell.Vm.AutoSave()!;

        // "Queda": o programa volta sem fechar o projeto; a cópia continua lá.
        _d.Answers.Enqueue(Reacao.App.Services.SaveChoice.Discard);
        await _shell.Vm.NewProjectAsync();
        _shell.Vm.AnnounceRecoverableCopies();
        Assert.Equal([copy], _shell.Vm.RecoverableCopies);
        Assert.Contains("Recuperar", _shell.Vm.Message);
        Assert.True(_shell.Vm.Registry.Get("file.recover").IsEnabled);

        await _shell.Vm.RecoverCopyAsync(copy);
        Assert.Null(_shell.Vm.Session.FilePath);
        Assert.True(_shell.Vm.IsDirty); // fechar sem salvar pergunta antes
        Assert.Equal(0.5, _shell.Vm.Session.Document.Nodes[2].Z - ModelFile.Load(a).GetNode(2).Z, 9);

        _d.SavePaths.Enqueue(Path.Combine(_dir, "recuperado.reacao"));
        Assert.True(await _shell.Vm.SaveProjectAsync(saveAs: true));
        Assert.False(File.Exists(copy));
        Assert.Empty(_shell.Vm.RecoverableCopies);
    }

    [Fact]
    public async Task Damaged_file_points_to_its_automatic_copy()
    {
        var a = await SaveExampleAs("a.reacao");
        _shell.Vm.Session.History.Execute(ModelEdits.MoveNodes([2], 0, 0, 0.5));
        var copy = _shell.Vm.AutoSave()!;
        var text = File.ReadAllText(a);
        File.WriteAllText(a, text[..(text.Length / 2)]); // cortado numa cópia para o pen drive
        _d.Answers.Enqueue(Reacao.App.Services.SaveChoice.Discard);
        await _shell.Vm.OpenProjectAsync(a);
        var error = Assert.Single(_d.Errors).Message;
        Assert.Contains("incompleto", error);
        Assert.Contains(copy, error);
        Assert.Contains("Recuperar", error);
    }
}
