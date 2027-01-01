using Avalonia.Controls;

namespace Reacao.App.Views.Panes;

/// <summary>Conferência das seções da proposta ("Aplicar" confirma; "Parar" cancela o cálculo em andamento).</summary>
public partial class SectionReviewView : UserControl
{
    public SectionReviewView()
    {
        InitializeComponent();
        OkButton.Click += (_, _) => Accepted?.Invoke(this, EventArgs.Empty);
        CancelButton.Click += (_, _) => Cancelled?.Invoke(this, EventArgs.Empty);
        StopButton.Click += (_, _) => (DataContext as ViewModels.Panes.SectionReviewViewModel)?.Cancel();
    }

    public event EventHandler? Accepted;

    public event EventHandler? Cancelled;
}
