using System.Globalization;
using Reacao.OpenSees;
using Reacao.Editor.Results;
using Reacao.Editor.Document;
using Reacao.Core.Model;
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
using Reacao.Core.IO;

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
        Session.New(start: StartingCases);
        Ribbon.IsLocked = false;
    }

    /// <summary>
    /// Como no CYPE 3D, o projeto novo já vem com peso próprio (permanente, com o peso das barras) e sobrecarga de uso
    /// (variável): dá para lançar cargas e gerar combinações sem montar os casos antes.
    /// </summary>
    private ModelDocument StartingCases(ModelDocument d)
    {
        d = PropertyEdits.AddLoadCase(_l["newProject.case.dead"], LoadNature.Permanent).Apply(d);
        d = PropertyEdits.AddLoadCase(_l["newProject.case.live"], LoadNature.Variable).Apply(d);
        return d with { LoadCases = d.LoadCases.SetItem(0, d.LoadCases[0] with { IncludeSelfWeight = true }) };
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
            Message = ""; // a mensagem do projeto anterior ("Cálculo concluído…") não fica ao lado do que acabou de abrir
            ExampleName = null;
            Ribbon.IsLocked = false;
            RefreshTexts();
            RememberRecent(path);
            if (CatalogLinkMessage() is { Length: > 0 } links)
                Message = links;
            if (Session.RecheckPunching)
                Message = _l["open.recheckPunching"];
            if (SafetyRedoMessage() is { Length: > 0 } redo)
            {
                Message = (Message + " " + redo).Trim();
                Dock.Messages?.Show(SafetyRedoRows());
                // "Já refiz" passa o projeto ao nível atual (vale ao salvar); senão o aviso volta na próxima abertura.
                if (await Dialogs.AskYesNoAsync(_l["open.safetyRedo.title"], redo, _l["open.safetyRedo.done"], _l["open.safetyRedo.later"]))
                {
                    Session.MarkSafetyFixesDone();
                    Dock.Messages?.Show([]);
                }
            }
            // Vento gravado por um gerador mais antigo, ou com a geometria mudada fora do programa: avisa já na abertura.
            if (Reacao.Editor.Editing.WindEdits.StaleCases(Session.Document) is { Count: > 0 } stale)
                Message = (Message + " " + _l.Format("wind.staleOnOpen", string.Join(", ", stale.Take(6)) + (stale.Count > 6 ? "…" : ""))).Trim();
        }
        catch (Exception e) when (e is InvalidDataException or IOException or UnauthorizedAccessException or InvalidOperationException or ArgumentException)
        {
            ForgetRecent(path);
            // Arquivo danificado com cópia automática do mesmo projeto: aponta para ela em vez de deixar o usuário sem saída.
            var copy = Path.Combine(AutoSaveFolder, Path.GetFileNameWithoutExtension(path) + ModelFile.Extension);
            var text = e is InvalidDataException && File.Exists(copy) ? e.Message + "\n\n" + _l.Format("environment.damagedCopy", copy) : e.Message;
            await Dialogs.ShowErrorAsync(_l["dialog.openError.title"], text);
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
            if (Session.LastBackup is { } backup)
                Message = _l.Format("file.olderBackup", Path.GetFileName(backup));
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

    public void Undo() => WithSelection(Session.History.Undo);

    public void Redo() => WithSelection(Session.History.Redo);

    // Seleção de cada estado do documento, pela versão: desfazer e refazer voltam também o que estava selecionado.
    private readonly Dictionary<long, SelectionSet> _selectionAt = [];
    private object? _selectionHistory;
    private bool _restoringSelection;

    private void RememberSelection()
    {
        if (_restoringSelection || Interaction is null)
            return;
        if (!ReferenceEquals(_selectionHistory, Session.History))
        {
            _selectionAt.Clear();
            _selectionHistory = Session.History;
        }

        _selectionAt[Session.History.Version] = Interaction.Selection;
        if (_selectionAt.Count > 2 * Reacao.Editor.Editing.DocumentHistory.MaxSteps)
            foreach (var old in _selectionAt.Keys.Order().Take(_selectionAt.Count - Reacao.Editor.Editing.DocumentHistory.MaxSteps).ToList())
                _selectionAt.Remove(old);
    }

    private void WithSelection(Func<bool> step)
    {
        _restoringSelection = true;
        try
        {
            if (!step() || !ReferenceEquals(_selectionHistory, Session.History) || !_selectionAt.TryGetValue(Session.History.Version, out var kept))
                return;
            Interaction.Selection = kept.Prune(Session.Document);
        }
        finally
        {
            _restoringSelection = false;
        }
    }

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
