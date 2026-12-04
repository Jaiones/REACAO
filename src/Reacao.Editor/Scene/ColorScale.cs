namespace Reacao.Editor.Scene;

/// <summary>
/// Escala de cores das deformações: azul (zero) → ciano → verde → amarelo → vermelho (máximo), a mesma ordem dos
/// mapas de cores de programas de elementos finitos. ARGB.
/// </summary>
public static class ColorScale
{
    private static readonly (double T, byte R, byte G, byte B)[] Stops =
    [
        (0.00, 0x2B, 0x4B, 0xD8),
        (0.25, 0x1F, 0xB8, 0xE0),
        (0.50, 0x3C, 0xC8, 0x4A),
        (0.75, 0xF2, 0xD0, 0x2C),
        (1.00, 0xE5, 0x38, 0x3B),
    ];

    /// <summary>Cor da fração <paramref name="t"/> (0 a 1) da escala, interpolada entre as cinco cores.</summary>
    public static uint Of(double t)
    {
        t = double.IsFinite(t) ? Math.Clamp(t, 0, 1) : 0;
        for (var i = 1; i < Stops.Length; i++)
        {
            if (t > Stops[i].T)
                continue;
            var a = Stops[i - 1];
            var b = Stops[i];
            var f = (t - a.T) / (b.T - a.T);
            byte L(byte x, byte y) => (byte)Math.Round(x + (y - x) * f);
            return 0xFF000000u | ((uint)L(a.R, b.R) << 16) | ((uint)L(a.G, b.G) << 8) | L(a.B, b.B);
        }

        var last = Stops[^1];
        return 0xFF000000u | ((uint)last.R << 16) | ((uint)last.G << 8) | last.B;
    }

    /// <summary>Valores das marcas da legenda: 0, ¼, ½, ¾ e o máximo.</summary>
    public static double[] Ticks(double max) => [0, max * 0.25, max * 0.5, max * 0.75, max];
}
