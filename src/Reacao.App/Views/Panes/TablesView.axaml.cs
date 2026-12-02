using Avalonia.Controls;
using Reacao.App.ViewModels.Panes;

namespace Reacao.App.Views.Panes;

/// <summary>Tabelas do modelo. A seleção nas tabelas de nós e barras vira a seleção das vistas.</summary>
public partial class TablesView : UserControl
{
    public TablesView()
    {
        InitializeComponent();
        foreach (var grid in new[] { LoadGrid, CaseGrid, CombinationGrid })
            grid.SelectionChanged += (_, _) =>
            {
                if (DataContext is TablesViewModel vm)
                    vm.SelectedRows = grid.SelectedItems.Cast<object>().ToList();
            };
        NodeGrid.SelectionChanged += (_, _) => SyncSelection();
        MemberGrid.SelectionChanged += (_, _) => SyncSelection();
    }

    private void SyncSelection()
    {
        if (DataContext is not TablesViewModel vm || vm.SelectRows is null)
            return;
        vm.SelectRows(NodeGrid.SelectedItems.OfType<NodeRow>().Select(r => r.Id).ToList(),
            MemberGrid.SelectedItems.OfType<MemberRow>().Select(r => r.Id).ToList());
    }
}
