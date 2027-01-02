using Avalonia;
using Avalonia.Controls;
using Avalonia.Layout;
using Avalonia.Media;
using Avalonia.Platform.Storage;
using Reacao.App.Localization;
using Reacao.Core.IO;

namespace Reacao.App.Services;

/// <summary>Diálogos e seleção de arquivos da janela principal, com o visual do Reação.</summary>
public sealed class WindowDialogs(Window owner, Localizer l) : IDialogs, IFileDialogs
{
    private static readonly FilePickerFileType ReacaoFiles = new("Reação") { Patterns = ["*" + ModelFile.Extension] };

    public async Task<string?> PickOpenAsync()
    {
        var files = await owner.StorageProvider.OpenFilePickerAsync(new FilePickerOpenOptions
        {
            Title = l["cmd.file.open"],
            AllowMultiple = false,
            FileTypeFilter = [new FilePickerFileType(l["file.filter"]) { Patterns = ReacaoFiles.Patterns }],
        });
        return files.Count == 0 ? null : files[0].TryGetLocalPath();
    }

    public async Task<string?> PickDrawingAsync()
    {
        var files = await owner.StorageProvider.OpenFilePickerAsync(new FilePickerOpenOptions
        {
            Title = l["underlays.import"],
            AllowMultiple = false,
            FileTypeFilter = [new FilePickerFileType(l["underlays.filter"]) { Patterns = ["*.dwg", "*.dxf", "*.pdf", "*.ifc", "*.DWG", "*.DXF", "*.PDF", "*.IFC"] }],
        });
        return files.Count == 0 ? null : files[0].TryGetLocalPath();
    }

    public async Task<string?> PickCsvSaveAsync(string suggestedName)
    {
        var file = await owner.StorageProvider.SaveFilePickerAsync(new FilePickerSaveOptions
        {
            Title = l["cmd.results.export"],
            SuggestedFileName = suggestedName + ".csv",
            DefaultExtension = "csv",
            FileTypeChoices = [new FilePickerFileType(l["results.export.filter"]) { Patterns = ["*.csv"] }],
            ShowOverwritePrompt = true,
        });
        return file?.TryGetLocalPath();
    }

    public async Task<string?> PickExchangeOpenAsync(string extension)
    {
        var files = await owner.StorageProvider.OpenFilePickerAsync(new FilePickerOpenOptions
        {
            Title = l["exchange.import." + extension],
            AllowMultiple = false,
            FileTypeFilter = [new FilePickerFileType(extension.ToUpperInvariant()) { Patterns = ["*." + extension, "*." + extension.ToUpperInvariant()] }],
        });
        return files.Count == 0 ? null : files[0].TryGetLocalPath();
    }

    public async Task<string?> PickExchangeSaveAsync(string suggestedName, string extension)
    {
        var file = await owner.StorageProvider.SaveFilePickerAsync(new FilePickerSaveOptions
        {
            Title = l["exchange.export." + extension],
            SuggestedFileName = suggestedName + "." + extension,
            DefaultExtension = extension,
            FileTypeChoices = [new FilePickerFileType(extension.ToUpperInvariant()) { Patterns = ["*." + extension] }],
            ShowOverwritePrompt = true,
        });
        return file?.TryGetLocalPath();
    }

    public async Task<string?> PickSaveAsync(string suggestedName)
    {
        var file = await owner.StorageProvider.SaveFilePickerAsync(new FilePickerSaveOptions
        {
            Title = l["cmd.file.saveAs"],
            SuggestedFileName = suggestedName + ModelFile.Extension,
            DefaultExtension = ModelFile.Extension.TrimStart('.'),
            FileTypeChoices = [new FilePickerFileType(l["file.filter"]) { Patterns = ReacaoFiles.Patterns }],
            ShowOverwritePrompt = true,
        });
        var path = file?.TryGetLocalPath();
        if (path is not null && !path.EndsWith(ModelFile.Extension, StringComparison.OrdinalIgnoreCase))
            path += ModelFile.Extension;
        return path;
    }

    public async Task<SaveChoice> AskSaveChangesAsync(string projectName)
    {
        var choice = SaveChoice.Cancel;
        var dialog = Build(l["dialog.save.title"], l.Format("dialog.save.message", projectName),
            (l["dialog.save.yes"], true, () => choice = SaveChoice.Save),
            (l["dialog.save.no"], false, () => choice = SaveChoice.Discard),
            (l["dialog.cancel"], false, () => choice = SaveChoice.Cancel));
        await Escapable(dialog).ShowDialog(owner);
        return choice;
    }

    public async Task<bool> AskYesNoAsync(string title, string message, string yes, string no)
    {
        var answer = false;
        var dialog = Build(title, message, (yes, true, () => answer = true), (no, false, () => answer = false));
        await Escapable(dialog).ShowDialog(owner);
        return answer;
    }

    public async Task ShowErrorAsync(string title, string message)
    {
        var dialog = Build(title, message, (l["dialog.ok"], true, () => { }));
        await Escapable(dialog).ShowDialog(owner);
    }

    public async Task<Reacao.Core.Model.Section?> PickSectionAsync(string? current, Reacao.Core.Model.CatalogReference? composite = null, bool lying = false)
    {
        var vm = new ViewModels.SectionPickerViewModel(l.Culture, current)
        {
            Planned = l["picker.section.planned"],
            Translate = key => l.Has(key) ? l[key] : null,
        };
        if (composite?.Arrangement is not null)
            vm.OpenComposite(composite);
        else
            vm.Lying = lying;
        var ok = false;
        var view = new Views.SectionPickerView { DataContext = vm };
        var window = new Window
        {
            Title = l["picker.section.title"],
            Width = 1080,
            Height = 720,
            MinWidth = 760,
            MinHeight = 440,
            ShowInTaskbar = false,
            WindowStartupLocation = WindowStartupLocation.CenterOwner,
            Content = view,
        };
        view.Accepted += (_, _) =>
        {
            ok = vm.Selected is not null;
            window.Close();
        };
        view.Cancelled += (_, _) => window.Close();
        await Escapable(window).ShowDialog(owner);
        return ok ? vm.Result : null;
    }

    public async Task<Reacao.Core.Model.Section?> PickReplacementAsync(ViewModels.Panes.ProfileSwapViewModel swap)
    {
        Reacao.Core.Model.Section? chosen = null;
        var view = new Views.Panes.ProfileSwapView { DataContext = swap };
        var window = new Window
        {
            Title = swap.Title,
            Width = 520,
            Height = 560,
            MinWidth = 420,
            MinHeight = 360,
            ShowInTaskbar = false,
            WindowStartupLocation = WindowStartupLocation.CenterOwner,
            Content = view,
        };
        view.Accepted += (_, _) =>
        {
            chosen = swap.Selected is { IsCurrent: false } row ? row.Section : null;
            window.Close();
        };
        view.Cancelled += (_, _) => window.Close();
        await Escapable(window).ShowDialog(owner);
        return chosen;
    }

    public async Task<bool> ConfirmGroupOptimizationAsync(ViewModels.Panes.GroupOptimizeViewModel optimize)
    {
        var ok = false;
        var view = new Views.Panes.GroupOptimizeView { DataContext = optimize };
        var window = new Window
        {
            Title = Localization.Localizer.Instance["optgroups.title"],
            Width = 860,
            Height = 520,
            MinWidth = 560,
            MinHeight = 320,
            ShowInTaskbar = false,
            WindowStartupLocation = WindowStartupLocation.CenterOwner,
            Content = view,
        };
        view.Accepted += (_, _) =>
        {
            ok = true;
            window.Close();
        };
        view.Cancelled += (_, _) => window.Close();
        await Escapable(window).ShowDialog(owner);
        return ok;
    }

    public async Task<bool> ConfirmSectionReviewAsync(ViewModels.Panes.SectionReviewViewModel review)
    {
        var ok = false;
        var view = new Views.Panes.SectionReviewView { DataContext = review };
        var window = new Window
        {
            Title = Localization.Localizer.Instance["secreview.title"],
            Width = 860,
            Height = 520,
            MinWidth = 560,
            MinHeight = 320,
            ShowInTaskbar = false,
            WindowStartupLocation = WindowStartupLocation.CenterOwner,
            Content = view,
        };
        view.Accepted += (_, _) =>
        {
            ok = true;
            window.Close();
        };
        view.Cancelled += (_, _) => window.Close();
        await Escapable(window).ShowDialog(owner);
        return ok;
    }

    public async Task ShowRunComparisonAsync(string title, IReadOnlyList<ViewModels.RunComparisonRow> rows)
    {
        var l = Localizer.Instance;
        var grid = new DataGrid
        {
            ItemsSource = rows,
            AutoGenerateColumns = false,
            IsReadOnly = true,
            GridLinesVisibility = DataGridGridLinesVisibility.Horizontal,
            FontSize = 12,
            Margin = new Thickness(12),
        };
        foreach (var (header, path) in new[] { ("runs.col.quantity", "Quantity"), ("runs.col.before", "Before"), ("runs.col.after", "After"), ("runs.col.change", "Change") })
            grid.Columns.Add(new DataGridTextColumn { Header = l[header], Binding = new Avalonia.Data.Binding(path), Width = DataGridLength.Auto });
        var window = new Window
        {
            Title = title,
            Width = 640,
            Height = Math.Clamp(120 + 26 * rows.Count, 220, 640), // a comparação entre revisões tem uma linha por mudança
            ShowInTaskbar = false,
            WindowStartupLocation = WindowStartupLocation.CenterOwner,
            Content = grid,
        };
        await Escapable(window).ShowDialog(owner);
    }

    /// <summary>
    /// Esc fecha o diálogo como Cancelar (qualidade de vida do João, 20/12: Esc sai de qualquer comando). A troca de
    /// perfil e a troca pelo mais leve não tinham botão de cancelar com Esc.
    /// </summary>
    public static Window Escapable(Window window)
    {
        Reacao.App.Views.WindowFit.ToScreen(window); // diálogo maior que a tela (125 % ou 150 %) encolhe para caber

        window.KeyDown += (_, e) =>
        {
            if (e.Key == Avalonia.Input.Key.Escape && !e.Handled)
            {
                e.Handled = true;
                window.Close();
            }
        };
        return window;
    }

    private static Window Build(string title, string message, params (string Text, bool Primary, Action OnClick)[] buttons)
    {
        var window = new Window
        {
            Title = title,
            Width = 440,
            SizeToContent = SizeToContent.Height,
            CanResize = false,
            ShowInTaskbar = false,
            WindowStartupLocation = WindowStartupLocation.CenterOwner,
        };
        var row = new StackPanel { Orientation = Orientation.Horizontal, Spacing = 8, HorizontalAlignment = HorizontalAlignment.Right };
        foreach (var (text, primary, onClick) in buttons)
        {
            var b = new Button { Content = text, MinWidth = 96, HorizontalContentAlignment = HorizontalAlignment.Center };
            if (primary)
            {
                b.Classes.Add("accent");
                b.IsDefault = true;
            }
            if (text == buttons[^1].Text && buttons.Length > 1)
                b.IsCancel = true;
            b.Click += (_, _) =>
            {
                onClick();
                window.Close();
            };
            row.Children.Add(b);
        }

        window.Content = new StackPanel
        {
            Margin = new Thickness(22, 20, 22, 18),
            Spacing = 10,
            Children =
            {
                new TextBlock { Text = title, FontSize = 15, FontWeight = FontWeight.SemiBold },
                new TextBlock { Text = message, TextWrapping = TextWrapping.Wrap, Margin = new Thickness(0, 0, 0, 10) },
                row,
            },
        };
        return window;
    }
}
