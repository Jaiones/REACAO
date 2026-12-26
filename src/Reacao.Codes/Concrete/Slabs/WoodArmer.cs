namespace Reacao.Codes.Concrete.Slabs;

/// <summary>Momentos de dimensionamento por metro nas direções X e Y das armaduras, kN·m/m.</summary>
/// <param name="BottomX">Armadura inferior em X (≥ 0).</param>
/// <param name="BottomY">Armadura inferior em Y (≥ 0).</param>
/// <param name="TopX">Armadura superior em X (≤ 0).</param>
/// <param name="TopY">Armadura superior em Y (≤ 0).</param>
public sealed record SlabDesignMoments(double BottomX, double BottomY, double TopX, double TopY);

/// <summary>
/// Momentos de dimensionamento de lajes e cascas a partir de (mx, my, mxy) do modelo de elementos finitos, com armadura
/// ortogonal nas direções X e Y, pelo método de Wood e Armer (R. H. Wood, "The reinforcement of slabs in accordance
/// with a pre-determined field of moments", Concrete, v. 2, n. 2, 1968; G. S. T. Armer, discussão no mesmo volume).
/// A NBR 6118:2023 (14.7) aceita a análise elástica das placas; a armadura de cada direção sai do momento resultante
/// como viga de 1 m de largura (<see cref="SteelPerMeter"/>). Sinal: mx, my &gt; 0 tracionam a face inferior.
/// </summary>
public static class WoodArmer
{
    public static SlabDesignMoments Moments(double mx, double my, double mxy)
    {
        var t = Math.Abs(mxy);
        double bx = mx + t, by = my + t;
        if (bx < 0) (bx, by) = (0, mx == 0 ? by : my + t * t / Math.Abs(mx));
        else if (by < 0) (bx, by) = (my == 0 ? bx : mx + t * t / Math.Abs(my), 0);

        double tx = mx - t, ty = my - t;
        if (tx > 0) (tx, ty) = (0, mx == 0 ? ty : my - t * t / Math.Abs(mx));
        else if (ty > 0) (tx, ty) = (my == 0 ? tx : mx - t * t / Math.Abs(my), 0);

        return new SlabDesignMoments(Math.Max(bx, 0), Math.Max(by, 0), Math.Min(tx, 0), Math.Min(ty, 0));
    }

    /// <summary>
    /// Armadura por metro, m²/m, para o momento de cálculo md (kN·m/m) numa faixa de 1 m, pela flexão de viga retangular
    /// (17.2.2). Só a armadura de cálculo: as mínimas de laje (19.3.3.2) ficam com quem chama. Recusa o momento que pede
    /// armadura de compressão.
    /// </summary>
    public static double SteelPerMeter(double md, double h, double d, ConcreteDesignParameters concrete, double fyk = 500_000) =>
        md == 0 ? 0 : Beams.RectangularBeamFlexure.DesignSingly(1.0, h, d, md, concrete, fyk).AsRequired;
}
