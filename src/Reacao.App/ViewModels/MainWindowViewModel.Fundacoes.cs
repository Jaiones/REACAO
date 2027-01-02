using Reacao.App.Modules.Fundacoes;
using Reacao.Editor.Editing;

namespace Reacao.App.ViewModels;

// Módulo auxiliar de Fundações (ADR 0131, molde da ADR 0100): janela própria sobre o mesmo documento.
public sealed partial class MainWindowViewModel
{
    /// <summary>Estado da janela de Fundações; criado na primeira abertura e reaproveitado.</summary>
    public FoundationsViewModel? Foundations { get; private set; }

    /// <summary>A janela principal mostra (ou traz para a frente) a janela do módulo.</summary>
    public event Action<FoundationsViewModel>? FoundationsRequested;

    public void OpenFoundations()
    {
        if (Foundations is null)
        {
            // Ligações e fundações não mudam o cálculo do pórtico: gerar umas não invalida as reações para as outras (teste do galpão 10 × 20 m).
            Foundations = new FoundationsViewModel(_l, () => CurrentResults(d => d with { Connections = [], Foundations = [], StripFootings = [] }), edit => Session.History.Execute(edit));
            // A edificação em 3D dentro do módulo, só para escolher apoios, com a seleção da janela principal (João, 27/12).
            Foundations.AttachStructure(new Panes.ViewDocumentViewModel(_l, Panes.ViewKind.ThreeD,
                new Panes.ViewDisplaySettings { ShowGrid = false, ShowJoints = false }, 1, Interaction));
            Session.Changed += (_, _) => Foundations.Refresh(Session.Document, Interaction.Selection);
            Interaction.PropertyChanged += (_, e) =>
            {
                if (e.PropertyName == nameof(InteractionState.Selection))
                    Foundations.Refresh(Session.Document, Interaction.Selection);
            };
        }

        Foundations.IsOpen = true;
        Foundations.Refresh(Session.Document, Interaction?.Selection ?? SelectionSet.Empty);
        FoundationsRequested?.Invoke(Foundations);
    }
}
