namespace Reacao.Codes.Nbr;

/// <summary>
/// Coeficientes de pressão externa nas paredes de edificação de planta retangular (zonas da Tabela 4 da NBR 6123).
/// Vento a 0° sopra paralelo à maior dimensão <c>a</c>; a 90°, paralelo à menor <c>b</c>.
/// </summary>
/// <param name="A1B1">α = 0°, zonas A1 e B1 (faixas junto à fachada de barlavento).</param>
/// <param name="A2B2">α = 0°, zonas A2 e B2.</param>
/// <param name="C0">α = 0°, fachada de barlavento C.</param>
/// <param name="D0">α = 0°, fachada de sotavento D.</param>
/// <param name="A90">α = 90°, fachada de barlavento A.</param>
/// <param name="B90">α = 90°, fachada de sotavento B.</param>
/// <param name="C1D1">α = 90°, zonas C1 e D1.</param>
/// <param name="C2D2">α = 90°, zonas C2 e D2.</param>
/// <param name="A3B3">α = 0°, zonas A3 e B3 (Nota 3); nulo quando a edição não as tem.</param>
/// <param name="LocalMean">Cpe médio das faixas junto às arestas, para o cálculo de vedações e fixações.</param>
/// <param name="Source">Origem.</param>
public sealed record WallPressureCoefficients(
    double A1B1, double A2B2, double C0, double D0, double A90, double B90, double C1D1, double C2D2, double? A3B3, double LocalMean, NormReference Source);

/// <summary>Permeabilidade das faces para o coeficiente de pressão interna.</summary>
public enum Permeability
{
    /// <summary>Duas faces opostas igualmente permeáveis, as outras impermeáveis.</summary>
    TwoOppositeFaces,

    /// <summary>Quatro faces igualmente permeáveis.</summary>
    FourFaces,

    /// <summary>Abertura dominante na face de barlavento.</summary>
    DominantOpeningWindward,

    /// <summary>Abertura dominante a sotavento, ou paralela ao vento fora de zona de alta sucção: Cpi é o Ce da zona da abertura.</summary>
    DominantOpeningSuction,

    /// <summary>Abertura dominante em zona de alta sucção externa (zonas de Cpe médio).</summary>
    DominantOpeningHighSuction,

    /// <summary>Edificação estanque, com janelas fixas.</summary>
    Sealed,
}

/// <summary>Coeficientes de forma e pressão da ABNT NBR 6123 (5.1b do roteiro). Uma instância por edição.</summary>
public sealed class Nbr6123Coefficients
{
    private readonly Nbr6123.Data _data;
    private readonly Func<string, string?, NormReference> _ref;

    internal Nbr6123Coefficients(Nbr6123.Data data, Func<string, string?, NormReference> reference)
    {
        _data = data;
        _ref = reference;
    }

    /// <summary>
    /// Cpe das paredes para altura <paramref name="h"/>, menor dimensão <paramref name="b"/> e maior <paramref name="a"/>
    /// (m). Vale para h/b ≤ 6 e a/b ≤ 4; entre a/b = 1,5 e 2 interpola linearmente (Nota 2).
    /// </summary>
    public WallPressureCoefficients Walls(double h, double b, double a)
    {
        if (!(h > 0) || !(b > 0) || !(a > 0)) throw new ArgumentOutOfRangeException(nameof(h), "Altura e dimensões devem ser positivas.");
        if (a < b) (a, b) = (b, a);
        var hb = h / b;
        var ab = a / b;
        if (hb > 6 || ab > 4) throw new ArgumentOutOfRangeException(nameof(h), "Fora da Tabela 4 (h/b ≤ 6 e a/b ≤ 4).");
        var rows = _data.Paredes.Linhas;
        var hbMax = rows.Select(r => r.HbMax).Where(m => hb <= m).Min();
        var band = rows.Where(r => r.HbMax == hbMax).OrderBy(r => r.AbMin).ToList();
        var (low, high) = (band[0], band[1]);
        var t = ab <= low.AbMax ? 0 : ab >= high.AbMin ? 1 : (ab - low.AbMax) / (high.AbMin - low.AbMax);
        double V(int i) => Math.Round(low.Cpe[i] + t * (high.Cpe[i] - low.Cpe[i]), 3);
        var mean = Math.Round(low.Medio + t * (high.Medio - low.Medio), 3);
        // Nota 3: a/b = 1 igual a A2 e B2; a/b ≥ 2 vale o da tabela; entre os dois, linear.
        double? a3 = _data.Paredes.A3b3Alongado is { } far ? V(1) + Math.Min(ab - 1, 1) * (far - V(1)) : null;
        return new(V(0), V(1), V(2), V(3), V(4), V(5), V(6), V(7), a3, mean, _ref(_data.Paredes.Item, _data.Paredes.Tabela));
    }

    /// <summary>
    /// Valores de Cpi a considerar (a norma pede o mais nocivo; com mais de um, gere um caso para cada).
    /// <paramref name="openingRatio"/> é a razão entre a área da abertura dominante e a soma das demais aberturas
    /// (só com <see cref="Permeability.DominantOpeningWindward"/>); <paramref name="zoneCe"/> é o Ce da zona da abertura
    /// (só com <see cref="Permeability.DominantOpeningSuction"/>).
    /// </summary>
    public IReadOnlyList<double> InternalPressure(Permeability permeability, double openingRatio = 0, double zoneCe = 0)
    {
        var d = _data.PressaoInterna;
        switch (permeability)
        {
            case Permeability.TwoOppositeFaces:
                return [d.DuasFacesOpostas.Barlavento, d.DuasFacesOpostas.Sotavento];
            case Permeability.FourFaces:
                return d.QuatroFaces;
            case Permeability.DominantOpeningSuction:
                return [zoneCe];
            case Permeability.DominantOpeningWindward:
                return [ByRatio(d.AberturaDominanteBarlavento, openingRatio)];
            case Permeability.DominantOpeningHighSuction:
                return [ByRatio(d.AberturaDominanteAltaSuccao, openingRatio)];
            case Permeability.Sealed:
                return d.Estanque.Length > 0 ? d.Estanque : throw new NotSupportedException("Edificação estanque não cadastrada nesta edição.");
            default:
                throw new ArgumentOutOfRangeException(nameof(permeability));
        }
    }

    private static double ByRatio(List<Nbr6123.RatioRow> table, double ratio)
    {
        if (table.Count == 0) throw new NotSupportedException("Tabela de abertura dominante não cadastrada nesta edição.");
        if (!(ratio >= table[0].Razao)) throw new ArgumentOutOfRangeException(nameof(ratio), $"A razão começa em {table[0].Razao}.");
        if (ratio >= table[^1].Razao) return table[^1].Cpi;
        var j = table.FindIndex(r => r.Razao > ratio);
        var (p, q) = (table[j - 1], table[j]);
        return Math.Round(p.Cpi + (q.Cpi - p.Cpi) * (ratio - p.Razao) / (q.Razao - p.Razao), 3);
    }

    /// <summary>Origem dos valores de Cpi.</summary>
    public NormReference InternalPressureSource => _ref(_data.PressaoInterna.Item, null);
}
