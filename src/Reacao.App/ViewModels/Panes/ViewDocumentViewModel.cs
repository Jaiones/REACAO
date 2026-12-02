using CommunityToolkit.Mvvm.ComponentModel;
using Dock.Model.Mvvm.Controls;
using Reacao.App.Localization;

namespace Reacao.App.ViewModels.Panes;

/// <summary>Tipo de vista.</summary>
public enum ViewKind
{
    ThreeD,
    Plan,
    Elevation,
    Section,
}

/// <summary>
/// Vista do modelo, como documento do Dock. O desenho entra no item 3 do roteiro (cena, Skia e OpenGL, ADR 0020);
/// por ora mostra a área vazia com o aviso.
/// </summary>
public sealed partial class ViewDocumentViewModel : Document
{
    private readonly Localizer _l;

    public ViewDocumentViewModel(Localizer l, ViewKind kind)
    {
        _l = l;
        Kind = kind;
        Id = "View." + kind;
        CanClose = false;
        Refresh();
        _l.LanguageChanged += (_, _) => Refresh();
    }

    public ViewKind Kind { get; }

    [ObservableProperty]
    private string _placeholder = "";

    [ObservableProperty]
    private string _placeholderHint = "";

    private void Refresh()
    {
        Title = _l["view." + Kind.ToString().ToLowerInvariant()];
        Placeholder = _l["view.placeholder"];
        PlaceholderHint = _l["view.placeholder.hint"];
    }
}
