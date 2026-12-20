namespace Reacao.App.Views.Controls;

/// <summary>
/// Liga e desliga as vistas OpenGL do programa todo (preferência "Vista OpenGL" na aba Arquivo). A variável de ambiente
/// <c>REACAO_SKIA=1</c> desliga sempre, para máquinas onde o driver dá problema antes mesmo de abrir a tela.
/// </summary>
public static class GpuView
{
    private static bool _allowed = Environment.GetEnvironmentVariable("REACAO_SKIA") != "1";

    public static bool Allowed
    {
        get => _allowed;
        set
        {
            value &= Environment.GetEnvironmentVariable("REACAO_SKIA") != "1";
            if (_allowed == value)
                return;
            _allowed = value;
            AllowedChanged?.Invoke();
        }
    }

    public static event Action? AllowedChanged;
}
