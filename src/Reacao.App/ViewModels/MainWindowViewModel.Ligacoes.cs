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
            Connections = new ConnectionsViewModel(_l, edit => Session.History.Execute(edit), () => LastResults, name => Files.PickExchangeSaveAsync(name, "txt"));
            Session.Changed += (_, _) => Connections.Refresh(Session.Document, Interaction.Selection);
            Interaction.PropertyChanged += (_, e) =>
            {
                if (e.PropertyName == nameof(InteractionState.Selection))
                    Connections.Refresh(Session.Document, Interaction.Selection);
            };
        }

        Connections.Refresh(Session.Document, Interaction?.Selection ?? SelectionSet.Empty);
        ConnectionsRequested?.Invoke(Connections);
    }
}
