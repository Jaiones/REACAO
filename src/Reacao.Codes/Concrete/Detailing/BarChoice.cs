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
/// Escolha de bitolas para uma área de aço (a "As adotada"): com pelo menos duas barras e preferindo uma camada, a menor área que
/// cobre a necessária e, até 5 % acima dela, menos barras. Espaçamento livre horizontal mínimo de 18.3.2.2 da ABNT NBR 6118:2023: o maior entre
/// 20 mm, φ e 1,2 vez o diâmetro máximo do agregado.
/// </summary>
public static class BarChoice
{
    /// <summary>Bitolas comerciais de CA-50 usuais em vigas e pilares, m.</summary>
    public static IReadOnlyList<double> Standard { get; } = [0.008, 0.010, 0.0125, 0.016, 0.020, 0.025, 0.032];

    // Aço a mais que se aceita na face da viga para ter menos barras.
    private const double FewerBarsWorth = 1.05;

    /// <param name="area">Área necessária, m².</param>
    /// <param name="width">Largura da peça onde ficam as barras, m.</param>
    /// <param name="cover">Cobrimento nominal, m.</param>
    /// <param name="stirrup">Diâmetro do estribo, m.</param>
    /// <param name="aggregate">Diâmetro máximo do agregado, m (brita 1: 19 mm).</param>
    /// <param name="maxLayers">Camadas preferidas: passa delas só quando nenhuma bitola cabe; nulo = 2.</param>
    /// <param name="fewest">Menos barras, mais grossas, em vez da menor área (<see cref="ConcreteCriteriaKeys.BeamFewestBars"/>).</param>
    /// <param name="vibrator">Folga livre para o vibrador no meio da largura, m (<see cref="PerLayer"/>).</param>
    public static ChosenBars ForArea(double area, double width, double cover, double stirrup = 0.005, double aggregate = 0.019,
        IReadOnlyList<double>? diameters = null, int? maxLayers = null, bool fewest = false, double vibrator = 0)
    {
        if (!(area >= 0 && width > 0 && cover >= 0 && stirrup >= 0 && aggregate > 0)) throw new ArgumentException("Exige área, largura, cobrimento e agregado válidos.");
        var free = width - 2 * (cover + stirrup);
        var choices = new List<ChosenBars>();
        foreach (var phi in diameters ?? Standard)
        {
            var count = Math.Max(2, (int)Math.Ceiling(area / (Math.PI * phi * phi / 4) - 1e-9));
            var perLayer = PerLayer(free, phi, aggregate, vibrator);
            if (perLayer < 2) continue;
            var choice = new ChosenBars(count, phi, (int)Math.Ceiling((double)count / perLayer));
            choices.Add(choice);
        }

        if (choices.Count == 0) throw new ArgumentException("Nenhuma bitola cabe duas barras na largura.", nameof(width));
        // Uma camada antes de duas; acima das preferidas, menos camadas (cada uma baixa a altura útil).
        var preferred = maxLayers ?? 2;
        var ranked = choices.GroupBy(c => c.Layers <= preferred ? Math.Min(c.Layers, 2) : 1 + c.Layers + preferred).MinBy(g => g.Key)!.ToList();
        // Até 5 % acima da menor área, menos barras: poucas e mais grossas ficam nos cantos do estribo e pedem menos ganchos.
        var most = fewest ? double.PositiveInfinity : ranked.Min(c => c.Area) * FewerBarsWorth + 1e-9;
        return ranked.Where(c => c.Area <= most).OrderBy(c => c.Count).ThenBy(c => c.Area).First();
    }

    /// <summary>
    /// Barras φ que cabem numa camada na largura livre entre os estribos, com o espaçamento livre de 18.3.2.2 e, com
    /// <paramref name="vibrator"/>, uma das folgas ao menos desse tamanho: n·φ + (n − 2)·folga + vibrador ≤ livre. As duas dos
    /// cantos ficam sempre, também onde o vibrador não passa entre elas.
    /// </summary>
    public static int PerLayer(double free, double phi, double aggregate, double vibrator = 0)
    {
        var gap = Math.Max(Math.Max(0.020, phi), 1.2 * aggregate);
        var most = (int)Math.Floor((free + gap) / (phi + gap) + 1e-9);
        return vibrator > gap ? Math.Min(most, Math.Max(2, (int)Math.Floor((free + 2 * gap - vibrator) / (phi + gap) + 1e-9))) : most;
    }

    /// <summary>
    /// Eixo de cada barra da camada, m, a partir do eixo da primeira, com <paramref name="axes"/> entre as dos cantos: divididas
    /// por igual, ou em dois grupos com a folga do vibrador no meio quando a divisão por igual não a deixa. Com o vibrador, a barra
    /// sozinha fica no canto.
    /// </summary>
    public static double Place(int index, int count, double axes, double phi, double vibrator = 0)
    {
        if (count == 1)
            return vibrator > 0 ? 0 : axes / 2;
        if (count == 2 || axes / (count - 1) - phi >= vibrator - 1e-9)
            return axes * index / (count - 1);
        var step = Math.Max(0, axes - vibrator - phi) / (count - 2);
        return index < (count + 1) / 2 ? step * index : axes - step * (count - 1 - index);
    }
}
