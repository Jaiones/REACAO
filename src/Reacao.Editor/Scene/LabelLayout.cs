namespace Reacao.Editor.Scene;

/// <summary>
/// Lugar dos textos na tela: guarda as caixas ocupadas (girados inclusive) e diz se um texto novo cabe sem cair sobre
/// outro texto nem sobre o desenho.
/// </summary>
public sealed class LabelLayout
{
    /// <summary>Altura das letras no desenho, em metros: a planta inteira muda de tamanho junto com a vista.</summary>
    public const double TextHeight = 0.28;

    /// <summary>Menor letra que ainda se lê e maior letra que não esconde o desenho, em pixels.</summary>
    public const double MinSize = 7, MaxSize = 12;

    private readonly List<(Vec2 Center, Vec2 U, Vec2 V, double W, double H, double Radius)> _taken = [];

    /// <summary>Letra para a escala da vista (pixels por metro).</summary>
    public static double Size(double pixelsPerMeter) => Math.Clamp(TextHeight * pixelsPerMeter, MinSize, MaxSize);

    /// <summary>Marca a caixa como ocupada, sem conferir (corpo de viga, pilar, bolinha de eixo).</summary>
    public void Block(Vec2 center, double angle, double width, double height) => _taken.Add(Box(center, angle, width, height));

    /// <summary>Ocupa a caixa, se ela estiver livre.</summary>
    public bool TryPlace(Vec2 center, double angle, double width, double height)
    {
        var box = Box(center, angle, width, height);
        if (_taken.Any(t => Overlap(t, box)))
            return false;
        _taken.Add(box);
        return true;
    }

    private static (Vec2, Vec2, Vec2, double, double, double) Box(Vec2 center, double angle, double width, double height) =>
        (center, new Vec2(Math.Cos(angle), Math.Sin(angle)), new Vec2(-Math.Sin(angle), Math.Cos(angle)), width / 2, height / 2,
            Math.Sqrt(width * width + height * height) / 2);

    /// <summary>Eixos separadores dos dois retângulos; encostar não conta como sobreposição.</summary>
    private static bool Overlap((Vec2 Center, Vec2 U, Vec2 V, double W, double H, double Radius) a, (Vec2 Center, Vec2 U, Vec2 V, double W, double H, double Radius) b)
    {
        var d = b.Center - a.Center;
        if (d.Length >= a.Radius + b.Radius)
            return false;
        bool Apart(Vec2 n) => Math.Abs(Vec2.Dot(d, n)) >= a.W * Math.Abs(Vec2.Dot(a.U, n)) + a.H * Math.Abs(Vec2.Dot(a.V, n))
            + b.W * Math.Abs(Vec2.Dot(b.U, n)) + b.H * Math.Abs(Vec2.Dot(b.V, n)) - 1e-6;
        return !(Apart(a.U) || Apart(a.V) || Apart(b.U) || Apart(b.V));
    }
}
