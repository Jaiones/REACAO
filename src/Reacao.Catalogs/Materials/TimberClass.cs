namespace Reacao.Catalogs.Materials;

/// <summary>
/// Classe de resistência de madeira (ABNT NBR 7190-1:2022). Tensões e módulos em kN/m² e peso específico em kN/m³,
/// no sistema padrão do núcleo (kN e m); valores a 12 % de umidade.
/// </summary>
/// <param name="Name">Classe, por exemplo "D30".</param>
/// <param name="Fc0k">Resistência característica à compressão paralela às fibras.</param>
/// <param name="Fv0k">Resistência característica ao cisalhamento paralelo às fibras.</param>
/// <param name="E0Mean">Módulo de elasticidade médio paralelo às fibras.</param>
/// <param name="Density">Densidade a 12 % de umidade, em kg/m³.</param>
/// <param name="GMean">Módulo de elasticidade transversal médio da tabela (Tabela 3); nulo nas classes da Tabela 2.</param>
public sealed record TimberClass(string Name, double Fc0k, double Fv0k, double E0Mean, double Density, double? GMean = null)
{
    /// <summary>
    /// Módulo de elasticidade transversal médio: o G_m da Tabela 3 nas coníferas e, nas folhosas da Tabela 2,
    /// G_med = E0,med/16 (ABNT NBR 7190-1:2022, 5.8.7).
    /// </summary>
    public double ShearModulus => GMean ?? E0Mean / 16;

    /// <summary>Peso específico: densidade a 12 % vezes g = 9,80665 m/s², em kN/m³.</summary>
    public double UnitWeight => Density * 9.80665 / 1000;

    public override string ToString() => Name;
}

/// <summary>
/// Classes de resistência das folhosas (dicotiledôneas) de florestas nativas, ABNT NBR 7190-1:2022, definidas em
/// ensaios de corpos de prova isentos de defeitos. Valores conferidos em duas reproduções da tabela da norma
/// (Pinto e Trindade, UFMS, 2024, Quadro 1; Borges e Trindade, UFMS, 2024, Tabela 5) e na própria norma (Tabela 2).
/// As coníferas C14 a C50 vêm da Tabela 3 (classes definidas em ensaios de peças estruturais): fc,0,k, fv,k, E0,m e
/// a densidade média ρm, a 12 % de umidade.
/// </summary>
public static class TimberClasses
{
    private const double MPa = SteelGrade.MPa;

    public static TimberClass D20 { get; } = new("D20", 20 * MPa, 4 * MPa, 10_000 * MPa, 500);
    public static TimberClass D30 { get; } = new("D30", 30 * MPa, 5 * MPa, 12_000 * MPa, 625);
    public static TimberClass D40 { get; } = new("D40", 40 * MPa, 6 * MPa, 14_500 * MPa, 750);
    public static TimberClass D50 { get; } = new("D50", 50 * MPa, 7 * MPa, 16_500 * MPa, 850);
    public static TimberClass D60 { get; } = new("D60", 60 * MPa, 8 * MPa, 19_500 * MPa, 1000);

    public static TimberClass C14 { get; } = new("C14", 16 * MPa, 3 * MPa, 7_000 * MPa, 350, 400 * MPa);
    public static TimberClass C16 { get; } = new("C16", 17 * MPa, 3.2 * MPa, 8_000 * MPa, 370, 500 * MPa);
    public static TimberClass C18 { get; } = new("C18", 18 * MPa, 3.4 * MPa, 9_000 * MPa, 380, 600 * MPa);
    public static TimberClass C20 { get; } = new("C20", 19 * MPa, 3.6 * MPa, 9_500 * MPa, 390, 600 * MPa);
    public static TimberClass C22 { get; } = new("C22", 20 * MPa, 3.8 * MPa, 10_000 * MPa, 410, 600 * MPa);
    public static TimberClass C24 { get; } = new("C24", 21 * MPa, 4 * MPa, 11_000 * MPa, 420, 700 * MPa);
    public static TimberClass C27 { get; } = new("C27", 22 * MPa, 4 * MPa, 12_000 * MPa, 450, 700 * MPa);
    public static TimberClass C30 { get; } = new("C30", 23 * MPa, 4 * MPa, 12_000 * MPa, 460, 800 * MPa);
    public static TimberClass C35 { get; } = new("C35", 25 * MPa, 4 * MPa, 13_000 * MPa, 480, 800 * MPa);
    public static TimberClass C40 { get; } = new("C40", 26 * MPa, 4 * MPa, 14_000 * MPa, 500, 900 * MPa);
    public static TimberClass C45 { get; } = new("C45", 27 * MPa, 4 * MPa, 15_000 * MPa, 520, 900 * MPa);
    public static TimberClass C50 { get; } = new("C50", 29 * MPa, 4 * MPa, 16_000 * MPa, 550, 1000 * MPa);

    /// <summary>Todas as classes: folhosas e depois coníferas, cada grupo da menor para a maior.</summary>
    public static IReadOnlyList<TimberClass> All { get; } =
        [D20, D30, D40, D50, D60, C14, C16, C18, C20, C22, C24, C27, C30, C35, C40, C45, C50];

    /// <summary>Classe pelo nome (sem diferença de maiúsculas), ou nulo.</summary>
    public static TimberClass? Find(string name) => All.FirstOrDefault(c => string.Equals(c.Name, name.Trim(), StringComparison.OrdinalIgnoreCase));
}
