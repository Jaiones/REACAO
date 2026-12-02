using CommunityToolkit.Mvvm.ComponentModel;
using Dock.Model.Mvvm.Controls;
using Reacao.App.Localization;

namespace Reacao.App.ViewModels.Panes;

/// <summary>
/// Painel Propriedades. Nesta etapa mostra só o estado vazio; a edição em lote entra com a seleção (roteiro, item 6).
/// </summary>
public sealed partial class PropertiesPaneViewModel : Tool
{
    private readonly Localizer _l;

    public PropertiesPaneViewModel(Localizer l)
    {
        _l = l;
        Id = "Properties";
        CanClose = false;
        Refresh();
        _l.LanguageChanged += (_, _) => Refresh();
    }

    [ObservableProperty]
    private string _emptyTitle = "";

    [ObservableProperty]
    private string _emptyHint = "";

    private void Refresh()
    {
        Title = _l["pane.properties"];
        EmptyTitle = _l["properties.empty.title"];
        EmptyHint = _l["properties.empty.hint"];
    }
}
