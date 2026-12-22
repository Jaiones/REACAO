using Avalonia.Controls;

namespace Reacao.App.Views.Panes;

/// <summary>Troca pelo mais leve por grupo ("Aplicar" confirma; "Parar" cancela o cálculo em andamento).</summary>
public partial class GroupOptimizeView : UserControl
{
    public GroupOptimizeView()
    {
        InitializeComponent();
        OkButton.Click += (_, _) => Accepted?.Invoke(this, EventArgs.Empty);
        CancelButton.Click += (_, _) => Cancelled?.Invoke(this, EventArgs.Empty);
        StopButton.Click += (_, _) => (DataContext as ViewModels.Panes.GroupOptimizeViewModel)?.Cancel();
    }

    public event EventHandler? Accepted;

    public event EventHandler? Cancelled;
}
