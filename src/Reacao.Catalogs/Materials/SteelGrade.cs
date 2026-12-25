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

    // ASTM A500/A500M-23, Tabela 2: uma linha só para tubos circulares, quadrados e retangulares (edições antigas davam
    // fy menor no circular: 290 e 315 MPa na A500-07). Os nomes "circular" e "retangular" ficam porque os arquivos os gravam.

    /// <summary>ASTM A500 Grau B, tubo circular: fy = 315 MPa, fu = 400 MPa (ASTM A500/A500M-23, Tabela 2).</summary>
    public static SteelGrade A500GradeBRound { get; } = new("ASTM A500 Grau B circular", "ASTM A500", 315 * MPa, 400 * MPa);

    /// <summary>ASTM A500 Grau B, tubo quadrado ou retangular: fy = 315 MPa, fu = 400 MPa.</summary>
    public static SteelGrade A500GradeBShaped { get; } = new("ASTM A500 Grau B retangular", "ASTM A500", 315 * MPa, 400 * MPa);

    /// <summary>ASTM A500 Grau C, tubo circular: fy = 345 MPa, fu = 425 MPa (ASTM A500/A500M-23, Tabela 2).</summary>
    public static SteelGrade A500GradeCRound { get; } = new("ASTM A500 Grau C circular", "ASTM A500", 345 * MPa, 425 * MPa);

    /// <summary>ASTM A500 Grau C, tubo quadrado ou retangular: fy = 345 MPa, fu = 425 MPa.</summary>
    public static SteelGrade A500GradeCShaped { get; } = new("ASTM A500 Grau C retangular", "ASTM A500", 345 * MPa, 425 * MPa);

    /// <summary>ABNT NBR 7008-1 ZAR 230 (chapa zincada dos perfis formados a frio): fy = 230 MPa, fu = 310 MPa.</summary>
    public static SteelGrade ZAR230 { get; } = new("ZAR 230", "ABNT NBR 7008-1", 230 * MPa, 310 * MPa);

    /// <summary>ABNT NBR 7008-1 ZAR 250 (chapa zincada dos perfis formados a frio): fy = 250 MPa, fu = 360 MPa.</summary>
    public static SteelGrade ZAR250 { get; } = new("ZAR 250", "ABNT NBR 7008-1", 250 * MPa, 360 * MPa);

    /// <summary>ABNT NBR 7008-1 ZAR 280 (chapa zincada dos perfis formados a frio): fy = 280 MPa, fu = 380 MPa.</summary>
    public static SteelGrade ZAR280 { get; } = new("ZAR 280", "ABNT NBR 7008-1", 280 * MPa, 380 * MPa);

    /// <summary>ABNT NBR 7008-1 ZAR 320 (chapa zincada dos perfis formados a frio): fy = 320 MPa, fu = 390 MPa.</summary>
    public static SteelGrade ZAR320 { get; } = new("ZAR 320", "ABNT NBR 7008-1", 320 * MPa, 390 * MPa);

    /// <summary>ABNT NBR 7008-1 ZAR 345 (chapa zincada dos perfis formados a frio): fy = 345 MPa, fu = 430 MPa.</summary>
    public static SteelGrade ZAR345 { get; } = new("ZAR 345", "ABNT NBR 7008-1", 345 * MPa, 430 * MPa);

    /// <summary>ABNT NBR 7008-1 ZAR 400 (chapa zincada dos perfis formados a frio): fy = 400 MPa, fu = 450 MPa.</summary>
    public static SteelGrade ZAR400 { get; } = new("ZAR 400", "ABNT NBR 7008-1", 400 * MPa, 450 * MPa);

    /// <summary>
    /// Todos os aços da biblioteca. O ZAR 550 fica de fora: fu/fy = 1,04 não atende a relação mínima 1,08 que a
    /// ABNT NBR 14762 pede aos aços estruturais.
    /// </summary>
    public static IReadOnlyList<SteelGrade> All { get; } =
        new[] { BR190, MR250, AR350, AR350COR, AR415, A36, A572Grade50, A572Grade60, A992, A500GradeBRound, A500GradeBShaped, A500GradeCRound, A500GradeCShaped, ZAR230, ZAR250, ZAR280, ZAR320, ZAR345, ZAR400 };

    /// <summary>
    /// Aço do material da barra (formato 37, ADR 0261): o f_y e o f_u que o usuário digitou valem sobre os do catálogo,
    /// com E e G do material quando informados; sem f_y no material, o aço do catálogo pelo nome. Nulo quando o nome não
    /// está no catálogo e o material não traz f_y e f_u.
    /// </summary>
    public static SteelGrade? Of(Reacao.Core.Model.Material material)
    {
        ArgumentNullException.ThrowIfNull(material);
        var catalog = Find(material.Name);
        if (material.Fy is not > 0 || (material.Fu ?? catalog?.Fu) is not { } fu || fu <= 0)
            return catalog;
        var grade = (catalog ?? new SteelGrade(material.Name, "usuário", 0, 0)) with { Fy = material.Fy.Value, Fu = fu };
        if (material.ElasticModulus > 0)
            grade = grade with { ElasticModulus = material.ElasticModulus };
        if (material.ShearModulus > 0)
            grade = grade with { ShearModulus = material.ShearModulus };
        return grade;
    }

    /// <summary>Procura pelo nome, ignorando maiúsculas e espaços.</summary>
    public static SteelGrade? Find(string name)
    {
        // "A572-50" e "ASTM A572 Gr. 50" acham o "ASTM A572 Grau 50", como o assistente sugere.
        static string Key(string s) => s.ToUpperInvariant().Replace("ASTM", "").Replace("GRAU", "").Replace("GR", "").Replace(".", "").Replace(" ", "").Replace("-", "");
        return All.FirstOrDefault(g => Key(g.Name) == Key(name));
    }
}
