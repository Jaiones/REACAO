namespace Reacao.Codes.Concrete.Detailing;

/// <summary>Barras escolhidas para uma área: n barras de diâmetro φ (m) em camadas.</summary>
/// <param name="Count">Número de barras.</param>
/// <param name="Diameter">Diâmetro, m.</param>
/// <param name="Layers">Camadas necessárias com o espaçamento livre mínimo.</param>
public sealed record ChosenBars(int Count, double Diameter, int Layers)
{
    /// <summary>Área adotada, m².</summary>
    public double Area => Count * Math.PI * Diameter * Diameter / 4;

    public override string ToString() => $"{Count} φ {Diameter * 1000:0.#}";
}

/// <summary>
/// Escolha de bitolas para uma área de aço (a "As adotada"): a menor área que cobre a necessária com pelo menos duas
/// barras, preferindo uma camada. Espaçamento livre horizontal mínimo de 18.3.2.2 da ABNT NBR 6118:2023: o maior entre
/// 20 mm, φ e 1,2 vez o diâmetro máximo do agregado.
/// </summary>
public static class BarChoice
{
    /// <summary>Bitolas comerciais de CA-50 usuais em vigas e pilares, m.</summary>
    public static IReadOnlyList<double> Standard { get; } = [0.008, 0.010, 0.0125, 0.016, 0.020, 0.025, 0.032];

    /// <param name="area">Área necessária, m².</param>
    /// <param name="width">Largura da peça onde ficam as barras, m.</param>
    /// <param name="cover">Cobrimento nominal, m.</param>
    /// <param name="stirrup">Diâmetro do estribo, m.</param>
    /// <param name="aggregate">Diâmetro máximo do agregado, m (brita 1: 19 mm).</param>
    /// <param name="maxLayers">Camadas preferidas: passa delas só quando nenhuma bitola cabe; nulo = 2.</param>
    /// <param name="fewest">Menos barras, mais grossas, em vez da menor área (<see cref="ConcreteCriteriaKeys.BeamFewestBars"/>).</param>
    public static ChosenBars ForArea(double area, double width, double cover, double stirrup = 0.005, double aggregate = 0.019,
        IReadOnlyList<double>? diameters = null, int? maxLayers = null, bool fewest = false)
    {
        if (!(area >= 0 && width > 0 && cover >= 0 && stirrup >= 0 && aggregate > 0)) throw new ArgumentException("Exige área, largura, cobrimento e agregado válidos.");
        var free = width - 2 * (cover + stirrup);
        ChosenBars? best = null;
        foreach (var phi in diameters ?? Standard)
        {
            var count = Math.Max(2, (int)Math.Ceiling(area / (Math.PI * phi * phi / 4) - 1e-9));
            var gap = Math.Max(Math.Max(0.020, phi), 1.2 * aggregate);
            var perLayer = (int)Math.Floor((free + gap) / (phi + gap) + 1e-9);
            if (perLayer < 2) continue;
            var choice = new ChosenBars(count, phi, (int)Math.Ceiling((double)count / perLayer));
            if (best is null || Better(choice, best, maxLayers ?? 2, fewest)) best = choice;
        }

        return best ?? throw new ArgumentException("Nenhuma bitola cabe duas barras na largura.", nameof(width));
    }

    // Uma camada antes de duas; depois a menor área (sobra menor) e, por fim, menos barras; com fewest, estas duas trocam.
    private static bool Better(ChosenBars a, ChosenBars b, int maxLayers, bool fewest) =>
        (a.Layers <= maxLayers) != (b.Layers <= maxLayers) ? a.Layers <= maxLayers
        : (a.Layers == 1) != (b.Layers == 1) ? a.Layers == 1
        : fewest && a.Count != b.Count ? a.Count < b.Count
        : Math.Abs(a.Area - b.Area) > 1e-9 ? a.Area < b.Area
        : a.Count < b.Count;
}
