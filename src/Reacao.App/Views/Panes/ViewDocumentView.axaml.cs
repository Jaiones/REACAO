using Avalonia;
using Avalonia.Controls;
using Avalonia.Input;
using Avalonia.Interactivity;
using Avalonia.VisualTree;
using Reacao.App.ViewModels.Panes;

namespace Reacao.App.Views.Panes;

public partial class ViewDocumentView : UserControl
{
    public ViewDocumentView()
    {
        InitializeComponent();
        DataContextChanged += (_, _) => Attach();
        DynamicPanel.AddHandler(KeyDownEvent, OnDynamicKeyDown, RoutingStrategies.Tunnel);
    }

    private ViewDocumentViewModel? _vm;

    private ViewDocumentViewModel? Vm => DataContext as ViewDocumentViewModel;

    private void Attach()
    {
        if (_vm is not null)
            _vm.PropertyChanged -= OnVmChanged;
        _vm = Vm;
        if (_vm is not null)
            _vm.PropertyChanged += OnVmChanged;
    }

    /// <summary>O painel segue o cursor até se começar a digitar nele (aí fica parado para os campos).</summary>
    private void OnVmChanged(object? sender, System.ComponentModel.PropertyChangedEventArgs e)
    {
        if (e.PropertyName != nameof(ViewDocumentViewModel.SnapPreview) || _vm?.SnapPreview is not { } s || DynamicPanel.IsKeyboardFocusWithin)
            return;
        var size = DynamicPanel.Bounds.Size;
        var x = Math.Clamp(s.Screen.X + 28, 4, Math.Max(4, Bounds.Width - size.Width - 4));
        var y = Math.Clamp(s.Screen.Y + 24, 4, Math.Max(4, Bounds.Height - size.Height - 4));
        Canvas.SetLeft(DynamicPanel, x);
        Canvas.SetTop(DynamicPanel, y);
    }

    /// <summary>Primeiro campo do painel, para a janela mandar o que se digita sobre a vista.</summary>
    public TextBox? FirstDynamicField() =>
        DynamicPanel.IsEffectivelyVisible ? DynamicPanel.GetVisualDescendants().OfType<TextBox>().FirstOrDefault() : null;

    private void OnDynamicKeyDown(object? sender, KeyEventArgs e)
    {
        if (_vm?.Interaction.DynamicInput is not { } dyn)
            return;
        if (e.Key == Key.Enter)
        {
            if (dyn.Submit())
                FirstDynamicField()?.Focus();
            e.Handled = true;
        }
        else if (e.Key == Key.Escape)
        {
            foreach (var f in dyn.Fields)
                f.Text = "";
            Viewport.Focus();
            e.Handled = true;
        }
    }
}
