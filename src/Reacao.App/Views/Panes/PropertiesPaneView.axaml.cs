using Avalonia.Controls;
using Avalonia.Input;
using Avalonia.Interactivity;
using Reacao.App.ViewModels.Panes;

namespace Reacao.App.Views.Panes;

public partial class PropertiesPaneView : UserControl
{
    public PropertiesPaneView()
    {
        InitializeComponent();
        // Campos do inspetor: aplicam no Enter e ao sair do campo; Esc desfaz o que foi digitado.
        AddHandler(KeyDownEvent, OnFieldKeyDown, RoutingStrategies.Tunnel);
        AddHandler(LostFocusEvent, OnFieldLostFocus, RoutingStrategies.Bubble);
    }

    private static TextField? FieldOf(object? source) => (source as TextBox)?.DataContext as TextField;

    private void OnFieldKeyDown(object? sender, KeyEventArgs e)
    {
        if (FieldOf(e.Source) is not { } field)
            return;
        if (e.Key == Key.Enter)
        {
            field.Commit();
            e.Handled = true;
        }
    }

    private void OnFieldLostFocus(object? sender, RoutedEventArgs e) => FieldOf(e.Source)?.Commit();
}
