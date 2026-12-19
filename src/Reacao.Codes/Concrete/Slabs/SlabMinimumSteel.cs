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

/// <summary>
/// Armaduras mínimas de lajes sem armadura ativa (19.3.3.2 e Tabela 19.1), por metro de largura (m²/m). ρmín·h vem do
/// momento mínimo de 17.3.5.2.1, o mesmo das vigas em <see cref="RectangularBeamFlexure.MinimumSteel"/>, com bw = 1 m.
/// shortcut: lajes protendidas (colunas de armadura ativa da Tabela 19.1) ainda não.
/// </summary>
public static class SlabMinimumSteel
{
    /// <param name="h">Espessura da laje.</param>
    /// <param name="d">Altura útil da armadura considerada.</param>
    /// <param name="mainSteel">Armadura principal (m²/m), só para a secundária de laje numa direção.</param>
    public static double PerMeter(SlabSteelPosition position, double h, double d, ConcreteDesignParameters concrete,
        double fyd = 500_000 / 1.15, double mainSteel = 0)
    {
        if (!(h > 0 && d > 0 && d < h)) throw new ArgumentException("Exige 0 < d < h.");
        var rhoMinTimesH = RectangularBeamFlexure.MinimumSteel(1, h, d, concrete, fyd);
        return position switch
        {
            SlabSteelPosition.Negative or SlabSteelPosition.PositiveOneWayMain => rhoMinTimesH,
            SlabSteelPosition.NegativeFreeEdge or SlabSteelPosition.PositiveTwoWay => 0.67 * rhoMinTimesH,
            SlabSteelPosition.PositiveOneWaySecondary => Math.Max(Math.Max(0.2 * mainSteel, 0.9e-4), 0.5 * rhoMinTimesH),
            _ => throw new ArgumentOutOfRangeException(nameof(position)),
        };
    }
}
