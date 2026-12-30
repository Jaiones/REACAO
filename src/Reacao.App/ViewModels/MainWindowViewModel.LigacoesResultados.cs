using Reacao.App.ViewModels.Panes;
using Reacao.Editor.Editing;

namespace Reacao.App.ViewModels;

// Verificação das ligações na aba Resultados: faixa de baixo, como as barras; o duplo clique abre o módulo Ligações.
public sealed partial class MainWindowViewModel
{
    public ConnectionChecksViewModel? ConnectionChecks { get; private set; }

    public void OpenConnectionChecks() => Track(OpenConnectionChecksAsync());

    public async Task OpenConnectionChecksAsync()
    {
        if (!HasResults)
            return;
        if (ConnectionChecks?.Owner is not Dock.Model.Core.IDock { VisibleDockables: { } open } || !open.Contains(ConnectionChecks))
        {
            ConnectionChecks = new ConnectionChecksViewModel(_l)
            {
                Work = this,
                SelectNodes = nodes =>
                {
                    Interaction.Tool = ToolMode.Select;
                    Interaction.Selection = SelectionSet.Of(nodes: nodes);
                },
                OpenConnection = node =>
                {
                    Interaction.Selection = SelectionSet.Of(nodes: [node]); // a seleção do nó já leva o módulo à ligação
                    OpenConnections();
                },
            };
            var checks = ConnectionChecks;
            checks.PropertyChanged += (_, e) =>
            {
                if (e.PropertyName == nameof(ConnectionChecksViewModel.NodeColors) && !IsOutdated(checks))
                    Display.NodeColorOverride = checks.NodeColors;
            };
            // Fechar a faixa tira as cores dos nós.
            WhenClosed(checks, () =>
            {
                checks.Abandon();
                Display.NodeColorOverride = null;
            });
        }

        Dock.ActivateView(Dock.View3D);
        Dock.AddBottom(ConnectionChecks);
        var set = ResultsView.Set;
        ShowsResultsOf(ConnectionChecks, set);
        await ConnectionChecks.RunAsync(set);
    }
}
