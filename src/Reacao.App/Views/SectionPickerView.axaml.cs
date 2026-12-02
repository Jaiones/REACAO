using Avalonia.Controls;
using Avalonia.Input;

namespace Reacao.App.Views;

/// <summary>Escolha de seção no catálogo (duplo clique ou OK confirma).</summary>
public partial class SectionPickerView : UserControl
{
    public SectionPickerView()
    {
        InitializeComponent();
        OkButton.Click += (_, _) => Accepted?.Invoke(this, EventArgs.Empty);
        CancelButton.Click += (_, _) => Cancelled?.Invoke(this, EventArgs.Empty);
        ProfileList.DoubleTapped += (_, _) => Accepted?.Invoke(this, EventArgs.Empty);
        AttachedToVisualTree += (_, _) => SearchBox.Focus();
    }

    public event EventHandler? Accepted;

    public event EventHandler? Cancelled;
}
