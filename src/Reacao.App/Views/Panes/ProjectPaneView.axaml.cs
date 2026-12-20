using Avalonia.Controls;
using Avalonia.Controls.Primitives;
using Avalonia.VisualTree;
using Avalonia.Data.Converters;
using Avalonia.Interactivity;
using Reacao.App.Localization;
using Reacao.App.ViewModels.Panes;

namespace Reacao.App.Views.Panes;

public partial class ProjectPaneView : UserControl
{
    /// <summary>Botão direito numa vista guardada: renomear, copiar e apagar (tela de 07/12). As outras linhas não têm menu.</summary>
    /// <summary>Olho apagado quando o tipo está oculto.</summary>
    public static readonly IValueConverter EyeOpacity = new FuncValueConverter<bool, double>(shown => shown ? 1 : 0.35);

    public static readonly IValueConverter ViewMenu = new FuncValueConverter<bool, FlyoutBase?>(saved => saved ? NewViewMenu() : (FlyoutBase?)null);

    public ProjectPaneView() => InitializeComponent();

    private static MenuFlyout NewViewMenu()
    {
        var l = Localizer.Instance;
        var menu = new MenuFlyout();
        menu.Opening += (s, _) =>
        {
            var f = (MenuFlyout)s!;
            if (f.Target is not { DataContext: ProjectItemViewModel item } target
                || target.FindAncestorOfType<ProjectPaneView>()?.DataContext is not ProjectPaneViewModel pane)
                return;
            f.Items.Clear();
            f.Items.Add(new MenuItem { Header = l["project.view.rename"], Command = pane.StartRenameCommand, CommandParameter = item });
            f.Items.Add(new MenuItem { Header = l["project.view.copy"], Command = pane.CopySavedViewCommand, CommandParameter = item });
            f.Items.Add(new MenuItem { Header = l["project.view.delete"], Command = pane.DeleteSavedViewCommand, CommandParameter = item });
        };
        return menu;
    }

    private void OnRenameBoxShown(object? sender, Avalonia.VisualTreeAttachmentEventArgs e)
    {
        if (sender is TextBox box)
        {
            box.PropertyChanged += (_, a) =>
            {
                if (a.Property == IsVisibleProperty && box.IsVisible)
                {
                    box.Focus();
                    box.SelectAll();
                }
            };
        }
    }
}
