using CommunityToolkit.Mvvm.ComponentModel;
using CommunityToolkit.Mvvm.Input;
using Dock.Model.Mvvm.Controls;
using Reacao.App.Localization;
using Reacao.Editor.Editing;

namespace Reacao.App.ViewModels.Panes;

/// <summary>Uma opção de como a barra trabalha, com o desenho, quando usar e o que muda na análise.</summary>
public sealed record BehaviorCard(MemberKind Kind, string Title, string When, string Analysis, string Icon);

/// <summary>
/// Explicação de "como a barra trabalha" (tela de 07/12, item 4): pórtico, treliça, tirante e escora lado a lado, com o
/// botão que aplica a opção às barras selecionadas.
/// </summary>
public sealed partial class BehaviorHelpViewModel : Document
{
    private readonly Func<IReadOnlyCollection<int>> _selected;
    private readonly Func<EditCommand, bool> _execute;

    public BehaviorHelpViewModel(Localizer l, Func<IReadOnlyCollection<int>> selected, Func<EditCommand, bool> execute)
    {
        L = l;
        _selected = selected;
        _execute = execute;
        Id = "BehaviorHelp";
        Title = l["behaviorHelp.title"];
        CanClose = true;
        CanFloat = true;
        Cards = Enum.GetValues<MemberKind>()
            .Select(k => new BehaviorCard(k, l["memberKind." + k], l["behaviorHelp." + k + ".when"], l["behaviorHelp." + k + ".analysis"],
                "kind." + k.ToString().ToLowerInvariant()))
            .ToList();
    }

    public Localizer L { get; }

    public IReadOnlyList<BehaviorCard> Cards { get; }

    /// <summary>Quantas barras estão selecionadas (o botão de cada opção vale para elas).</summary>
    public string SelectionText => L.Format("behaviorHelp.selection", _selected().Count);

    public bool HasSelection => _selected().Count > 0;

    [ObservableProperty]
    private string _message = "";

    public void Refresh()
    {
        OnPropertyChanged(nameof(SelectionText));
        OnPropertyChanged(nameof(HasSelection));
    }

    [RelayCommand]
    private void Apply(BehaviorCard card)
    {
        var ids = _selected();
        if (ids.Count > 0 && _execute(MemberKinds.Set(ids, card.Kind)))
            Message = L.Format("behaviorHelp.applied", card.Title, ids.Count);
    }
}
