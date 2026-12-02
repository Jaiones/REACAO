using Avalonia.Controls;
using Avalonia.Input;
using CommunityToolkit.Mvvm.Input;
using Reacao.App.ViewModels;

namespace Reacao.App.Views;

public partial class MainWindow : Window
{
    public MainWindow()
    {
        InitializeComponent();
        FocusSearchCommand = new RelayCommand(() => SearchBox.Focus());
        KeyBindings.Add(new KeyBinding { Gesture = KeyGesture.Parse("Ctrl+K"), Command = FocusSearchCommand });
        TitleBar.PointerPressed += OnTitleBarPressed;
        SearchBox.KeyDown += OnSearchKeyDown;
    }

    /// <summary>Ctrl+K: vai para a busca de comandos.</summary>
    public IRelayCommand FocusSearchCommand { get; }

    private MainWindowViewModel? Vm => DataContext as MainWindowViewModel;

    private void OnTitleBarPressed(object? sender, PointerPressedEventArgs e)
    {
        if (e.Source is not (Grid or StackPanel or TextBlock))
            return;
        if (e.ClickCount == 2)
            WindowState = WindowState == WindowState.Maximized ? WindowState.Normal : WindowState.Maximized;
        else if (e.GetCurrentPoint(this).Properties.IsLeftButtonPressed)
            BeginMoveDrag(e);
    }

    private void OnSearchKeyDown(object? sender, KeyEventArgs e)
    {
        var search = Vm?.Search;
        if (search is null)
            return;
        switch (e.Key)
        {
            case Key.Enter:
                search.RunSelected();
                e.Handled = true;
                break;
            case Key.Escape:
                search.Clear();
                Focus();
                e.Handled = true;
                break;
            case Key.Down or Key.Up when search.Results.Count > 0:
                var i = search.Selected is null ? -1 : search.Results.IndexOf(search.Selected);
                i = Math.Clamp(i + (e.Key == Key.Down ? 1 : -1), 0, search.Results.Count - 1);
                search.Selected = search.Results[i];
                e.Handled = true;
                break;
        }
    }
}
