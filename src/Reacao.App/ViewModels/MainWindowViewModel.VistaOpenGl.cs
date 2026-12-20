using Reacao.App.Views.Controls;

namespace Reacao.App.ViewModels;

/// <summary>Preferência da vista OpenGL (ADR 0020, decisão 2): vale para todas as vistas e para a janela de Ligações.</summary>
public sealed partial class MainWindowViewModel
{
    public bool UseOpenGl => _settings.UseOpenGl;

    public string? OpenGlDetail => _l[_settings.UseOpenGl ? "app.openGl.on" : "app.openGl.off"];

    public void ToggleOpenGl()
    {
        Update(_settings with { UseOpenGl = !_settings.UseOpenGl });
        GpuView.Allowed = _settings.UseOpenGl;
        OnPropertyChanged(nameof(UseOpenGl));
    }
}
