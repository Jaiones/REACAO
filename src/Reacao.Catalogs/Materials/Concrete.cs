namespace Reacao.Catalogs.Materials;

/// <summary>Agregado graúdo, que define o parâmetro αE do módulo de elasticidade (ABNT NBR 6118:2023, item 8.2.8).</summary>
public enum AggregateType
{
    /// <summary>Basalto e diabásio: αE = 1,2.</summary>
    BasaltDiabase,

    /// <summary>Granito e gnaisse: αE = 1,0.</summary>
    GraniteGneiss,

    /// <summary>Calcário: αE = 0,9.</summary>
    Limestone,

    /// <summary>Arenito: αE = 0,7.</summary>
    Sandstone,
}

/// <summary>
/// Concreto estrutural de massa específica normal, classes C20 a C90, com as propriedades
/// estimadas pela ABNT NBR 6118 na falta de ensaios. Tensões e módulos em kN/m²
/// (1 MPa = 1000 kN/m²) e peso específico em kN/m³.
/// <para>
/// Itens conferidos na edição de 2023: 8.2.2 (massa específica), 8.2.3 (dilatação térmica), 8.2.5
/// (tração), 8.2.8 (módulo de elasticidade) e 8.2.9 (Poisson e módulo transversal). As expressões do
/// módulo são as mesmas de 2014; a de tração mudou para concretos acima de C50.
/// </para>
/// </summary>
public sealed record Concrete
{
    private const double MPa = 1000.0;

    private Concrete(double fckMPa, AggregateType aggregate, bool reinforced)
    {
        FckMPa = fckMPa;
        Aggregate = aggregate;
        IsReinforced = reinforced;
    }

    /// <summary>
    /// Cria o concreto pela resistência característica à compressão em MPa (20 a 90).
    /// </summary>
    /// <param name="fckMPa">fck em MPa. Ex.: 30 para a classe C30.</param>
    /// <param name="aggregate">Agregado graúdo. O padrão é granito ou gnaisse (αE = 1,0).</param>
    /// <param name="reinforced">Concreto armado (25 kN/m³) ou simples (24 kN/m³).</param>
    public static Concrete FromFck(double fckMPa, AggregateType aggregate = AggregateType.GraniteGneiss, bool reinforced = true)
    {
        if (!(fckMPa >= 20 && fckMPa <= 90))
            throw new ArgumentOutOfRangeException(nameof(fckMPa), fckMPa,
                "A NBR 6118 cobre concretos estruturais de C20 a C90.");
        return new Concrete(fckMPa, aggregate, reinforced);
    }

    /// <summary>fck em MPa, como na designação da classe.</summary>
    public double FckMPa { get; }

    public AggregateType Aggregate { get; }

    public bool IsReinforced { get; }

    /// <summary>Designação da classe, por exemplo "C30".</summary>
    public string Name => $"C{FckMPa:0.##}";

    /// <summary>Resistência característica à compressão fck.</summary>
    public double Fck => FckMPa * MPa;

    /// <summary>Parâmetro αE do agregado (NBR 6118:2023, item 8.2.8).</summary>
    public double AlphaE => Aggregate switch
    {
        AggregateType.BasaltDiabase => 1.2,
        AggregateType.GraniteGneiss => 1.0,
        AggregateType.Limestone => 0.9,
        AggregateType.Sandstone => 0.7,
        _ => throw new InvalidOperationException("Agregado desconhecido."),
    };

    /// <summary>
    /// Módulo de elasticidade tangente inicial Eci (NBR 6118:2023, item 8.2.8):
    /// αE·5600·√fck para fck de 20 a 50 MPa e 21 500·αE·(fck/10 + 1,25)^(1/3) para fck de 55 a 90 MPa.
    /// </summary>
    public double InitialTangentModulus => MPa * (FckMPa <= 50
        ? AlphaE * 5600 * Math.Sqrt(FckMPa)
        : 21_500 * AlphaE * Math.Cbrt(FckMPa / 10 + 1.25));

    /// <summary>Fator αi = 0,8 + 0,2·fck/80, limitado a 1,0 (NBR 6118:2023, item 8.2.8).</summary>
    public double AlphaI => Math.Min(1.0, 0.8 + 0.2 * FckMPa / 80);

    /// <summary>Módulo de elasticidade secante Ecs = αi·Eci (NBR 6118:2023, item 8.2.8). É o usado na análise elástica.</summary>
    public double SecantModulus => AlphaI * InitialTangentModulus;

    /// <summary>Coeficiente de Poisson ν = 0,2 (NBR 6118:2023, item 8.2.9).</summary>
    public double PoissonRatio => 0.2;

    /// <summary>Módulo de elasticidade transversal Gc = Ecs/2,4 (NBR 6118:2023, item 8.2.9).</summary>
    public double ShearModulus => SecantModulus / 2.4;

    /// <summary>
    /// Resistência média à tração fct,m (NBR 6118:2023, item 8.2.5): 0,3·fck^(2/3) para fck até 50 MPa
    /// e 2,12·ln[1 + 0,1·(fck + 8)] acima disso. A edição de 2014 usava 2,12·ln(1 + 0,11·fck) no
    /// segundo grupo.
    /// </summary>
    public double MeanTensileStrength => MPa * (FckMPa <= 50
        ? 0.3 * Math.Pow(FckMPa, 2.0 / 3)
        : 2.12 * Math.Log(1 + 0.1 * (FckMPa + 8)));

    /// <summary>Coeficiente de dilatação térmica, 10⁻⁵ por °C (NBR 6118:2023, item 8.2.3).</summary>
    public double ThermalExpansion => 1e-5;

    /// <summary>Peso específico: 25 kN/m³ para concreto armado e 24 kN/m³ para concreto simples (NBR 6118:2023, item 8.2.2).</summary>
    public double UnitWeight => IsReinforced ? 25.0 : 24.0;

    public override string ToString() => Name;
}
