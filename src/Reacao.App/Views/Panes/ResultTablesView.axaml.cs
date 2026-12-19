using Avalonia.Controls;
using Reacao.App.ViewModels.Panes;
using Reacao.Editor.Results;

namespace Reacao.App.Views.Panes;

/// <summary>Tabelas de resultados. A lógica fica em ResultTablesViewModel; aqui só os títulos das colunas com a unidade.</summary>
public partial class ResultTablesView : UserControl
{
    public ResultTablesView()
    {
        InitializeComponent();
        DataContextChanged += (_, _) =>
        {
            if (DataContext is not ResultTablesViewModel vm)
                return;
            vm.PropertyChanged += (_, e) =>
            {
                if (e.PropertyName == nameof(ResultTablesViewModel.Units))
                    SetHeaders(vm);
            };
            SetHeaders(vm);
        };
    }

    private void SetHeaders(ResultTablesViewModel vm)
    {
        foreach (var (grid, table, first) in new[] { (DisplacementGrid, ResultTable.Displacements, 2), (ReactionGrid, ResultTable.Reactions, 2), (ForceGrid, ResultTable.Forces, 3) })
        {
            var headers = vm.Headers(table);
            for (var i = 0; i < headers.Count; i++)
                grid.Columns[first + i].Header = headers[i];
        }

        ForceGrid.Columns[1].Header = vm.PositionHeader;
    }
}
