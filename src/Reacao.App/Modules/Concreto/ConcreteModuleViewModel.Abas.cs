using Reacao.Codes.Concrete;
using Reacao.Codes.Concrete.Detailing;
using Reacao.Editor.Editing;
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
        if (RunInBackground is null || value is null)
            Recalculate(useEdited: true);
        else
            Prepare(value);
    }

    /// <summary>
    /// Roda a conta fora da tela e volta a ela ao terminar (a janela liga isto). Sem ele, a peça escolhida é detalhada na hora,
    /// como nos testes.
    /// </summary>
    public Action<Action, Action>? RunInBackground { get; set; }

    private int _prepareTicket;

    /// <summary>Aviso enquanto a peça escolhida é detalhada fora da tela.</summary>
    [ObservableProperty] private string _workingText = "";

    // O primeiro detalhe de uma peça pode levar dezenas de segundos (pilares de apoio com todas as combinações): detalha fora
    // da tela, com aviso, e mostra pelo caminho de sempre, que então acha a conta pronta. Um clique novo vence o anterior.
    private void Prepare(ConcreteMemberItem item)
    {
        var set = _results();
        if (!set.HasResults)
        {
            Recalculate(useEdited: true);
            return;
        }

        var (model, ticket) = (Model(), ++_prepareTicket);
        var forces = Forces(model, set);
        var saved = ReinforcementEdits.Of(_document, item.Id);
        Recalculate(useEdited: true, onlyClear: true);
        WorkingText = _l["concreteModule.working"];
        RunInBackground!(() =>
        {
            try
            {
                if (item.IsColumn)
                    ConcreteMemberDesigner.DetailColumn(model, item.Id, forces, Adopted(saved?.Longitudinal),
                        saved?.Stirrups is { } st ? new AdoptedStirrups(st.Diameter, st.Spacing, st.Legs) : null);
                else
                    ConcreteMemberDesigner.DetailBeam(model, item.Id, forces, Adopted(saved?.Bottom), Adopted(saved?.Top),
                        saved?.Stirrups is { } st ? new AdoptedStirrups(st.Diameter, st.Spacing, st.Legs) : null);
            }
            catch (Exception)
            {
                // O caminho de sempre detalha de novo e mostra o erro.
            }
        }, () =>
        {
            if (ticket != _prepareTicket)
                return;
            WorkingText = "";
            if (ReferenceEquals(SelectedMember, item))
                Recalculate(useEdited: true);
        });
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
