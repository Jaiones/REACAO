namespace Reacao.Core.Model;

/// <summary>Barras longitudinais adotadas: quantidade e diâmetro (m).</summary>
public sealed record BarSet(int Count, double Diameter);

/// <summary>Estribos adotados: diâmetro e espaçamento (m) e número de ramos.</summary>
public sealed record StirrupSet(double Diameter, double Spacing, int Legs = 2);

/// <summary>
/// Armaduras editadas de uma barra de concreto (formato 26, ADR 0250). Nulo = escolha automática do dimensionamento;
/// barra sem entrada fica toda automática. Viga: <see cref="Bottom"/>, <see cref="Top"/> e <see cref="Stirrups"/>;
/// pilar: <see cref="Longitudinal"/> e <see cref="Stirrups"/>.
/// </summary>
public sealed record MemberReinforcement(int Member)
{
    /// <summary>Armadura inferior (viga).</summary>
    public BarSet? Bottom { get; init; }

    /// <summary>Armadura superior (viga).</summary>
    public BarSet? Top { get; init; }

    /// <summary>Estribos.</summary>
    public StirrupSet? Stirrups { get; init; }

    /// <summary>Barras do pilar, distribuídas no contorno.</summary>
    public BarSet? Longitudinal { get; init; }

    /// <summary>Confere os valores; devolve os problemas (vazio quando está certo).</summary>
    public IReadOnlyList<string> Validate()
    {
        var errors = new List<string>();
        foreach (var (bars, name) in new[] { (Bottom, "inferior"), (Top, "superior"), (Longitudinal, "longitudinal") })
        {
            if (bars is not null && (bars.Count < 1 || !(bars.Diameter > 0) || double.IsInfinity(bars.Diameter)))
                errors.Add($"Armadura da barra {Member}: a {name} precisa de quantidade e diâmetro positivos.");
        }

        if (Stirrups is { } s && (!(s.Diameter > 0) || !(s.Spacing > 0) || double.IsInfinity(s.Spacing) || double.IsInfinity(s.Diameter) || s.Legs < 2))
            errors.Add($"Armadura da barra {Member}: estribo precisa de diâmetro e espaçamento positivos e ao menos dois ramos.");
        return errors;
    }
}

/// <summary>Malha de uma face da laje numa direção: diâmetro e espaçamento (m).</summary>
public sealed record SlabBars(double Diameter, double Spacing);

/// <summary>
/// Armaduras adotadas de uma laje (formato 34, ADR 0258), por face e direção, nos eixos locais x e y da placa. Nulo =
/// escolha automática do dimensionamento; placa sem entrada fica toda automática.
/// </summary>
public sealed record SlabReinforcement(int Plate)
{
    /// <summary>Armadura inferior na direção x local.</summary>
    public SlabBars? BottomX { get; init; }

    /// <summary>Armadura inferior na direção y local.</summary>
    public SlabBars? BottomY { get; init; }

    /// <summary>Armadura superior na direção x local.</summary>
    public SlabBars? TopX { get; init; }

    /// <summary>Armadura superior na direção y local.</summary>
    public SlabBars? TopY { get; init; }

    /// <summary>Confere os valores; devolve os problemas (vazio quando está certo).</summary>
    public IReadOnlyList<string> Validate()
    {
        var errors = new List<string>();
        foreach (var (bars, name) in new[] { (BottomX, "inferior em x"), (BottomY, "inferior em y"), (TopX, "superior em x"), (TopY, "superior em y") })
        {
            if (bars is not null && (!(bars.Diameter > 0) || !(bars.Spacing > 0) || double.IsInfinity(bars.Diameter) || double.IsInfinity(bars.Spacing)))
                errors.Add($"Armadura da placa {Plate}: a {name} precisa de diâmetro e espaçamento positivos.");
        }

        return errors;
    }
}
