using Reacao.Core.Model;

namespace Reacao.Codes.Concrete;

public sealed partial class ConcreteMemberDesigner
{
    /// <summary>Altura da base de concreto da vigota treliçada, m (3 a 4 cm; Gerdau, Gibi de Lajes Treliçadas, p. 6).</summary>
    private const double JoistBase = 0.03;

    /// <summary>
    /// Nervuras transversais de travamento da treliçada de uma direção: nenhuma abaixo de 4 m de vão, uma no de 4 m e, acima
    /// dele, no máximo a cada 2 m (NBR 6118:1980, uma a 4 m e duas a 6 m, citada em M. O. Cunha, dissertação, EESC-USP, 2012, p. 12 a 14,
    /// com a recomendação de Avilla Jr., 2009, de 2 m; o Gibi da Gerdau, p. 8, também usa 2 m). A largura e as barras pela altura da
    /// treliça são as do catálogo Laje Fácil (Termotécnica, TTCA-TEC003, 2007). A NBR 6118:2023 não fixa a regra: a nervura é
    /// construtiva, divide carga concentrada entre as vigotas e não entra na resistência nem no peso.
    /// </summary>
    public static (int Count, double Spacing, double Width, int Bars, double Diameter) CrossRibs(Plate plate)
    {
        if (plate.System is not { Type: SlabType.Lattice, TwoWay: false, TotalHeight: { } h, Topping: { } hf } system)
            return default;
        var axis = (system.Direction ?? plate.LocalAxisX ?? plate.Outline[1] - plate.Outline[0]).Normalized();
        var span = plate.Outline.Max(p => Vector3.Dot(p, axis)) - plate.Outline.Min(p => Vector3.Dot(p, axis));
        if (span < 4 - 1e-6)
            return default;
        var (width, bars, phi) = (h - hf) switch { < 0.11 => (0.08, 2, 0.0063), < 0.14 => (0.08, 2, 0.008), < 0.18 => (0.10, 4, 0.008), < 0.225 => (0.10, 4, 0.010), _ => (0.12, 4, 0.010) };
        var count = (int)Math.Ceiling(span / 2 - 1e-6) - 1;
        return (count, span / (count + 1), width, bars, phi);
    }
}
