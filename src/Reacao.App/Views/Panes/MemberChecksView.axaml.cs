using Avalonia.Controls;
using Reacao.App.ViewModels.Panes;

namespace Reacao.App.Views.Panes;

/// <summary>Verificações por barra. A lógica fica em MemberChecksViewModel.</summary>
public partial class MemberChecksView : UserControl
{
    public MemberChecksView()
    {
        InitializeComponent();
        // Duplo clique numa viga ou pilar de concreto abre o detalhamento do elemento (módulo Concreto).
        BeamGrid.DoubleTapped += (_, _) => Open((BeamGrid.SelectedItem as ConcreteBeamRow)?.Member);
        ColumnGrid.DoubleTapped += (_, _) => Open((ColumnGrid.SelectedItem as ConcreteColumnRow)?.Member);
        // No aço e na madeira, o duplo clique abre a folha da barra (esforços, verificação e ligações das pontas).
        CheckGrid.DoubleTapped += (_, _) =>
        {
            if (CheckGrid.SelectedItem is MemberCheckRow row && DataContext is MemberChecksViewModel { OpenSheet: { } open })
                open(row.Member);
        };
    }

    private void Open(int? member)
    {
        if (member is { } id && DataContext is MemberChecksViewModel { OpenElement: { } open })
            open(id);
    }
}
