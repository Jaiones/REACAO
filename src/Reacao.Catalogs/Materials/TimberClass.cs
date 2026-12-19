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
public sealed record TimberClass(string Name, double Fc0k, double Fv0k, double E0Mean, double Density)
{
    /// <summary>Peso específico: densidade a 12 % vezes g = 9,80665 m/s², em kN/m³.</summary>
    public double UnitWeight => Density * 9.80665 / 1000;

    public override string ToString() => Name;
}

/// <summary>
/// Classes de resistência das folhosas (dicotiledôneas) de florestas nativas, ABNT NBR 7190-1:2022, definidas em
/// ensaios de corpos de prova isentos de defeitos. Valores conferidos em duas reproduções da tabela da norma
/// (Pinto e Trindade, UFMS, 2024, Quadro 1; Borges e Trindade, UFMS, 2024, Tabela 5). shortcut: as classes das
/// coníferas ficam de fora até a norma estar na pasta; acrescentar quando chegar.
/// </summary>
public static class TimberClasses
{
    private const double MPa = SteelGrade.MPa;

    public static TimberClass D20 { get; } = new("D20", 20 * MPa, 4 * MPa, 10_000 * MPa, 500);
    public static TimberClass D30 { get; } = new("D30", 30 * MPa, 5 * MPa, 12_000 * MPa, 625);
    public static TimberClass D40 { get; } = new("D40", 40 * MPa, 6 * MPa, 14_500 * MPa, 750);
    public static TimberClass D50 { get; } = new("D50", 50 * MPa, 7 * MPa, 16_500 * MPa, 850);
    public static TimberClass D60 { get; } = new("D60", 60 * MPa, 8 * MPa, 19_500 * MPa, 1000);

    /// <summary>Todas as classes, da menor para a maior.</summary>
    public static IReadOnlyList<TimberClass> All { get; } = [D20, D30, D40, D50, D60];

    /// <summary>Classe pelo nome (sem diferença de maiúsculas), ou nulo.</summary>
    public static TimberClass? Find(string name) => All.FirstOrDefault(c => string.Equals(c.Name, name.Trim(), StringComparison.OrdinalIgnoreCase));
}
