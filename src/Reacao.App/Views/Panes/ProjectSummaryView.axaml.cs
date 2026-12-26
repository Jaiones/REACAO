using Avalonia.Controls;
using Reacao.App.ViewModels.Panes;

namespace Reacao.App.Views.Panes;

/// <summary>Resumo do projeto. A lógica fica em ProjectSummaryViewModel.</summary>
public partial class ProjectSummaryView : UserControl
{
    public ProjectSummaryView()
    {
        InitializeComponent();
        ItemGrid.DoubleTapped += (_, _) => (DataContext as ProjectSummaryViewModel)?.OpenSelected();
    }
}
