using Reacao.Core.Model;

namespace Reacao.Codes.Design;

/// <summary>Comprimentos de flambagem que a fachada usa quando o critério da barra não os informa.</summary>
public static class BucklingLengths
{
    /// <summary>
    /// K·L em torno de z local (eixo fraco): o informado em <see cref="MemberDesign.BucklingZ"/>; sem ele, o maior trecho
    /// entre travamentos da mesa mais travada (correntes, laje), sem passar do comprimento. Decisão do João (22/12/2026):
    /// o travamento lateral da mesa vale para a compressão e para o limite de esbeltez.
    /// </summary>
    public static double WeakAxis(MemberDesign design, double length)
    {
        ArgumentNullException.ThrowIfNull(design);
        if (design.BucklingZ is { } z)
            return z.EffectiveLength(length);
        var braced = new[] { design.LateralBuckling?.Top, design.LateralBuckling?.Bottom }
            .Where(f => f is not null && (f.UnbracedLength is not null || f.BracePositions is { Count: > 0 }))
            .Select(f => f!.Segments(length).Max())
            .DefaultIfEmpty(length)
            .Min();
        return Math.Min(braced, length);
    }

    /// <summary>
    /// Comprimentos destravados da barra tracionada em torno de y e de z local (NBR 8800, 5.2.8.1; NBR 14762, 9.6.3): os
    /// mesmos travamentos da compressão, sem o coeficiente K, que é da flambagem, e sem passar do comprimento da peça.
    /// </summary>
    public static (double Ly, double Lz) Unbraced(MemberDesign design, double length)
    {
        ArgumentNullException.ThrowIfNull(design);
        return (Math.Min(design.BucklingY?.Length ?? length, length),
            design.BucklingZ is { } z ? Math.Min(z.Length ?? length, length) : WeakAxis(design, length));
    }

    /// <summary>
    /// L_b do perfil deitado: o travamento lateral do perfil fletido em M_z só vale onde as duas faces (±z local) estão
    /// presas, então vale o maior trecho das duas. Sem travamento informado, o comprimento da barra.
    /// </summary>
    public static double Lying(MemberDesign design, double length)
    {
        ArgumentNullException.ThrowIfNull(design);
        return new[] { design.LateralBuckling?.Top, design.LateralBuckling?.Bottom }
            .Max(f => (f ?? new FlangeBracing()).Segments(length).Max());
    }
}
