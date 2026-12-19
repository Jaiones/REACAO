namespace Reacao.Codes.Concrete.Columns;

/// <summary>Vínculo das bordas verticais de uma lâmina de pilar-parede, como os casos da Figura 15.4.</summary>
public enum WallEdges
{
    /// <summary>A: bordas verticais livres, topo e base apoiados.</summary>
    BothFree,
    /// <summary>B: uma borda vertical apoiada (por outra lâmina) e a outra livre.</summary>
    OneSupported,
    /// <summary>C: as duas bordas verticais apoiadas.</summary>
    BothSupported,
    /// <summary>D: uma borda vertical engastada e a outra livre.</summary>
    OneClamped,
}

/// <summary>Faixa vertical do processo aproximado de 15.9.3: centro (a partir do meio da lâmina), largura e esforços.</summary>
public sealed record WallStrip(double Center, double Width, double Nd, double Myd);

/// <summary>
/// Pilar-parede pela ABNT NBR 6118:2023 (15.9): comprimento equivalente e esbeltez de cada lâmina (15.9.2, Figura 15.4)
/// e decomposição em faixas verticais para o efeito localizado de 2ª ordem (15.9.3, Figura 15.5). Cada faixa se
/// dimensiona como pilar isolado em <see cref="ColumnSecondOrder"/>, com αb ≤ 0,6 permitido quando Myd &lt; M1d,mín.
/// Unidades kN e m.
/// </summary>
public static class WallColumn
{
    /// <summary>ℓe da lâmina de altura ℓ e largura b, β = ℓ/b (Figura 15.4).</summary>
    public static double EquivalentLength(WallEdges edges, double l, double b)
    {
        if (!(l > 0 && b > 0)) throw new ArgumentException("Exige ℓ e b maiores que zero.");
        var beta = l / b;
        return edges switch
        {
            WallEdges.BothFree => l,
            WallEdges.OneSupported => Math.Max(l / (1 + beta * beta / 9), 0.3 * l),
            WallEdges.BothSupported => beta <= 1 ? l / (1 + beta * beta) : l / (2 * beta),
            WallEdges.OneClamped => beta >= 7 ? Math.Min(2 * b, l) : EquivalentLength(WallEdges.OneSupported, l, b),
            _ => throw new ArgumentOutOfRangeException(nameof(edges)),
        };
    }

    /// <summary>
    /// λi = 3,46·ℓe/h (15.9.2 b), que precisa ficar abaixo de 35 para tratar o pilar-parede como elemento linear; com topo
    /// e base engastados e β ≤ 1 pode ser multiplicado por 0,85.
    /// </summary>
    public static double Slenderness(WallEdges edges, double l, double b, double h, bool topAndBaseClamped = false)
    {
        var lambda = 3.46 * EquivalentLength(edges, l, b) / h;
        return topAndBaseClamped && l / b <= 1 ? 0.85 * lambda : lambda;
    }

    /// <summary>
    /// Faixas verticais de largura até 3h ≤ 1 m (15.9.3), iguais, com Ni pela integral de nd(x) = Nd/b + 12·Mxd·x/b³ e
    /// Myid = m1yd·ai (Figura 15.5). Mxd no plano da lâmina, m1yd por metro de largura, fora do plano.
    /// </summary>
    public static IReadOnlyList<WallStrip> Strips(double b, double h, double nd, double mxd, double m1yd)
    {
        if (!(b > 0 && h > 0)) throw new ArgumentException("Exige b e h maiores que zero.");
        var count = (int)Math.Ceiling(b / Math.Min(3 * h, 1.0) - 1e-9);
        var a = b / count;
        return Enumerable.Range(0, count).Select(i =>
        {
            var x = -b / 2 + (i + 0.5) * a;
            return new WallStrip(x, a, (nd / b + 12 * mxd * x / (b * b * b)) * a, m1yd * a);
        }).ToList();
    }
}
