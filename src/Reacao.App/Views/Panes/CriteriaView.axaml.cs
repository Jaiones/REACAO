using Avalonia.Controls;
using Avalonia.Input;
using Avalonia.Interactivity;
using Reacao.App.ViewModels.Panes;

namespace Reacao.App.Views.Panes;

/// <summary>Critérios do projeto. Os campos de texto aplicam no Enter ou ao sair, como no inspetor.</summary>
public partial class CriteriaView : UserControl
{
    public CriteriaView()
    {
        InitializeComponent();
        AddHandler(KeyDownEvent, (_, e) =>
        {
            if (e.Key == Key.Enter && (e.Source as TextBox)?.DataContext is TextField f)
            {
                f.Commit();
                e.Handled = true;
            }
        }, RoutingStrategies.Tunnel);
        AddHandler(LostFocusEvent, (_, e) => ((e.Source as TextBox)?.DataContext as TextField)?.Commit(), RoutingStrategies.Bubble);
    }
}
