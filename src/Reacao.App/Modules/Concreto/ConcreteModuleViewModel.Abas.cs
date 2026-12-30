using CommunityToolkit.Mvvm.ComponentModel;
using CommunityToolkit.Mvvm.Input;

namespace Reacao.App.Modules.Concreto;

// Abas por tipo de peça (pedido do João em 28/12). Pilares e Vigas usam a mesma tela do elemento, cada uma com a sua lista.
public sealed partial class ConcreteModuleViewModel
{
    public const int ColumnsTab = 0, BeamsTab = 1, SlabsTab = 2;

    /// <summary>Dentro de Pilares: por lance ou a prumada.</summary>
    public const int LiftView = 0, StackView = 1;

    private IReadOnlyList<ConcreteMemberItem> _allMembers = [];
    private bool _listsColumns = true;

    // Última peça escolhida em cada aba, para voltar a ela.
    private int _lastColumn, _lastBeam;

    [ObservableProperty] private int _columnTabIndex;
    [ObservableProperty] private string _membersTitle = "";

    /// <summary>Abre a janela das fundações.</summary>
    public Action? OpenFoundations { get; set; }

    [RelayCommand]
    private void ShowFoundations() => OpenFoundations?.Invoke();

    /// <summary>Abre na aba do tipo da barra, com ela escolhida; sem barra de concreto, na última vista ou na primeira do modelo.</summary>
    public void Show(int memberId)
    {
        if ((_allMembers.FirstOrDefault(i => i.Id == memberId) ?? SelectedMember ?? _allMembers.FirstOrDefault()) is not { } item)
            return;
        Remember(item);
        ColumnTabIndex = LiftView;
        TabIndex = item.IsColumn ? ColumnsTab : BeamsTab;
        SelectedMember = Members.FirstOrDefault(i => i.Id == item.Id);
    }

    partial void OnTabIndexChanged(int value)
    {
        if (value is ColumnsTab or BeamsTab && _listsColumns != (value == ColumnsTab))
        {
            _listsColumns = value == ColumnsTab;
            FillMembers();
        }

        if (_slabPending)
            RecalculateSlab();
        ShowStack();
    }

    partial void OnColumnTabIndexChanged(int value) => ShowStack();

    partial void OnSelectedMemberChanged(ConcreteMemberItem? value)
    {
        if (value is not null)
            Remember(value);
        Recalculate(useEdited: true);
    }

    private void Remember(ConcreteMemberItem item)
    {
        if (item.IsColumn)
            _lastColumn = item.Id;
        else
            _lastBeam = item.Id;
    }

    private void FillMembers()
    {
        var last = _listsColumns ? _lastColumn : _lastBeam;
        MembersTitle = _l[_listsColumns ? "concreteTabs.columns.list" : "concreteTabs.beams.list"];
        SelectedMember = null;
        Members.Clear();
        foreach (var item in _allMembers.Where(i => i.IsColumn == _listsColumns))
            Members.Add(item);
        SelectedMember = Members.FirstOrDefault(i => i.Id == last) ?? Members.FirstOrDefault();
        if (SelectedMember is null)
            Recalculate(useEdited: true); // lista vazia: diz que não há peça
    }
}
