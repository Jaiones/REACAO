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

// Critérios do projeto e unidades. Parte da MainWindowViewModel.cs: cada área num arquivo, para frentes em paralelo não mexerem no mesmo trecho.
public sealed partial class MainWindowViewModel
{
    /// <summary>Critérios do projeto (criados na primeira vez que são pedidos).</summary>
    public CriteriaViewModel? Criteria { get; private set; }

    public void OpenCriteria(CriteriaSection section)
    {
        Criteria ??= NewCriteria();
        Criteria.UserProfiles ??= new UserProfilesViewModel(_l, UserProfileRegistry, ProfileStore.Save) { FilePath = ProfileStore.Path };
        Criteria.Library ??= new SectionPickerViewModel(_l.Culture, library: UserProfileRegistry.Library) { IsBrowser = true, Planned = _l["picker.section.planned"] };
        Criteria.UserProfiles.Refresh();
        Criteria.Refresh(Session.Document);
        Criteria.Show(section);
        if (section == CriteriaSection.Library)
            Criteria.LibraryPage = 0;
        Dock.AddDocument(Criteria);
    }

    private CriteriaViewModel NewCriteria() => new(_l, edit =>
    {
        try
        {
            return Session.History.Execute(edit);
        }
        catch (ArgumentException e) // edição recusada (ex.: pórtico plano com nó fora de Y = 0): o motivo vai para a mensagem
        {
            Message = e.Message;
            return false;
        }
    })
    {
        GetUnits = () => Units,
        SetUnits = u => Units = u,
        OpenEngines = OpenEngines,
        OpenConcreteSettings = OpenConcreteSettings,
    };

    /// <summary>
    /// Unidades de exibição (preferência do usuário, item 9): convertem resultados, sondas, extremos, rótulos de carga e
    /// a barra de status. O núcleo e o arquivo continuam em kN e m.
    /// </summary>
    public Reacao.Editor.Scene.DisplayUnits Units
    {
        get => _settings.Units;
        set
        {
            if (value == _settings.Units)
                return;
            Update(_settings with { Units = value });
            ApplyUnits();
            Criteria?.Refresh(Session.Document);
            if (ResultTables is not null && HasResults)
                RefreshResultTables();
            OnPropertyChanged();
        }
    }

    private void ApplyUnits()
    {
        Display.Units = Units;
        ResultsView.Units = Units;
        StatusBar.Units = Units.Summary;
        Interaction.DynamicInput?.Refresh();
        Tools.Options.Units = Units;
        Dock.Properties.Units = () => Units;
        Dock.Properties.Show(Interaction.Selection, Session.Document);
        foreach (var v in _views)
            v.Invalidate();
    }

    /// <summary>Confere os critérios; erros, desvios e observações da norma vão para o painel Mensagens.</summary>
    public void CheckCriteria()
    {
        var vm = Criteria ?? NewCriteria();
        vm.Refresh(Session.Document);
        var issues = vm.Check();
        Dock.Messages!.Show(issues.Select(i => new Reacao.Editor.Results.ResultMessage(
            i.Kind switch
            {
                Reacao.Codes.CriteriaIssueKind.Error => Reacao.Editor.Results.MessageSeverity.Error,
                Reacao.Codes.CriteriaIssueKind.Deviation => Reacao.Editor.Results.MessageSeverity.Warning,
                _ => Reacao.Editor.Results.MessageSeverity.Note,
            },
            i.Id, i.Reference is { } r ? $"{i.Message} ({r})" : i.Message, [])).ToList());
        var errors = issues.Count(i => i.Kind == Reacao.Codes.CriteriaIssueKind.Error);
        Message = errors == 0 ? _l.Format("criteria.check.ok", issues.Count) : _l.Format("criteria.check.errors", errors);
    }
}
