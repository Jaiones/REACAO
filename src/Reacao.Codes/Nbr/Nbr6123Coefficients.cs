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

/// <summary>
/// Coeficientes de um telhado: Ce por zona (chave com o nome da zona da tabela, prefixada pelo ângulo de incidência α
/// quando a tabela separa por α, como <c>90:HI</c>) e Cpe médio das faixas junto às arestas, pela legenda da tabela.
/// </summary>
public sealed record RoofCoefficients(IReadOnlyDictionary<string, double> Ce, IReadOnlyDictionary<string, double> LocalMean, NormReference Source);

/// <summary>
/// Força num muro ou placa retangular (7.1, Tabela 23 da de 2023): F = Cf·q·ℓ·ha, perpendicular ao plano, com q no topo,
/// para o vento a <paramref name="AlphaDegrees"/> do plano e aplicada a <paramref name="EccentricityOverLength"/>·ℓ da borda de barlavento.
/// </summary>
public sealed record PlateForce(double Cf, double AlphaDegrees, double EccentricityOverLength, NormReference Source);

/// <summary>Telhados múltiplos de tramos iguais (Tabelas 10 a 12 da edição de 2023).</summary>
public enum MultiSpanRoof
{
    /// <summary>Simétricos, com h ≤ a' (Tabela 10).</summary>
    Symmetric,

    /// <summary>Assimétricos, com água menor a 60° e h ≤ a' (Tabela 11).</summary>
    Asymmetric,

    /// <summary>Com uma água vertical (Tabela 12).</summary>
    VerticalFace,
}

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

    /// <summary>
    /// Telhado de duas águas simétrico (Tabela 7 da de 2023), inclinação <paramref name="thetaDegrees"/> de 0° a 60°.
    /// Zonas: <c>90:EFI</c>, <c>90:GHJ</c>, <c>0:EG</c>, <c>0:FH</c> e <c>0:IJ</c> (Nota 3). Entre duas linhas da tabela
    /// interpola em θ; o Cpe médio só sai onde as duas linhas o têm.
    /// </summary>
    public RoofCoefficients TwoSlopeRoof(double h, double b, double a, double thetaDegrees)
    {
        var (t, hb, ab) = (Roofs.DuasAguas, Ratio(h, ref b, ref a), a / b);
        if (hb > 6) throw new ArgumentOutOfRangeException(nameof(h), "Fora da Tabela 7 (h/b ≤ 6).");
        var hbMax = t.Linhas.Select(r => r.HbMax!.Value).Where(m => hb <= m).Min();
        var (ce, mean) = ByTheta(t.Linhas.Where(r => r.HbMax == hbMax).ToList(), thetaDegrees);
        var named = new Dictionary<string, double>
        {
            ["90:EFI"] = ce["EFI"], ["90:GHJ"] = ce["GHJ"], ["0:EG"] = ce["EG"], ["0:FH"] = ce["FH"],
            ["0:IJ"] = Far(ce["FH"], t.IjAlongado!.Value, ab),
        };
        return new(named, mean, _ref(Roofs.Item, t.Tabela));
    }

    /// <summary>
    /// Telhado de uma água (Tabela 8 da de 2023), h/b &lt; 2 e θ de 5° a 30° (para θ = 0°, use a Tabela 7). Zonas por α
    /// (90, 45, 0, −45, −90), mais <c>0:IJ</c> da Nota 1.
    /// </summary>
    public RoofCoefficients OneSlopeRoof(double h, double b, double a, double thetaDegrees)
    {
        var (t, hb, ab) = (Roofs.UmaAgua, Ratio(h, ref b, ref a), a / b);
        if (hb >= t.HbMax) throw new ArgumentOutOfRangeException(nameof(h), "Fora da Tabela 8 (h/b < 2).");
        var (ce, mean) = ByTheta(t.Linhas, thetaDegrees);
        var named = new Dictionary<string, double>(ce) { ["0:IJ"] = Far(ce["0:HL-de-b/2-a-a/2"], t.IjAlongado!.Value, ab) };
        return new(named, mean, _ref(Roofs.Item, t.Tabela));
    }

    /// <summary>
    /// Telhado de duas águas de calha central (Tabela 9 da de 2023), h/b = 0,5, a/b = 1 ou 2, h'p/h até 0,05 ou de 0,1 a 0,2.
    /// Os Cpe médios desta tabela vêm em figura e não foram lançados.
    /// </summary>
    public RoofCoefficients CentralGutterRoof(double aOverB, double parapetOverH)
    {
        var t = Roofs.CalhaCentral;
        var row = t.Linhas.FirstOrDefault(r => r.Ab == aOverB && parapetOverH <= r.HpMax && (r.HpMax <= 0.05 ? true : parapetOverH >= 0.1))
            ?? throw new ArgumentOutOfRangeException(nameof(aOverB), "Fora da Tabela 9 (a/b = 1 ou 2; h'p/h ≤ 0,05 ou de 0,1 a 0,2).");
        return new(row.Ce, new Dictionary<string, double>(), _ref(Roofs.Item, t.Tabela));
    }

    /// <summary>
    /// Muro ou placa retangular de comprimento ℓ e altura ha (7.1, Tabela 23 da de 2023), a <paramref name="gap"/> do solo e
    /// com ou sem placas ou paredes nas extremidades. Devolve o vento perpendicular (α = 90°) e, fora do escoamento
    /// bidimensional, também o oblíquo da tabela; vale o mais desfavorável. Interpola linearmente em ℓ/ha e no afastamento
    /// de 0 a 0,25·ha. Entre ℓ/ha = 10 e 60 sem placas, o oblíquo fica o de ℓ/ha = 10 (a tabela não o dá no meio).
    /// </summary>
    public IReadOnlyList<PlateForce> WallOrPlate(double length, double height, double gap, bool endPlates)
    {
        var t = _data.MurosEPlacas ?? throw new NotSupportedException("Muros e placas não cadastrados nesta edição.");
        if (!(length > 0) || !(height > 0) || !(gap >= 0)) throw new ArgumentOutOfRangeException(nameof(length), "Dimensões positivas e afastamento não negativo.");
        var rows = t.Linhas;
        var r = length / height;
        if (r < rows[0].LSobreH - 1e-9) throw new ArgumentOutOfRangeException(nameof(length), $"Fora da {t.Tabela} (ℓ/ha ≥ {rows[0].LSobreH}).");
        if (r >= (endPlates ? t.BidimensionalComPlacas : t.BidimensionalSemPlacas)) r = rows[^1].LSobreH;
        var g = Math.Min(gap / height / t.AfastamentoElevado, 1);
        double Cf(Nbr6123.PlateRow row, bool oblique) =>
            oblique ? row.NoSolo.CfObliquo!.Value + g * (row.Elevado.CfObliquo!.Value - row.NoSolo.CfObliquo.Value)
                    : row.NoSolo.Cf90 + g * (row.Elevado.Cf90 - row.NoSolo.Cf90);
        var j = Math.Max(1, rows.FindIndex(x => x.LSobreH >= r));
        var (lo, hi) = (rows[j - 1], rows[j]);
        var u = (r - lo.LSobreH) / (hi.LSobreH - lo.LSobreH);
        var source = _ref(t.Item, t.Tabela);
        var result = new List<PlateForce> { new(Cf(lo, false) + u * (Cf(hi, false) - Cf(lo, false)), 90, 0.5, source) };
        if (hi.AlphaObliquo is null && u >= 1 - 1e-9) return result; // escoamento bidimensional: só o perpendicular
        var (a, b) = hi.AlphaObliquo is null ? (lo, lo) : (lo, hi);
        var v = hi.AlphaObliquo is null ? 0 : u;
        result.Add(new(Cf(a, true) + v * (Cf(b, true) - Cf(a, true)),
            a.AlphaObliquo!.Value + v * (b.AlphaObliquo!.Value - a.AlphaObliquo.Value), a.E + v * (b.E - a.E), source));
        return result;
    }

    /// <summary>
    /// Telhados múltiplos de tramos iguais (Tabelas 10 a 12 da de 2023). <paramref name="alphaDegrees"/> é 0, 90 ou 180
    /// (180 só nas Tabelas 11 e 12). Zonas a* … z* (α = 0° e 180°) e b1 a b3 (α = 90°). Interpola em θ entre as linhas.
    /// </summary>
    public RoofCoefficients MultiSpan(MultiSpanRoof type, double thetaDegrees, double alphaDegrees)
    {
        var t = type switch
        {
            MultiSpanRoof.Symmetric => Roofs.MultiplosSimetricos,
            MultiSpanRoof.Asymmetric => Roofs.MultiplosAssimetricos,
            _ => Roofs.MultiplosAguaVertical,
        };
        var rows = t.Linhas.Where(r => r.Alpha == alphaDegrees).ToList();
        if (rows.Count == 0) throw new ArgumentOutOfRangeException(nameof(alphaDegrees), $"A {t.Tabela} não tem α = {alphaDegrees}°.");
        // Linha única: vale para a inclinação da tabela (Tabela 11, 60°) ou até ela (Tabela 10, α = 90°, θ ≤ 45°).
        var ce = rows.Count == 1
            ? (rows[0].ThetaAte ? thetaDegrees <= rows[0].Theta : thetaDegrees == rows[0].Theta)
                ? rows[0].Ce : throw new ArgumentOutOfRangeException(nameof(thetaDegrees), $"A {t.Tabela} vale para θ {(rows[0].ThetaAte ? "≤" : "=")} {rows[0].Theta}°.")
            : ByTheta(rows, thetaDegrees).Ce;
        return new(ce, t.Medio ?? new Dictionary<string, double>(), _ref(Roofs.Item, t.Tabela));
    }

    private Nbr6123.RoofData Roofs => _data.Telhados ?? throw new NotSupportedException("Telhados não cadastrados nesta edição.");

    private static double Ratio(double h, ref double b, ref double a)
    {
        if (!(h > 0) || !(b > 0) || !(a > 0)) throw new ArgumentOutOfRangeException(nameof(h), "Altura e dimensões devem ser positivas.");
        if (a < b) (a, b) = (b, a);
        return h / b;
    }

    // Notas das Tabelas 7 e 8: a/b = 1 igual à zona vizinha; a/b ≥ 2 o valor da nota; entre os dois, linear.
    private static double Far(double near, double far, double ab) => near + Math.Min(ab - 1, 1) * (far - near);

    private static (Dictionary<string, double> Ce, Dictionary<string, double> Mean) ByTheta(List<Nbr6123.RoofRow> rows, double theta)
    {
        var (min, max) = (rows.Min(r => r.Theta!.Value), rows.Max(r => r.Theta!.Value));
        if (!(theta >= min && theta <= max)) throw new ArgumentOutOfRangeException(nameof(theta), $"A inclinação deve estar entre {min}° e {max}°.");
        var hi = rows.First(r => r.Theta >= theta);
        var lo = rows.Last(r => r.Theta <= theta);
        if (hi == lo) return (new(hi.Ce), new(hi.Medio ?? new()));
        var t = (theta - lo.Theta!.Value) / (hi.Theta!.Value - lo.Theta.Value);
        double L(double x, double y) => Math.Round(x + t * (y - x), 4);
        var ce = lo.Ce.ToDictionary(kv => kv.Key, kv => L(kv.Value, hi.Ce[kv.Key]));
        var mean = (lo.Medio ?? new()).Where(kv => hi.Medio?.ContainsKey(kv.Key) == true)
            .ToDictionary(kv => kv.Key, kv => L(kv.Value, hi.Medio![kv.Key]));
        return (ce, mean);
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
