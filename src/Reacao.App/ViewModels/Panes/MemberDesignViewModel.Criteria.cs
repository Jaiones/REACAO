using CommunityToolkit.Mvvm.ComponentModel;
using CommunityToolkit.Mvvm.Input;
using Reacao.Editor.Editing;

namespace Reacao.App.ViewModels.Panes;

// Critério de projeto na janela Tipo de barra (roadmap 4.2c; formato 14, ADR 0058): de que critério a barra herda,
// o que é só dela, voltar ao critério, gravar no critério e duplicar.
public sealed partial class MemberDesignViewModel
{
    private bool _refreshingCriterion;

    /// <summary>"Sem critério" (valor vazio) e os critérios do material das barras escolhidas.</summary>
    [ObservableProperty]
    private IReadOnlyList<Choice<string>> _criterionChoices = [];

    [ObservableProperty]
    private Choice<string>? _criterion;

    /// <summary>O que vem do critério e o que é só desta barra, em texto.</summary>
    [ObservableProperty]
    private string _criterionText = "";

    [ObservableProperty]
    [NotifyCanExecuteChangedFor(nameof(ResetToCriterionCommand), nameof(SaveToCriterionCommand), nameof(DuplicateCriterionCommand))]
    private bool _isLinked;

    [ObservableProperty]
    [NotifyCanExecuteChangedFor(nameof(ResetToCriterionCommand))]
    private bool _hasOwn;

    public bool HasCriteria => CriterionChoices.Count > 1;

    partial void OnCriterionChoicesChanged(IReadOnlyList<Choice<string>> value) => OnPropertyChanged(nameof(HasCriteria));

    private void RefreshCriterion()
    {
        _refreshingCriterion = true;
        try
        {
            var kinds = _members.Select(m => m.Material.Kind).Distinct().ToList();
            var choices = new List<Choice<string>> { new(L["criterion.none"], "") };
            if (kinds.Count == 1)
                choices.AddRange(_document.DesignCriteria.Where(c => c.Material == kinds[0]).Select(c => new Choice<string>(c.Name, c.Name)));
            CriterionChoices = choices;

            var links = _members.Select(m => m.Criterion?.Name ?? "").Distinct(StringComparer.OrdinalIgnoreCase).ToList();
            Criterion = links.Count == 1 ? choices.FirstOrDefault(c => string.Equals(c.Value, links[0], StringComparison.OrdinalIgnoreCase)) : null;
            IsLinked = _members.Count > 0 && _members.All(m => m.Criterion is not null);
            var own = _members.SelectMany(m => m.Criterion?.Own ?? []).Distinct().ToList();
            HasOwn = own.Count > 0;
            CriterionText = !IsLinked ? (links.Count > 1 ? L["criterion.mixed"] : L["criterion.unlinked"])
                : own.Count == 0 ? L["criterion.allInherited"]
                : L.Format("criterion.own", string.Join(", ", own.Select(f => L["criterion.field." + f])));
        }
        finally
        {
            _refreshingCriterion = false;
        }
    }

    partial void OnCriterionChanged(Choice<string>? value)
    {
        if (_refreshingCriterion || value is null || _members.Count == 0)
            return;
        Run(CriterionEdits.Link(_members.Select(m => m.Id).ToList(), value.Value.Length == 0 ? null : value.Value));
    }

    private void Run(EditCommand edit)
    {
        try
        {
            Error = "";
            _execute(edit);
        }
        catch (InvalidOperationException e)
        {
            Error = e.Message;
        }
    }

    /// <summary>Tira os ajustes "só nesta barra": a barra volta a herdar tudo do critério.</summary>
    [RelayCommand(CanExecute = nameof(HasOwn))]
    private void ResetToCriterion() => Run(CriterionEdits.ResetOwn(_members.Select(m => m.Id).ToList()));

    private bool OneLinked() => IsLinked && _members.Count == 1;

    /// <summary>Grava no critério o que vale para esta barra: as outras barras do critério passam a herdar.</summary>
    [RelayCommand(CanExecute = nameof(OneLinked))]
    private void SaveToCriterion() => Run(CriterionEdits.SaveToCriterion(_members[0].Id));

    private bool LinkedToOne() => IsLinked && _members.Select(m => m.Criterion!.Name.ToUpperInvariant()).Distinct().Count() == 1;

    /// <summary>Cópia do critério ("Aço, viga (2)") com as barras escolhidas ligadas a ela, para um caso particular.</summary>
    [RelayCommand(CanExecute = nameof(LinkedToOne))]
    private void DuplicateCriterion()
    {
        var name = _members[0].Criterion!.Name;
        var copy = CriterionEdits.CopyName(_document, name);
        Run(CriterionEdits.DuplicateFor(_members.Select(m => m.Id).ToList(), name, copy));
    }
}
