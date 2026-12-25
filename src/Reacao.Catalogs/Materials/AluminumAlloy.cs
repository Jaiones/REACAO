namespace Reacao.Catalogs.Materials;

/// <summary>
/// Liga de alumínio estrutural, com o têmpera no nome. Tensões e módulos em kN/m² e peso específico em kN/m³, no sistema
/// padrão do núcleo (kN e m).
/// </summary>
/// <param name="Name">Designação com têmpera, por exemplo "6061-T6".</param>
/// <param name="MaxThickness">Maior espessura (m) em que valem <paramref name="Fy"/> e <paramref name="Fu"/>.</param>
/// <param name="Fy">Resistência ao escoamento à tração (mínima especificada).</param>
/// <param name="Fu">Resistência à ruptura à tração (mínima especificada).</param>
public sealed record AluminumAlloy(string Name, double MaxThickness, double Fy, double Fu)
{
    /// <summary>Módulo de elasticidade E = 70 000 MPa (EN 1999-1-1:2007, 3.2.5).</summary>
    public double ElasticModulus { get; init; } = 70_000 * SteelGrade.MPa;

    /// <summary>Módulo de elasticidade transversal G = 27 000 MPa (EN 1999-1-1:2007, 3.2.5).</summary>
    public double ShearModulus { get; init; } = 27_000 * SteelGrade.MPa;

    /// <summary>Coeficiente de Poisson ν = 0,3 (EN 1999-1-1:2007, 3.2.5).</summary>
    public double PoissonRatio { get; init; } = 0.3;

    /// <summary>Coeficiente de dilatação térmica, 23 × 10⁻⁶ por °C (EN 1999-1-1:2007, 3.2.5).</summary>
    public double ThermalExpansion { get; init; } = 23e-6;

    /// <summary>Peso específico: 2700 kg/m³ (EN 1999-1-1:2007, 3.2.5) vezes g = 9,80665 m/s².</summary>
    public double UnitWeight { get; init; } = 2700 * 9.80665 / 1000;

    public override string ToString() => Name;
}

/// <summary>
/// Ligas usuais de perfis extrudados (série 6xxx), para as séries da Aluminum Association do catálogo. f_y e f_u mínimos
/// da Aluminum Association, Aluminum Standards and Data, Tabela 11.1 (perfis extrudados, ed. 2009), na menor faixa de
/// espessura em que valem; as constantes elásticas e a densidade são as da EN 1999-1-1:2007, 3.2.5, porque não há norma
/// brasileira de projeto de estruturas de alumínio (a ABNT NBR 15819 e a NBR 14229 tratam só do produto).
/// </summary>
public static class AluminumAlloys
{
    private const double Ksi = 6.894757 * SteelGrade.MPa;
    private const double In = 0.0254;

    /// <summary>6061-T6: f_y = 35 ksi (241 MPa), f_u = 38 ksi (262 MPa).</summary>
    public static AluminumAlloy A6061T6 { get; } = new("6061-T6", 1.000 * In, 35 * Ksi, 38 * Ksi);

    /// <summary>6063-T5 até 12,7 mm: f_y = 16 ksi (110 MPa), f_u = 22 ksi (152 MPa).</summary>
    public static AluminumAlloy A6063T5 { get; } = new("6063-T5", 0.500 * In, 16 * Ksi, 22 * Ksi);

    /// <summary>6063-T6: f_y = 25 ksi (172 MPa), f_u = 30 ksi (207 MPa).</summary>
    public static AluminumAlloy A6063T6 { get; } = new("6063-T6", 1.000 * In, 25 * Ksi, 30 * Ksi);

    /// <summary>6005-T5: f_y = 35 ksi (241 MPa), f_u = 38 ksi (262 MPa).</summary>
    public static AluminumAlloy A6005T5 { get; } = new("6005-T5", 1.000 * In, 35 * Ksi, 38 * Ksi);

    /// <summary>6351-T5: f_y = 35 ksi (241 MPa), f_u = 38 ksi (262 MPa).</summary>
    public static AluminumAlloy A6351T5 { get; } = new("6351-T5", 1.000 * In, 35 * Ksi, 38 * Ksi);

    /// <summary>6351-T6 até 19 mm: f_y = 37 ksi (255 MPa), f_u = 42 ksi (290 MPa).</summary>
    public static AluminumAlloy A6351T6 { get; } = new("6351-T6", 0.749 * In, 37 * Ksi, 42 * Ksi);

    /// <summary>6082-T6 até 152 mm: f_y = 38 ksi (262 MPa), f_u = 45 ksi (310 MPa).</summary>
    public static AluminumAlloy A6082T6 { get; } = new("6082-T6", 6.000 * In, 38 * Ksi, 45 * Ksi);

    public static IReadOnlyList<AluminumAlloy> All { get; } = [A6061T6, A6063T5, A6063T6, A6005T5, A6351T5, A6351T6, A6082T6];

    /// <summary>Procura pelo nome, ignorando maiúsculas, espaços e hífens (com ou sem o prefixo "Al").</summary>
    public static AluminumAlloy? Find(string name)
    {
        static string Key(string s) => s.Replace(" ", "").Replace("-", "").ToUpperInvariant().TrimStart('A', 'L');
        return All.FirstOrDefault(a => Key(a.Name) == Key(name));
    }
}
