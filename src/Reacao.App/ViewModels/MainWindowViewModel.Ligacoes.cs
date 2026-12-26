using Reacao.App.Modules.Ligacoes;
using Reacao.Editor.Editing;

namespace Reacao.App.ViewModels;

// Módulo auxiliar de Ligações (8.4, ADR 0100): janela própria sobre o mesmo documento e o mesmo desfazer.
public sealed partial class MainWindowViewModel
{
    /// <summary>Estado da janela de Ligações; criado na primeira abertura e reaproveitado.</summary>
    public ConnectionsViewModel? Connections { get; private set; }

    /// <summary>A janela principal mostra (ou traz para a frente) a janela do módulo.</summary>
    public event Action<ConnectionsViewModel>? ConnectionsRequested;

    public void OpenConnections()
    {
        if (Connections is null)
        {
            Connections = new ConnectionsViewModel(_l, edit => Session.History.Execute(edit), () => CurrentResults(d => d with { Connections = [] }), name => Files.PickExchangeSaveAsync(name, "txt"));
            // Estrutura em 3D dentro do módulo, com a seleção da janela principal: escolher as barras sem sair dele.
            var structure = new Panes.ViewDocumentViewModel(_l, Panes.ViewKind.ThreeD, Display, 1, Interaction, ResultsView);
            structure.SetDocument(Session.Document, refit: true);
            Connections.Structure = structure;
            Connections.Select = s => Interaction.Selection = s;
            Session.Changed += (_, _) =>
            {
                structure.SetDocument(Session.Document, refit: false);
                Connections.Refresh(Session.Document, Interaction.Selection);
            };
            Interaction.PropertyChanged += (_, e) =>
            {
                if (e.PropertyName == nameof(InteractionState.Selection))
                    Connections.Refresh(Session.Document, Interaction.Selection);
            };
        }

        Connections.Refresh(Session.Document, Interaction?.Selection ?? SelectionSet.Empty);
        // Começa pela estrutura, a não ser que a seleção já seja de uma ligação (João, 20/12).
        Connections.ShowStructure = Connections.Selected is null;
        ConnectionsRequested?.Invoke(Connections);
    }
}
