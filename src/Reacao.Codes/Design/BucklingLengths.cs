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
}
