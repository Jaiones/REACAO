using Avalonia.Controls;
using Avalonia.Headless;
using Avalonia.Headless.XUnit;
using Avalonia.Input;
using Reacao.App.Services;
using Xunit;

namespace Reacao.App.Tests;

// Qualidade de vida (João, 20/12): Esc sai de qualquer comando. Os diálogos (seção, troca de perfil, mais leve por grupo,
// comparação, erro, salvar) fecham com Esc como se fosse Cancelar.
public sealed class DialogEscapeTests
{
    [AvaloniaFact]
    public void Escape_closes_a_dialog_window()
    {
        var w = WindowDialogs.Escapable(new Window { Content = new TextBox() });
        var closed = false;
        w.Closed += (_, _) => closed = true;
        w.Show();
        w.KeyPressQwerty(PhysicalKey.Escape, RawInputModifiers.None);
        Assert.True(closed);
    }
}
