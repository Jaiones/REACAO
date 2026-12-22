using System.Globalization;
using Reacao.OpenSees;
using Reacao.Editor.Results;
using Reacao.Editor.Catalog;
using CommunityToolkit.Mvvm.ComponentModel;
using CommunityToolkit.Mvvm.Input;
using Dock.Model.Controls;
using Reacao.App.Commands;
using Reacao.App.Docking;
using Reacao.App.Localization;
using Reacao.App.Services;
using Reacao.App.Settings;
using Reacao.App.Themes;
using Reacao.App.ViewModels.Panes;
using Reacao.Editor.Assistant;
using Reacao.Editor.Editing;
using Reacao.Editor.Session;

namespace Reacao.App.ViewModels;

// Arquivo, desfazer e refazer. Parte da MainWindowViewModel.cs: cada área num arquivo, para frentes em paralelo não mexerem no mesmo trecho.
public sealed partial class MainWindowViewModel
{
    // Arquivo

    public void NewProject() => Track(NewProjectAsync());

    public void OpenProject() => Track(OpenProjectAsync());

    public void OpenExample() => Track(OpenExampleAsync(FullExample));

    public void SaveProject() => Track(SaveProjectAsync(saveAs: false));

    public void SaveProjectAs() => Track(SaveProjectAsync(saveAs: true));

    public async Task NewProjectAsync()
    {
        if (!await ConfirmDiscardAsync())
            return;
        ExampleName = null;
        _refitViews = true;
        Session.New();
        Ribbon.IsLocked = false;
    }

    /// <summary>Abre um arquivo; sem caminho, pergunta qual.</summary>
    public async Task OpenProjectAsync(string? path = null)
    {
        if (!await ConfirmDiscardAsync())
            return;
        path ??= await Files.PickOpenAsync();
        if (path is null)
            return;
        try
        {
            _refitViews = true;
            Session.Open(path);
            ExampleName = null;
            Ribbon.IsLocked = false;
            RefreshTexts();
            RememberRecent(path);
            if (CatalogLinkMessage() is { Length: > 0 } links)
                Message = links;
        }
        catch (Exception e) when (e is InvalidDataException or IOException or UnauthorizedAccessException or InvalidOperationException or ArgumentException)
        {
            ForgetRecent(path);
            await Dialogs.ShowErrorAsync(_l["dialog.openError.title"], e.Message);
        }
    }

    /// <summary>O que a abertura ligou ao catálogo e o que ficou sem par; vazio quando todas as seções já apontavam para ele.</summary>
    private string CatalogLinkMessage()
    {
        var r = Session.LastCatalogLinks;
        return string.Join(" ", new[]
        {
            r.Linked.Count > 0 ? _l.Format("catalogLink.linked", string.Join(", ", r.Linked.Take(20))) : "",
            r.Unmatched.Count > 0 ? _l.Format("catalogLink.unmatched", string.Join(", ", r.Unmatched.Take(20))) : "",
        }.Where(t => t.Length > 0));
    }

    /// <summary>Exemplo do comando Abrir exemplo: o galpão com mezanino, com as funções do programa em uso.</summary>
    public const string FullExample = "galpao-mezanino.reacao";

    /// <summary>
    /// Abre um exemplo embutido, como projeto ainda não salvo. Sem nome, o galpão simples (só aço), que os testes usam
    /// como modelo de referência.
    /// </summary>
    public async Task OpenExampleAsync(string file = "galpao-20x18.reacao")
    {
        if (!await ConfirmDiscardAsync())
            return;
        ExampleName = _l["example.galpao"];
        _refitViews = true;
        Session.OpenJson(Examples.Read(file));
        Ribbon.IsLocked = false;
        if (CatalogLinkMessage() is { Length: > 0 } links)
            Message = links;
    }

    /// <summary>Salva; devolve falso se o usuário cancelou ou se a gravação falhou.</summary>
    public async Task<bool> SaveProjectAsync(bool saveAs)
    {
        string? path = null;
        if (saveAs || Session.FilePath is null)
        {
            path = await Files.PickSaveAsync(Session.FileName ?? ExampleName ?? _l["title.untitled"]);
            if (path is null)
                return false;
        }

        try
        {
            var copy = AutoSavePath; // a cópia do nome antigo (projeto sem nome ou recuperado) não serve mais depois de salvar
            Session.Save(path);
            DropAutoSave(copy);
            ExampleName = null;
            DropAutoSave();
            RefreshTexts();
            RememberRecent(Session.FilePath!);
            return true;
        }
        catch (Exception e) when (e is IOException or UnauthorizedAccessException or InvalidOperationException)
        {
            await Dialogs.ShowErrorAsync(_l["dialog.saveError.title"], e.Message);
            return false;
        }
    }

    /// <summary>
    /// Antes de trocar ou fechar o projeto: se há alterações, pergunta se salva. Devolve falso se o usuário cancelou.
    /// </summary>
    public async Task<bool> ConfirmDiscardAsync()
    {
        if (!Session.IsDirty)
            return true;
        return await Dialogs.AskSaveChangesAsync(ProjectName) switch
        {
            SaveChoice.Save => await SaveProjectAsync(saveAs: false),
            SaveChoice.Discard => true,
            _ => false,
        };
    }

    // Desfazer e refazer

    public void Undo() => Session.History.Undo();

    public void Redo() => Session.History.Redo();

    public bool CanUndo => Session.History.CanUndo;

    public bool CanRedo => Session.History.CanRedo;

    public string? UndoDetail => Session.History.UndoCommand is { } c ? _l.Format("undo.detail", Describe(c)) : null;

    public string? RedoDetail => Session.History.RedoCommand is { } c ? _l.Format("redo.detail", Describe(c)) : null;

    /// <summary>Nome traduzido de uma edição, com os argumentos.</summary>
    public string Describe(EditCommand command)
    {
        var name = _l.Format(command.NameKey, command.Args);
        return command.Actor.IsAssistant ? _l.Format("undo.byAssistant", name, command.Actor.Client) : name;
    }
}
