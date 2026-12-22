using Avalonia.Controls;

namespace Reacao.App.Views.Panes;

/// <summary>Troca de perfil pela família do catálogo (duplo clique ou "Trocar" confirma).</summary>
public partial class ProfileSwapView : UserControl
{
    public ProfileSwapView()
    {
        InitializeComponent();
        OkButton.Click += (_, _) => Accepted?.Invoke(this, EventArgs.Empty);
        CancelButton.Click += (_, _) => Cancelled?.Invoke(this, EventArgs.Empty);
        SwapGrid.DoubleTapped += (_, _) => Accepted?.Invoke(this, EventArgs.Empty);
    }

    public event EventHandler? Accepted;

    public event EventHandler? Cancelled;
}
