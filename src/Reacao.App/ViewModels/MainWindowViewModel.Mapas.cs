using Reacao.Editor.Results;

namespace Reacao.App.ViewModels;

// Mapas de cores das cascas e sólidos na tela (7.1c).
public sealed partial class MainWindowViewModel
{
    public void ShowShellMap(ShellMapQuantity? quantity) =>
        ResultsView.SetMap(quantity ?? (ResultsView.Map?.Value is null or ShellMapQuantity.None ? ShellMapQuantity.Displacement : ShellMapQuantity.None));

    // A faixa monta os menus antes de existir a exibição dos resultados (construtor da janela).
    public IReadOnlyList<(string Label, Action Run)> ShellMapMenu() => ResultsView is null ? [] :
        ResultsView.MapQuantities.Select(c => (c.Label, (Action)(() => ResultsView.SetMap(c.Value)))).ToList();
}
