using Reacao.App.Settings;
using Reacao.App.ViewModels.Panes;

namespace Reacao.App.ViewModels;

// Biblioteca de cargas e conferência das cargas lançadas (ADR 0297).
public sealed partial class MainWindowViewModel
{
    public LoadLibraryViewModel? LoadLibrary { get; private set; }

    /// <summary>Abre na faixa de baixo, com o modelo à mostra em cima; na conferência, pintado por carga.</summary>
    public void OpenLoadLibrary(bool audit)
    {
        if (LoadLibrary is null)
        {
            var pane = new LoadLibraryViewModel(_l, () => Session.Document, () => Interaction.Selection, s => Interaction.Selection = s,
                edit => Session.History.Execute(edit), UserLoadStore.Beside(ProfileStore));
            pane.PropertyChanged += (_, e) =>
            {
                if (e.PropertyName == nameof(LoadLibraryViewModel.Painting) && LoadLibrary == pane)
                    ShowCheckColors();
            };
            void Select(object? _, System.ComponentModel.PropertyChangedEventArgs e)
            {
                if (e.PropertyName == nameof(InteractionState.Selection))
                    pane.SelectionChanged();
            }

            Interaction.PropertyChanged += Select;
            WhenClosed(pane, () => Interaction.PropertyChanged -= Select);
            LoadLibrary = pane;
        }

        Interaction.Tool = ToolMode.Select;
        LoadLibrary.Paint |= audit;
        LoadLibrary.ShowsAudit = audit;
        Dock.AddBottom(LoadLibrary);
    }

    /// <summary>Com a conferência aberta e pintando, as cores dela tomam o lugar das da verificação.</summary>
    private void PaintLoads()
    {
        if (LoadLibrary?.Painting is not { } p)
            return;
        Display.StressLegend = null;
        Display.MemberColorOverride = p.Members;
        Display.PlateColorOverride = p.Plates;
        Display.PanelColorOverride = p.Panels;
        Display.MemberHoverNotes = p.MemberNotes;
        Display.LoadLabels = p.Labels;
        ResultsView.DesignView = true; // sem deformada nem diagramas por cima das cores
    }
}
