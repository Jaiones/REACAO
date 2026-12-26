namespace Reacao.Codes.Concrete.Detailing;

/// <summary>Camada de armadura de laje: barras de diâmetro φ (m) a cada s (m).</summary>
public sealed record SlabLayer(double Diameter, double Spacing)
{
    /// <summary>Área por metro de largura, m²/m.</summary>
    public double AreaPerMeter => Math.PI * Diameter * Diameter / 4 / Spacing;

    public override string ToString() => $"φ {Diameter * 1000:0.#} c/ {Spacing * 100:0.#}";
}

/// <summary>
/// Detalhamento de lajes maciças (seção 20.1 da ABNT NBR 6118:2023): escolha de φ e espaçamento para a área por metro,
/// verificações (φ ≤ h/8, espaçamento da principal e da secundária, secundária ≥ 20 % da principal) e lista de ferros
/// da malha do painel.
/// </summary>
public static class SlabDetailing
{
    /// <summary>Bitolas usuais de laje (CA-60 e CA-50), m.</summary>
    public static IReadOnlyList<double> Standard { get; } = [0.005, 0.0063, 0.008, 0.010, 0.0125, 0.016];

    /// <summary>Espaçamento de execução padrão das lajes: cm inteiros, de 10 cm para cima.</summary>
    public static SpacingRule Practice { get; } = new(Min: 0.10);

    /// <summary>Prolongamento da armadura positiva além do eixo teórico do apoio, m (20.1).</summary>
    public const double SupportExtension = 0.04;

    /// <summary>Espaçamento máximo (20.1): principal min(2h, 20 cm), ou 15φ com φ ≥ 20 mm; secundária 33 cm.</summary>
    public static double MaxSpacing(double h, double diameter, bool main) =>
        !main ? 0.33 : diameter >= 0.020 - 1e-9 ? 15 * diameter : Math.Min(2 * h, 0.20);

    /// <summary>
    /// A menor bitola com φ ≤ h/8 cujo espaçamento (no múltiplo, até o máximo de 20.1) fica no mínimo de <paramref name="spacing"/>;
    /// nulo quando nenhuma serve.
    /// </summary>
    /// <param name="required">Área necessária, m²/m (as mínimas de 19.3.3.2 já incluídas por quem chama).</param>
    /// <param name="spacing">Espaçamento de execução (prática de projeto, não é da norma); nulo = cm inteiros, de 10 cm para cima.</param>
    public static SlabLayer? Choose(double required, double h, bool main, IReadOnlyList<double>? diameters = null, SpacingRule? spacing = null)
    {
        if (!(required >= 0 && h > 0)) throw new ArgumentException("Exige área não negativa e espessura positiva.");
        spacing ??= Practice;
        foreach (var phi in (diameters ?? Standard).Order())
        {
            if (phi > h / 8 + 1e-9) break;
            var area = Math.PI * phi * phi / 4;
            var s = MaxSpacing(h, phi, main);
            s = spacing.Preferred(required > 0 ? Math.Min(s, area / required) : s);
            if (s >= spacing.Min - 1e-9) return new SlabLayer(phi, s);
        }

        return null;
    }

    /// <summary>Verificações de uma camada adotada; <paramref name="mainArea"/> (m²/m) só para a secundária.</summary>
    public static IReadOnlyList<DetailingCheck> Check(double h, double required, SlabLayer layer, bool main, double mainArea = 0)
    {
        var list = new List<DetailingCheck>
        {
            new("AS_LAJE", "Armadura adotada cobre a necessária", "17.3.5.2 e 19.3.3.2", required * 1e4, layer.AreaPerMeter * 1e4, "cm²/m",
                layer.AreaPerMeter >= required - 1e-12),
            new("DIAMETRO_LAJE", "φ ≤ h/8", "20.1", h / 8, layer.Diameter, "m", layer.Diameter <= h / 8 + 1e-9),
            new("ESPACAMENTO_LAJE", main ? "Espaçamento da principal ≤ 2h e 20 cm (15φ com φ ≥ 20 mm)" : "Espaçamento da secundária ≤ 33 cm",
                "20.1", MaxSpacing(h, layer.Diameter, main), layer.Spacing, "m", layer.Spacing <= MaxSpacing(h, layer.Diameter, main) + 1e-9),
        };
        if (!main)
            list.Add(new("SECUNDARIA_LAJE", "Secundária ≥ 20 % da principal", "20.1", 0.2 * mainArea * 1e4, layer.AreaPerMeter * 1e4, "cm²/m",
                layer.AreaPerMeter >= 0.2 * mainArea - 1e-12));
        return list;
    }

    /// <summary>
    /// Lista de ferros do painel lx × ly (vãos entre eixos dos apoios, m). Barras em x correm ao longo de lx e se repetem
    /// em ly; positivas com 4 cm além de cada eixo (20.1). Marcas N1… na ordem inferior x, inferior y, superior x, superior y.
    /// </summary>
    public static IReadOnlyList<BarMark> Schedule(double lx, double ly, SlabLayer? bottomX, SlabLayer? bottomY,
        SlabLayer? topX = null, SlabLayer? topY = null)
    {
        if (!(lx > 0 && ly > 0)) throw new ArgumentException("Exige vãos positivos.");
        var marks = new List<BarMark>();
        void Add(SlabLayer? layer, double along, double across, double extension)
        {
            if (layer is null) return;
            marks.Add(new BarMark($"N{marks.Count + 1}", layer.Diameter, (int)Math.Floor(across / layer.Spacing + 1e-9) + 1, along + 2 * extension));
        }

        Add(bottomX, lx, ly, SupportExtension);
        Add(bottomY, ly, lx, SupportExtension);
        // shortcut: superior como malha corrida no painel (balanço, ou laje sem vizinhas); negativos sobre os apoios
        // com comprimento pelo diagrama ficam para quando a tela souber a continuidade das bordas.
        Add(topX, lx, ly, 0);
        Add(topY, ly, lx, 0);
        return marks;
    }
}
