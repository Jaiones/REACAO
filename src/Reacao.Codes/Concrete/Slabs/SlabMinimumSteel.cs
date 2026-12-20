using Reacao.Codes.Concrete.Beams;

namespace Reacao.Codes.Concrete.Slabs;

/// <summary>Posição da armadura passiva na laje, como nas linhas da Tabela 19.1.</summary>
public enum SlabSteelPosition
{
    /// <summary>Negativa sobre apoio com continuidade: ρs ≥ ρmín.</summary>
    Negative,
    /// <summary>Negativa de borda sem continuidade: ρs ≥ 0,67·ρmín, até 0,15 do vão menor a partir da face do apoio.</summary>
    NegativeFreeEdge,
    /// <summary>Positiva de laje armada nas duas direções: ρs ≥ 0,67·ρmín.</summary>
    PositiveTwoWay,
    /// <summary>Positiva principal de laje armada numa direção: ρs ≥ ρmín.</summary>
    PositiveOneWayMain,
    /// <summary>Positiva secundária de laje armada numa direção: 20 % da principal, 0,9 cm²/m e 0,5·ρmín.</summary>
    PositiveOneWaySecondary,
}

/// <summary>Armadura ativa da laje, como nas colunas da Tabela 19.1.</summary>
public enum SlabPrestress
{
    /// <summary>Sem armadura ativa.</summary>
    None,
    /// <summary>Armadura ativa aderente.</summary>
    Bonded,
    /// <summary>Armadura ativa não aderente.</summary>
    Unbonded,
}

/// <summary>
/// Armaduras passivas mínimas de lajes (19.3.3.2 e Tabela 19.1), por metro de largura (m²/m), com ou sem armadura
/// ativa. ρmín·h vem do momento mínimo de 17.3.5.2.1, o mesmo das vigas em
/// <see cref="RectangularBeamFlexure.MinimumSteel"/>, com bw = 1 m; ρp·h é a armadura ativa por metro.
/// </summary>
public static class SlabMinimumSteel
{
    /// <param name="h">Espessura da laje.</param>
    /// <param name="d">Altura útil da armadura considerada.</param>
    /// <param name="mainSteel">Armadura principal (m²/m), só para a secundária de laje numa direção.</param>
    /// <param name="prestress">Armadura ativa da laje.</param>
    /// <param name="activeSteel">Armadura ativa por metro de largura, m²/m (ρp·h).</param>
    /// <returns>Mínima em m²/m; a secundária de laje numa direção com armadura não aderente não tem mínimo na tabela (0).</returns>
    public static double PerMeter(SlabSteelPosition position, double h, double d, ConcreteDesignParameters concrete,
        double fyd = 500_000 / 1.15, double mainSteel = 0, SlabPrestress prestress = SlabPrestress.None, double activeSteel = 0)
    {
        if (!(h > 0 && d > 0 && d < h)) throw new ArgumentException("Exige 0 < d < h.");
        if (activeSteel < 0 || (prestress == SlabPrestress.None && activeSteel != 0))
            throw new ArgumentException("Armadura ativa só com protensão, e não negativa.", nameof(activeSteel));
        var min = RectangularBeamFlexure.MinimumSteel(1, h, d, concrete, fyd);
        var ap = activeSteel;
        return (position, prestress) switch
        {
            (SlabSteelPosition.Negative, SlabPrestress.None) => min,
            (SlabSteelPosition.Negative, SlabPrestress.Bonded) => Math.Max(min - ap, 0.67 * min),
            (SlabSteelPosition.Negative, SlabPrestress.Unbonded) => Math.Max(min - 0.5 * ap, 0.67 * min),
            (SlabSteelPosition.NegativeFreeEdge, _) => 0.67 * min,
            (SlabSteelPosition.PositiveTwoWay, SlabPrestress.None) => 0.67 * min,
            (SlabSteelPosition.PositiveTwoWay, SlabPrestress.Bonded) => Math.Max(0.67 * min - ap, 0.5 * min),
            (SlabSteelPosition.PositiveTwoWay, SlabPrestress.Unbonded) => Math.Max(min - 0.5 * ap, 0.5 * min),
            (SlabSteelPosition.PositiveOneWayMain, SlabPrestress.None) => min,
            (SlabSteelPosition.PositiveOneWayMain, SlabPrestress.Bonded) => Math.Max(min - ap, 0.5 * min),
            (SlabSteelPosition.PositiveOneWayMain, SlabPrestress.Unbonded) => Math.Max(min - 0.5 * ap, 0.5 * min),
            (SlabSteelPosition.PositiveOneWaySecondary, SlabPrestress.Unbonded) => 0,
            (SlabSteelPosition.PositiveOneWaySecondary, _) => Math.Max(Math.Max(0.2 * mainSteel, 0.9e-4), 0.5 * min),
            _ => throw new ArgumentOutOfRangeException(nameof(position)),
        };
    }
}
