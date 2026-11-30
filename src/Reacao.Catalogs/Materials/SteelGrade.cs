namespace Reacao.Catalogs.Materials;

/// <summary>
/// Aço estrutural. Tensões e módulos em kN/m² (1 MPa = 1000 kN/m²) e peso específico em kN/m³,
/// no sistema padrão do núcleo (kN e m).
/// </summary>
/// <param name="Name">Designação, por exemplo "ASTM A572 Grau 50".</param>
/// <param name="Standard">Norma de especificação do produto.</param>
/// <param name="Fy">Resistência ao escoamento fy (valor mínimo especificado).</param>
/// <param name="Fu">Resistência à ruptura fu (valor mínimo especificado).</param>
public sealed record SteelGrade(string Name, string Standard, double Fy, double Fu)
{
    /// <summary>1 MPa em kN/m².</summary>
    public const double MPa = 1000.0;

    /// <summary>Módulo de elasticidade E = 200 000 MPa (ABNT NBR 8800:2024, item 4.6.2.9).</summary>
    public double ElasticModulus { get; init; } = 200_000 * MPa;

    /// <summary>Módulo de elasticidade transversal G = 77 000 MPa (ABNT NBR 8800:2024, item 4.6.2.9).</summary>
    public double ShearModulus { get; init; } = 77_000 * MPa;

    /// <summary>Coeficiente de Poisson ν = 0,3 (ABNT NBR 8800:2024, item 4.6.2.9).</summary>
    public double PoissonRatio { get; init; } = 0.3;

    /// <summary>Coeficiente de dilatação térmica, 1,2 × 10⁻⁵ por °C (ABNT NBR 8800:2024, item 4.6.2.9).</summary>
    public double ThermalExpansion { get; init; } = 1.2e-5;

    /// <summary>Peso específico: massa específica de 7850 kg/m³ (ABNT NBR 8800:2024, item 4.6.2.9) vezes g = 9,80665 m/s².</summary>
    public double UnitWeight { get; init; } = 7850 * 9.80665 / 1000;

    public override string ToString() => Name;
}

/// <summary>
/// Aços estruturais usuais, com fy e fu mínimos especificados.
/// <para>
/// Graus da ABNT NBR 7007 conforme a ABNT NBR 7007:2022, Tabela 3 (norma do produto, edição em
/// vigor). Aços ASTM conforme a ABNT NBR 8800:2024, Anexo A, Tabela A.2; o A572 Grau 60 conforme a
/// tabela de bitolas da Gerdau (rev. 11/2018).
/// </para>
/// <para>
/// AR 350 e AR 350 COR: a NBR 7007:2022 especifica escoamento mínimo de 345 MPa (a edição de 2002 e
/// a Tabela A.1 da NBR 8800:2024 trazem 350 MPa). Vale aqui o valor da norma do produto em vigor,
/// que também é o menor.
/// </para>
/// </summary>
public static class SteelGrades
{
    private const double MPa = SteelGrade.MPa;

    /// <summary>ABNT NBR 7007 BR190 (baixa resistência): fy = 190 MPa, fu = 330 MPa.</summary>
    public static SteelGrade BR190 { get; } = new("BR190", "ABNT NBR 7007", 190 * MPa, 330 * MPa);

    /// <summary>ABNT NBR 7007 MR250: fy = 250 MPa, fu = 400 MPa.</summary>
    public static SteelGrade MR250 { get; } = new("MR250", "ABNT NBR 7007", 250 * MPa, 400 * MPa);

    /// <summary>ABNT NBR 7007 AR350: fy = 345 MPa, fu = 450 MPa.</summary>
    public static SteelGrade AR350 { get; } = new("AR350", "ABNT NBR 7007", 345 * MPa, 450 * MPa);

    /// <summary>ABNT NBR 7007 AR350 COR (patinável): fy = 345 MPa, fu = 485 MPa.</summary>
    public static SteelGrade AR350COR { get; } = new("AR350 COR", "ABNT NBR 7007", 345 * MPa, 485 * MPa);

    /// <summary>ABNT NBR 7007 AR415: fy = 415 MPa, fu = 520 MPa.</summary>
    public static SteelGrade AR415 { get; } = new("AR415", "ABNT NBR 7007", 415 * MPa, 520 * MPa);

    /// <summary>ASTM A36: fy = 250 MPa, fu = 400 MPa.</summary>
    public static SteelGrade A36 { get; } = new("ASTM A36", "ASTM A36", 250 * MPa, 400 * MPa);

    /// <summary>ASTM A572 Grau 50: fy = 345 MPa, fu = 450 MPa. Aço padrão dos perfis W e HP da Gerdau.</summary>
    public static SteelGrade A572Grade50 { get; } = new("ASTM A572 Grau 50", "ASTM A572", 345 * MPa, 450 * MPa);

    /// <summary>ASTM A572 Grau 60: fy = 415 MPa, fu = 520 MPa.</summary>
    public static SteelGrade A572Grade60 { get; } = new("ASTM A572 Grau 60", "ASTM A572", 415 * MPa, 520 * MPa);

    /// <summary>ASTM A992: fy = 345 MPa, fu = 450 MPa.</summary>
    public static SteelGrade A992 { get; } = new("ASTM A992", "ASTM A992", 345 * MPa, 450 * MPa);

    /// <summary>Todos os aços da biblioteca.</summary>
    public static IReadOnlyList<SteelGrade> All { get; } =
        new[] { BR190, MR250, AR350, AR350COR, AR415, A36, A572Grade50, A572Grade60, A992 };

    /// <summary>Procura pelo nome, ignorando maiúsculas e espaços.</summary>
    public static SteelGrade? Find(string name)
    {
        static string Key(string s) => s.Replace(" ", "").Replace("-", "").ToUpperInvariant();
        return All.FirstOrDefault(g => Key(g.Name) == Key(name));
    }
}
