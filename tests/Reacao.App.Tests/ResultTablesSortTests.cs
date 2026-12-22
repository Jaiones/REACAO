using System.ComponentModel;
using Avalonia.Controls;
using Avalonia.Headless.XUnit;
using Reacao.App.Localization;
using Reacao.App.ViewModels.Panes;
using Reacao.App.Views.Panes;
using Xunit;

namespace Reacao.App.Tests;

// Tabelas de resultados ordenadas pelo valor ao clicar no cabeçalho (pendência da Interface B, 5.4f).
public class ResultTablesSortTests
{
    [AvaloniaFact]
    public void Clicking_a_value_column_sorts_the_rows_by_value()
    {
        var vm = new ResultTablesViewModel(Localizer.Instance);
        vm.Displacements.Add(new ResultGridRow(1, null, "", [0.002, 0, 0, 0, 0, 0]));
        vm.Displacements.Add(new ResultGridRow(2, null, "", [-0.010, 0, 0, 0, 0, 0]));
        vm.Displacements.Add(new ResultGridRow(3, null, "", [0.005, 0, 0, 0, 0, 0]));
        var view = new ResultTablesView { DataContext = vm };
        var window = new Window { Content = view };
        window.Show();
        var grid = view.FindControl<DataGrid>("DisplacementGrid")!;

        grid.Columns[2].Sort(ListSortDirection.Descending);
        Avalonia.Threading.Dispatcher.UIThread.RunJobs();

        Assert.Equal([3, 1, 2], grid.CollectionView.Cast<ResultGridRow>().Select(r => r.Id));
        window.Close();
    }
}
