namespace Reacao.Catalogs.Materials;

/// <summary>
/// Aço de armadura passiva (barras e fios) da ABNT NBR 7480, como a ABNT NBR 6118 o usa. Tensões em kN/m²
/// (1 MPa = 1000 kN/m²); diâmetros em milímetros, como no comércio.
/// </summary>
/// <param name="Name">Categoria, por exemplo "CA-50".</param>
/// <param name="Fyk">Resistência característica de escoamento fyk.</param>
/// <param name="Diameters">Diâmetros nominais da categoria, em mm (barras para CA-25 e CA-50, fios para CA-60).</param>
public sealed record ReinforcingSteel(string Name, double Fyk, IReadOnlyList<double> Diameters)
{
    /// <summary>Módulo de elasticidade Es = 210 000 MPa (ABNT NBR 6118:2023, item 8.3.5).</summary>
    public double ElasticModulus => 210_000 * SteelGrade.MPa;

    /// <summary>Massa específica, 7850 kg/m³ (ABNT NBR 6118:2023, item 8.3.3).</summary>
    public const double Density = 7850;

    /// <summary>Área nominal da barra de diâmetro <paramref name="diameterMm"/>, em m².</summary>
    public static double Area(double diameterMm) => Math.PI * diameterMm * diameterMm / 4 * 1e-6;

    /// <summary>Massa nominal por metro, em kg/m: massa específica vezes a área nominal.</summary>
    public static double MassPerMeter(double diameterMm) => Density * Area(diameterMm);

    public override string ToString() => Name;
}

/// <summary>
/// Categorias CA-25, CA-50 e CA-60 da ABNT NBR 7480 (fyk = 250, 500 e 600 MPa) com os diâmetros nominais das tabelas
/// de barras e de fios da mesma norma. Lista citada de memória, conferida com os catálogos de vergalhões da Gerdau e
/// da ArcelorMittal; conferir no texto da NBR 7480.
/// </summary>
public static class ReinforcingSteels
{
    private static readonly double[] Bars = [6.3, 8, 10, 12.5, 16, 20, 22, 25, 32, 40];
    private static readonly double[] Wires = [2.4, 3.4, 3.8, 4.2, 4.6, 5, 5.5, 6, 6.4, 7, 8, 9.5, 10];

    /// <summary>CA-25: barras lisas, fyk = 250 MPa.</summary>
    public static ReinforcingSteel CA25 { get; } = new("CA-25", 250 * SteelGrade.MPa, Bars);

    /// <summary>CA-50: barras nervuradas, fyk = 500 MPa.</summary>
    public static ReinforcingSteel CA50 { get; } = new("CA-50", 500 * SteelGrade.MPa, Bars);

    /// <summary>CA-60: fios, fyk = 600 MPa.</summary>
    public static ReinforcingSteel CA60 { get; } = new("CA-60", 600 * SteelGrade.MPa, Wires);

    /// <summary>As três categorias.</summary>
    public static IReadOnlyList<ReinforcingSteel> All { get; } = [CA25, CA50, CA60];

    /// <summary>Procura pela categoria, ignorando maiúsculas, espaços e hífen ("CA50", "ca-50").</summary>
    public static ReinforcingSteel? Find(string name)
    {
        static string Key(string s) => s.Replace(" ", "").Replace("-", "").ToUpperInvariant();
        return All.FirstOrDefault(s => Key(s.Name) == Key(name));
    }
}
