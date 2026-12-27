namespace Reacao.Codes.Concrete.Fire;

/// <summary>Como a laje trabalha, para escolher a tabela do método tabular.</summary>
public enum FireSlab { TwoWay, OneWay, Continuous, Flat }

/// <summary>Tabela das nervuras: em duas direções apoiadas ou contínuas, e em uma direção.</summary>
public enum FireRib { TwoWay, TwoWayContinuous, OneWay }

/// <summary>Resistência ao fogo do pilar pelo método analítico: as parcelas e o tempo em minutos.</summary>
/// <param name="OutOfRange">Limite do método que o pilar não cumpre; nulo dentro dele.</param>
public sealed record ColumnFire(double Rmu, double Ra, double Rl, double Rb, double Rn, double Minutes, string? OutOfRange);

/// <summary>
/// Situação de incêndio (ABNT NBR 15200:2012): método tabular (8.2) para vigas e lajes e método analítico (8.3) para pilares
/// com mais de uma face exposta. Dimensões em m, tempos em minutos; c1 é a distância do eixo da barra à face exposta.
/// As tabelas vieram de duas fontes públicas que citam a norma e concordam entre si: Camila (UFMG, 2022, tabelas 4 a 12,
/// p. 30 a 34; repositorio.ufmg.br/handle/1843/48512) e Silva (UniCEUB, 2018, quadros 8 a 15).
/// shortcut: a edição de 2024 não foi conferida; trocar as tabelas quando o texto dela estiver à mão.
/// </summary>
public static class FireDesign
{
    /// <summary>Tempos exigidos das tabelas, min.</summary>
    public static IReadOnlyList<int> Times { get; } = [30, 60, 90, 120, 180];

    // Pares largura mínima/c1 em mm, uma linha por tempo.
    private static readonly (double B, double C)[][] SimpleBeam =
    [
        [(80, 25), (120, 20), (160, 15), (190, 15)],
        [(120, 40), (160, 35), (190, 30), (300, 25)],
        [(140, 60), (190, 45), (300, 40), (400, 35)],
        [(190, 68), (240, 60), (300, 55), (500, 50)],
        [(240, 80), (300, 70), (400, 65), (600, 60)],
    ];

    private static readonly (double B, double C)[][] ContinuousBeam =
    [
        [(80, 15), (160, 12)],
        [(120, 25), (190, 12)],
        [(140, 37), (250, 25)],
        [(190, 45), (300, 35), (450, 35), (500, 30)],
        [(240, 60), (400, 50), (550, 50), (600, 40)],
    ];

    private static readonly (double B, double C)[][] TwoWayRib =
    [
        [(80, 15)],
        [(100, 35), (120, 25), (190, 15)],
        [(120, 45), (160, 40), (250, 30)],
        [(160, 60), (190, 55), (300, 40)],
        [(220, 75), (260, 70), (410, 60)],
    ];

    private static readonly (double B, double C)[][] ContinuousRib =
    [
        [(80, 10)],
        [(100, 25), (120, 15), (190, 10)],
        [(120, 35), (160, 25), (250, 15)],
        [(160, 45), (190, 40), (300, 30)],
        [(310, 60), (600, 50)],
    ];

    // Em 120 min uma fonte traz 160/55 e a outra 160/65: vale a maior.
    private static readonly (double B, double C)[][] OneWayRib =
    [
        [(80, 25), (100, 20)],
        [(100, 45), (120, 40)],
        [(130, 60), (150, 50)],
        [(160, 65), (220, 50)],
        [(220, 80)],
    ];

    private static readonly double[] SlabHeight = [60, 80, 100, 120, 150];
    private static readonly double[] FlatHeight = [150, 180, 200, 200, 200];
    private static readonly double[] TwoWaySquare = [10, 10, 15, 20, 30]; // ly/lx ≤ 1,5; o mesmo da laje contínua
    private static readonly double[] TwoWayLong = [10, 15, 20, 25, 40];   // até 2
    private static readonly double[] OneWayC1 = [10, 20, 30, 40, 55];
    private static readonly double[] FlatC1 = [10, 15, 25, 35, 45];

    private static int Row(int minutes) =>
        Times.ToList().IndexOf(minutes) is >= 0 and var i ? i : throw new ArgumentOutOfRangeException(nameof(minutes), "O tempo exigido deve ser 30, 60, 90, 120 ou 180 min.");

    // Interpolação linear entre as larguras da linha; abaixo da primeira, o c1 dela (e a largura mínima reprova).
    private static (double Width, double C1) At((double B, double C)[] row, double b)
    {
        var mm = Math.Round(b * 1000, 3);
        var c = mm <= row[0].B ? row[0].C : row[^1].C;
        for (var i = 1; i < row.Length; i++)
            if (mm > row[i - 1].B && mm <= row[i].B)
                c = row[i - 1].C + (row[i].C - row[i - 1].C) * (mm - row[i - 1].B) / (row[i].B - row[i - 1].B);
        return (row[0].B / 1000, c / 1000);
    }

    /// <summary>
    /// Largura mínima e c1 exigido da viga aquecida em três faces. Com uma só camada de barras e largura até a da combinação
    /// indicada na tabela (a terceira nas biapoiadas, a segunda nas contínuas), a barra de canto pede mais 10 mm.
    /// <paramref name="steelRatio"/> é As,calc/As,ef (de 0,7 a 1): alivia c1 em 24,5 − 35·0,7·As,calc/As,ef mm.
    /// </summary>
    public static (double Width, double C1) Beam(int minutes, double b, bool continuous, bool singleLayer, double steelRatio = 1)
    {
        var row = (continuous ? ContinuousBeam : SimpleBeam)[Row(minutes)];
        var (width, c1) = At(row, b);
        if (singleLayer && b * 1000 <= row[continuous ? 1 : 2].B + 1e-6)
            c1 += 0.010;
        return (width, c1 - (24.5 - 35 * 0.7 * Math.Clamp(steelRatio, 0.7, 1)) / 1000);
    }

    /// <summary>Altura mínima (função corta-fogo) e c1 da laje maciça; <paramref name="ratio"/> é ly/lx.</summary>
    public static (double Height, double C1) Slab(int minutes, FireSlab kind, double ratio)
    {
        var i = Row(minutes);
        var c = kind switch
        {
            FireSlab.Flat => FlatC1,
            FireSlab.OneWay => OneWayC1,
            FireSlab.Continuous => TwoWaySquare,
            _ => ratio <= 1.5 + 1e-9 ? TwoWaySquare : ratio <= 2 + 1e-9 ? TwoWayLong : OneWayC1,
        };
        return ((kind == FireSlab.Flat ? FlatHeight : SlabHeight)[i] / 1000, c[i] / 1000);
    }

    /// <summary>Largura mínima e c1 da nervura, e a altura mínima da capa.</summary>
    public static (double Width, double C1, double Topping) Rib(int minutes, FireRib kind, double b)
    {
        var i = Row(minutes);
        var (width, c1) = At((kind switch { FireRib.TwoWay => TwoWayRib, FireRib.TwoWayContinuous => ContinuousRib, _ => OneWayRib })[i], b);
        return (width, c1, SlabHeight[i] / 1000);
    }

    /// <summary>
    /// Tempo de resistência do pilar com mais de uma face exposta (8.3): TRF = 120·[(Rμ + Ra + Rl + Rb + Rn)/120]^1,8.
    /// </summary>
    /// <param name="mu">μfi = NSd,fi/NRd, com NRd na situação normal.</param>
    /// <param name="c1">Do eixo da barra longitudinal à face, m.</param>
    /// <param name="le">Comprimento equivalente em incêndio, m; abaixo de 2 m vale 2.</param>
    /// <param name="ac">Área da seção, m².</param>
    /// <param name="b">Menor lado, m.</param>
    /// <param name="h">Maior lado, m.</param>
    /// <param name="bars">Número de barras longitudinais.</param>
    /// <param name="steel">Área de aço, m².</param>
    /// <param name="eccentricity">Excentricidade de 1ª ordem em incêndio, m.</param>
    public static ColumnFire Column(double mu, double c1, double le, double ac, double b, double h, int bars, double steel, double eccentricity)
    {
        var width = (h <= 1.5 * b + 1e-9 ? 2 * ac / (b + h) : 1.2 * b) * 1000;
        var (rMu, ra, rl) = (83 * (1 - mu), 1.6 * (Math.Min(c1 * 1000, 80) - 30), 9.6 * (5 - Math.Max(le, 2)));
        var (rb, rn) = (0.09 * Math.Min(width, 450), bars > 4 ? 12 : 0);
        var pt = System.Globalization.CultureInfo.GetCultureInfo("pt-BR");
        var problem = width < 190 - 1e-6 ? string.Create(pt, $"a largura equivalente b' de {width:0} mm é menor que 190 mm")
            : c1 < 0.025 - 1e-9 ? string.Create(pt, $"o c1 de {c1 * 1000:0.#} mm é menor que 25 mm")
            : le > 6 + 1e-9 ? string.Create(pt, $"o comprimento equivalente de {le:0.00} m passa de 6 m")
            : steel > 0.04 * ac * (1 + 1e-9) ? "a armadura passa de 4 % da seção"
            : eccentricity > 0.15 * b + 1e-9 ? string.Create(pt, $"a excentricidade de 1ª ordem de {eccentricity * 100:0.0} cm passa de 0,15·b = {15 * b:0.0} cm")
            : null;
        return new(rMu, ra, rl, rb, rn, 120 * Math.Pow(Math.Max(0, rMu + ra + rl + rb + rn) / 120, 1.8), problem);
    }
}
