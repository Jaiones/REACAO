using System.Collections.ObjectModel;
using CommunityToolkit.Mvvm.ComponentModel;
using CommunityToolkit.Mvvm.Input;
using Reacao.Core.Model;
using Reacao.Editor.Editing;

namespace Reacao.App.ViewModels.Panes;

/// <summary>Critério de projeto na lista da Configuração (4.2c): nome, tipo, quantas barras usam, duplicar e excluir.</summary>
public sealed partial class DesignCriterionRow(CriteriaViewModel owner, string name, string role, string users, bool canRemove) : ObservableObject
{
    public string Name { get; } = name;

    public string Role { get; } = role;

    public string Users { get; } = users;

    public bool CanRemove { get; } = canRemove;

    [RelayCommand]
    private void Duplicate() => owner.RunCriterion(CriterionEdits.Duplicate(Name, CriterionEdits.CopyName(owner.Document, Name)));

    [RelayCommand(CanExecute = nameof(CanRemove))]
    private void Remove() => owner.RunCriterion(CriterionEdits.Remove(Name));
}

// Critérios de projeto por material e tipo de barra (formato 14, ADR 0058) na página do aço.
public sealed partial class CriteriaViewModel
{
    internal Reacao.Editor.Document.ModelDocument Document => _document;

    public ObservableCollection<DesignCriterionRow> SteelCriteria { get; } = [];

    [ObservableProperty]
    private string _criterionError = "";

    internal void RunCriterion(EditCommand edit)
    {
        try
        {
            CriterionError = "";
            Run(edit);
        }
        catch (InvalidOperationException e)
        {
            CriterionError = e.Message;
        }
    }

    /// <summary>Barras de aço ainda sem critério (modelo novo ou barras lançadas depois).</summary>
    [ObservableProperty]
    [NotifyCanExecuteChangedFor(nameof(LinkSteelByRoleCommand))]
    [NotifyPropertyChangedFor(nameof(LinkByRoleLabel))]
    private int _unlinkedSteel;

    public string LinkByRoleLabel => L.Format("criteria.design.byRole", UnlinkedSteel);

    private bool HasUnlinkedSteel() => UnlinkedSteel > 0;

    [RelayCommand(CanExecute = nameof(HasUnlinkedSteel))]
    private void LinkSteelByRole() => LinkByRole(Steel);

    /// <summary>Critérios do concreto moldado no local e do pré-moldado (página Concreto).</summary>
    public ObservableCollection<DesignCriterionRow> ConcreteCriteria { get; } = [];

    [ObservableProperty]
    [NotifyCanExecuteChangedFor(nameof(LinkConcreteByRoleCommand))]
    [NotifyPropertyChangedFor(nameof(LinkConcreteByRoleLabel))]
    private int _unlinkedConcrete;

    public string LinkConcreteByRoleLabel => L.Format("criteria.design.byRole.concrete", UnlinkedConcrete);

    private bool HasUnlinkedConcrete() => UnlinkedConcrete > 0;

    [RelayCommand(CanExecute = nameof(HasUnlinkedConcrete))]
    private void LinkConcreteByRole() => LinkByRole(Concrete);

    /// <summary>Critérios da madeira (página Madeira).</summary>
    public ObservableCollection<DesignCriterionRow> TimberCriteria { get; } = [];

    [ObservableProperty]
    [NotifyCanExecuteChangedFor(nameof(LinkTimberByRoleCommand))]
    [NotifyPropertyChangedFor(nameof(LinkTimberByRoleLabel))]
    private int _unlinkedTimber;

    public string LinkTimberByRoleLabel => L.Format("criteria.design.byRole.timber", UnlinkedTimber);

    private bool HasUnlinkedTimber() => UnlinkedTimber > 0;

    [RelayCommand(CanExecute = nameof(HasUnlinkedTimber))]
    private void LinkTimberByRole() => LinkByRole(Timber);

    private static readonly MaterialKind[] Steel = [MaterialKind.Steel];
    private static readonly MaterialKind[] Concrete = [MaterialKind.CastInPlaceConcrete, MaterialKind.PrecastConcrete];
    private static readonly MaterialKind[] Timber = [MaterialKind.Timber];

    private void LinkByRole(MaterialKind[] kinds) => RunCriterion(CriterionEdits.LinkByRole(
        _document.Members.Values.Where(m => m.Criterion is null && kinds.Contains(m.Material.Kind)).Select(m => m.Id).ToList(), kinds));

    private int Unlinked(MaterialKind[] kinds) => _document.Members.Values.Count(m => m.Criterion is null && kinds.Contains(m.Material.Kind));

    private void Fill(ObservableCollection<DesignCriterionRow> rows, MaterialKind[] kinds)
    {
        rows.Clear();
        foreach (var c in _document.DesignCriteria.Where(c => kinds.Contains(c.Material)))
        {
            var users = CriterionEdits.Users(_document, c.Name);
            rows.Add(new DesignCriterionRow(this, c.Name, L["role." + c.Design.Role], L.Format("criteria.design.users", users), users == 0));
        }
    }

    private void BuildDesignCriteria()
    {
        Fill(SteelCriteria, Steel);
        Fill(ConcreteCriteria, Concrete);
        Fill(TimberCriteria, Timber);
        UnlinkedSteel = Unlinked(Steel);
        UnlinkedConcrete = Unlinked(Concrete);
        UnlinkedTimber = Unlinked(Timber);
        BuildTimberSettings();
    }
}
