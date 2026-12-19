using Avalonia.Controls;
using Avalonia.Input;
using Avalonia.Input.Platform;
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
        foreach (var grid in new[] { NodeGrid, MemberGrid, LoadGrid })
            grid.KeyDown += Paste;
    }

    /// <summary>Ctrl+V fora da edição da célula cola o bloco do Excel a partir da célula atual.</summary>
    private async void Paste(object? sender, KeyEventArgs e)
    {
        if (sender is not DataGrid grid || e.Key != Key.V || (e.KeyModifiers & KeyModifiers.Control) == 0 ||
            DataContext is not TablesViewModel vm || TopLevel.GetTopLevel(this)?.Clipboard is not { } clipboard)
            return;
        e.Handled = true;
        var column = (grid.CurrentColumn as DataGridBoundColumn)?.Binding is Avalonia.Data.Binding b ? b.Path : "";
        var row = grid.SelectedIndex;
        if (grid == LoadGrid && grid.SelectedItem is LoadRow l)
            row = vm.Loads.Where(x => x.IsEditable).ToList().IndexOf(l);
        if (await clipboard.TryGetTextAsync() is { } text)
            vm.Paste(row, column, text);
    }

    private void SyncSelection()
    {
        if (DataContext is not TablesViewModel vm)
            return;
        vm.SelectedRows = NodeGrid.SelectedItems.Cast<object>().Concat(MemberGrid.SelectedItems.Cast<object>()).ToList();
        if (vm.SelectRows is null)
            return;
        vm.SelectRows(NodeGrid.SelectedItems.OfType<NodeRow>().Select(r => r.Id).ToList(),
            MemberGrid.SelectedItems.OfType<MemberRow>().Select(r => r.Id).ToList());
    }
}
