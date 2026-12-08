using System.Globalization;

namespace Reacao.Editor.Scene;

/// <summary>Unidade de força para a tela.</summary>
public enum ForceUnit
{
    KiloNewton,
    TonneForce,
    KilogramForce,
}

/// <summary>Unidade de comprimento para a tela (cotas e trechos).</summary>
public enum LengthUnit
{
    Meter,
    Centimeter,
    Millimeter,
}

/// <summary>Grandeza a mostrar.</summary>
public enum Quantity
{
    Force,
    Moment,
    ForcePerLength,
    Length,
    Displacement,
}

/// <summary>
/// Unidades de exibição escolhidas pelo usuário (item 9 da avaliação). O núcleo continua em kN e m (CLAUDE.md,
/// decisões fixas): isto só converte o que a tela mostra. 1 tf = 9,80665 kN e 1 kgf = 9,80665·10⁻³ kN (definição da
/// força-quilograma, gravidade padrão).
/// </summary>
public sealed record DisplayUnits(ForceUnit Force = ForceUnit.KiloNewton, LengthUnit Length = LengthUnit.Meter,
    LengthUnit Displacement = LengthUnit.Millimeter)
{
    public static DisplayUnits Default { get; } = new();

    /// <summary>Gravidade padrão (CGPM, 1901), para tf e kgf.</summary>
    public const double StandardGravity = 9.80665;

    private double ForceFactor => Force switch
    {
        ForceUnit.TonneForce => 1 / StandardGravity,
        ForceUnit.KilogramForce => 1000 / StandardGravity,
        _ => 1,
    };

    private static double LengthFactor(LengthUnit u) => u switch
    {
        LengthUnit.Centimeter => 100,
        LengthUnit.Millimeter => 1000,
        _ => 1,
    };

    public string ForceSymbol => Force switch
    {
        ForceUnit.TonneForce => "tf",
        ForceUnit.KilogramForce => "kgf",
        _ => "kN",
    };

    public string LengthSymbol => Symbol(Length);

    public static string Symbol(LengthUnit u) => u switch
    {
        LengthUnit.Centimeter => "cm",
        LengthUnit.Millimeter => "mm",
        _ => "m",
    };

    /// <summary>Converte do núcleo (kN, kN·m, kN/m, m) para a unidade da tela.</summary>
    /// <summary>Metros por unidade de comprimento de exibição (o que se digita nas caixas de coordenadas).</summary>
    public double MetersPerUnit => 1 / LengthFactor(Length);

    /// <summary>Volta do valor na unidade de exibição para kN e m (o que se digita nas caixas de entrada).</summary>
    public double ToBase(double value, Quantity q) => value / Convert(1, q);

    public double Convert(double value, Quantity q) => q switch
    {
        Quantity.Force => value * ForceFactor,
        Quantity.Moment => value * ForceFactor * LengthFactor(Length),
        Quantity.ForcePerLength => value * ForceFactor / LengthFactor(Length),
        Quantity.Length => value * LengthFactor(Length),
        _ => value * LengthFactor(Displacement),
    };

    public string Unit(Quantity q) => q switch
    {
        Quantity.Force => ForceSymbol,
        Quantity.Moment => $"{ForceSymbol}·{LengthSymbol}",
        Quantity.ForcePerLength => $"{ForceSymbol}/{LengthSymbol}",
        Quantity.Length => LengthSymbol,
        _ => Symbol(Displacement),
    };

    /// <summary>Valor convertido com a unidade ("12,5 tf·m").</summary>
    public string Format(double value, Quantity q, CultureInfo culture, string format = "0.##") =>
        Convert(value, q).ToString(format, culture) + " " + Unit(q);

    /// <summary>Resumo para a barra de status ("tf · m · °C").</summary>
    public string Summary => $"{ForceSymbol} · {LengthSymbol} · °C";
}
