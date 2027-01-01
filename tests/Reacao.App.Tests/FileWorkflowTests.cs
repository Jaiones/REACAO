using Reacao.App.Services;
using Reacao.Core.IO;
using Reacao.Editor.Editing;
using Xunit;

namespace Reacao.App.Tests;

/// <summary>Dublê dos diálogos: devolve as respostas programadas e registra o que foi perguntado.</summary>
internal sealed class FakeDialogs : IDialogs, IFileDialogs
{
    public Queue<SaveChoice> Answers { get; } = new();
    public Queue<string?> OpenPaths { get; } = new();
    public Queue<string?> SavePaths { get; } = new();
    public List<string> Asked { get; } = [];
    public List<(string Title, string Message)> Errors { get; } = [];

    public Task<SaveChoice> AskSaveChangesAsync(string projectName)
    {
        Asked.Add(projectName);
        return Task.FromResult(Answers.Count > 0 ? Answers.Dequeue() : SaveChoice.Cancel);
    }

    public Task ShowErrorAsync(string title, string message)
    {
        Errors.Add((title, message));
        return Task.CompletedTask;
    }

    /// <summary>Seções que o dublê devolve, em ordem, ao pedir a escolha no catálogo.</summary>
    public Queue<Reacao.Core.Model.Section?> Sections { get; } = new();

    /// <summary>Se a janela de seção abriu com Deitado marcado, em cada pedido.</summary>
    public List<bool> LyingAsked { get; } = [];

    public Task<Reacao.Core.Model.Section?> PickSectionAsync(string? current, Reacao.Core.Model.CatalogReference? composite = null, bool lying = false)
    {
        LyingAsked.Add(lying);
        return Task.FromResult(Sections.Count > 0 ? Sections.Dequeue() : null);
    }

    public Task<string?> PickOpenAsync() => Task.FromResult(OpenPaths.Count > 0 ? OpenPaths.Dequeue() : null);

    public Task<string?> PickSaveAsync(string suggestedName) => Task.FromResult(SavePaths.Count > 0 ? SavePaths.Dequeue() : null);

    public Task<string?> PickCsvSaveAsync(string suggestedName) => PickSaveAsync(suggestedName);

    /// <summary>Respostas às perguntas de sim ou não, em ordem (sem resposta: não), e as perguntas feitas.</summary>
    public Queue<bool> YesNo { get; } = new();
    public List<string> Questions { get; } = [];

    public Task<bool> AskYesNoAsync(string title, string message, string yes, string no)
    {
        Questions.Add(message);
        return Task.FromResult(YesNo.Count > 0 && YesNo.Dequeue());
    }

    public Task<string?> PickExchangeOpenAsync(string extension) => PickOpenAsync();

    public Task<string?> PickExchangeSaveAsync(string suggestedName, string extension) => PickSaveAsync(suggestedName);
}

public sealed class FileWorkflowTests : IDisposable
{
    private readonly string _dir = Directory.CreateTempSubdirectory("reacao-app-files-").FullName;
    private readonly Shell _shell = new();
    private readonly FakeDialogs _d = new();

    public FileWorkflowTests()
    {
        _shell.Vm.Dialogs = _d;
        _shell.Vm.Files = _d;
    }

    public void Dispose()
    {
        _shell.Dispose();
        Directory.Delete(_dir, recursive: true);
    }

    private string Path(string name) => System.IO.Path.Combine(_dir, name);

    // Teste de usuário novo (22/12): projeto vazio sem caso nenhum obrigava a montar os casos antes de lançar cargas.
    [Fact]
    public async Task New_project_starts_with_self_weight_and_live_load_cases()
    {
        await _shell.Vm.NewProjectAsync();
        var cases = _shell.Vm.Session.Document.LoadCases;
        Assert.Equal(["Peso próprio", "Sobrecarga de uso"], cases.Select(c => c.Name));
        Assert.Equal([Reacao.Core.Model.LoadNature.Permanent, Reacao.Core.Model.LoadNature.Variable], cases.Select(c => c.Nature));
        Assert.True(cases[0].IncludeSelfWeight);
        Assert.False(cases[1].IncludeSelfWeight);
        Assert.False(_shell.Vm.IsDirty);
        Assert.False(_shell.Vm.Session.History.CanUndo);
    }

    [Fact]
    public async Task Example_opens_untitled_with_counts_in_the_project_pane()
    {
        await _shell.Vm.OpenExampleAsync();
        Assert.Equal("Exemplo — galpão 20 × 18 m", _shell.Vm.ProjectName);
        Assert.False(_shell.Vm.IsDirty);
        var elements = _shell.Vm.Dock.Project.Sections.Single(s => s.Header == "ELEMENTOS").Items;
        Assert.Equal("28", elements.Single(i => i.Label == "Nós").Count);
        Assert.Equal("47", elements.Single(i => i.Label == "Barras").Count);
        Assert.Equal("8", elements.Single(i => i.Label == "Apoios").Count);
        Assert.Equal("G — permanente", _shell.Vm.Dock.Project.ActiveCase);
        _shell.Vm.Dock.Project.SelectSegmentCommand.Execute(_shell.Vm.Dock.Project.Segments[2]);
        var loads = Assert.Single(_shell.Vm.Dock.Project.Sections).Items;
        Assert.Equal("4", loads.Single(i => i.Label == "Casos de carga").Count);
        Assert.Equal("4", loads.Single(i => i.Label == "Combinações").Count);
        Assert.Equal(4, loads.Count(i => i.Level == 1)); // um por caso
    }

    [Fact]
    public async Task Save_untitled_asks_for_a_path_then_saves_and_titles_by_file()
    {
        await _shell.Vm.OpenExampleAsync();
        _d.SavePaths.Enqueue(Path("meu-galpao.reacao"));
        Assert.True(_shell.Registry().Run("file.save"));
        await _shell.Vm.LastOperation;
        Assert.True(File.Exists(Path("meu-galpao.reacao")));
        Assert.Equal("meu-galpao", _shell.Vm.ProjectName);
        Assert.Equal("meu-galpao — Reação", _shell.Vm.WindowTitle);
        Assert.Equal(47, ModelFile.Load(Path("meu-galpao.reacao")).Members.Count);
    }

    [Fact]
    public async Task Cancelling_the_save_dialog_saves_nothing()
    {
        Assert.False(await _shell.Vm.SaveProjectAsync(saveAs: false));
        Assert.Empty(Directory.GetFiles(_dir));
    }

    [Fact]
    public async Task Edits_mark_dirty_enable_undo_and_title_shows_the_dot()
    {
        await _shell.Vm.OpenExampleAsync();
        var undo = _shell.Vm.Ribbon.QuickAccess.Single(b => b.Id == "edit.undo");
        Assert.False(undo.RunCommand.CanExecute(null));

        _shell.Vm.Session.History.Execute(ModelEdits.MoveNodes([2, 3], 0, 0, 0.5));
        Assert.True(_shell.Vm.IsDirty);
        Assert.EndsWith(" • — Reação", _shell.Vm.WindowTitle);
        Assert.True(undo.RunCommand.CanExecute(null));
        Assert.Contains("Desfazer: mover 2 nó(s)", undo.Tooltip);

        undo.RunCommand.Execute(null);
        Assert.False(_shell.Vm.IsDirty);
        var redo = _shell.Vm.Ribbon.QuickAccess.Single(b => b.Id == "edit.redo");
        Assert.True(redo.RunCommand.CanExecute(null));
        Assert.Contains("Refazer: mover 2 nó(s)", redo.Tooltip);
    }

    [Fact]
    public async Task Dirty_project_asks_before_new_and_respects_cancel_discard_and_save()
    {
        await _shell.Vm.OpenExampleAsync();
        _shell.Vm.Session.History.Execute(ModelEdits.MoveNodes([1], 1, 0, 0));

        _d.Answers.Enqueue(SaveChoice.Cancel);
        await _shell.Vm.NewProjectAsync();
        Assert.Equal(28, _shell.Vm.Session.Document.Nodes.Count);   // cancelou: nada mudou
        Assert.Equal(["Exemplo — galpão 20 × 18 m"], _d.Asked);

        _d.Answers.Enqueue(SaveChoice.Save);
        _d.SavePaths.Enqueue(null);                                  // cancelou o "Salvar como"
        await _shell.Vm.NewProjectAsync();
        Assert.Equal(28, _shell.Vm.Session.Document.Nodes.Count);

        _d.Answers.Enqueue(SaveChoice.Save);
        _d.SavePaths.Enqueue(Path("salvo.reacao"));
        await _shell.Vm.NewProjectAsync();
        Assert.True(File.Exists(Path("salvo.reacao")));
        Assert.Empty(_shell.Vm.Session.Document.Nodes);
        Assert.Equal("Sem título", _shell.Vm.ProjectName);

        _shell.Vm.Session.History.Execute(ModelEdits.AddNode(0, 0, 0));
        _d.Answers.Enqueue(SaveChoice.Discard);
        await _shell.Vm.OpenExampleAsync();
        Assert.Equal(28, _shell.Vm.Session.Document.Nodes.Count);
    }

    [Fact]
    public async Task Clean_project_does_not_ask()
    {
        await _shell.Vm.OpenExampleAsync();
        await _shell.Vm.NewProjectAsync();
        Assert.Empty(_d.Asked);
    }

    [Fact]
    public async Task Open_from_dialog_and_bad_file_shows_error_keeping_the_project()
    {
        ModelFile.Save(ModelFile.FromJson(Examples.Read("galpao-20x18.reacao")), Path("g.reacao"));
        _d.OpenPaths.Enqueue(Path("g.reacao"));
        await _shell.Vm.OpenProjectAsync();
        Assert.Equal("g", _shell.Vm.ProjectName);

        File.WriteAllText(Path("ruim.reacao"), "isto não é json");
        await _shell.Vm.OpenProjectAsync(Path("ruim.reacao"));
        var (title, message) = Assert.Single(_d.Errors);
        Assert.Equal("Não foi possível abrir o arquivo", title);
        Assert.Contains("não é um modelo do Reação", message);
        Assert.Equal("g", _shell.Vm.ProjectName);
        Assert.Equal(47, _shell.Vm.Session.Document.Members.Count);
    }

    [Fact]
    public async Task Save_failure_is_reported()
    {
        await _shell.Vm.OpenExampleAsync();
        _d.SavePaths.Enqueue(Path(System.IO.Path.Combine("nao-existe", "x.reacao")));
        Assert.False(await _shell.Vm.SaveProjectAsync(saveAs: true));
        Assert.Equal("Não foi possível salvar o arquivo", Assert.Single(_d.Errors).Title);
    }

    [Fact]
    public void Example_file_matches_what_the_core_writes()
    {
        // O exemplo embutido precisa estar no formato atual: lido e regravado pelo núcleo, sai igual.
        var json = Examples.Read("galpao-20x18.reacao");
        Assert.Equal(json.ReplaceLineEndings(), ModelFile.ToJson(ModelFile.FromJson(json)).ReplaceLineEndings());
    }
}

internal static class ShellExtensions
{
    public static Commands.CommandRegistry Registry(this Shell s) => s.Vm.Registry;
}
