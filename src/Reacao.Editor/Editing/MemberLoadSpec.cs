using Reacao.Core.Model;

namespace Reacao.Editor.Editing;

/// <summary>Tipo de carga em barra, na ordem dos botões da janela de carga.</summary>
public enum MemberLoadType
{
    /// <summary>Distribuída uniforme em toda a barra (kN/m).</summary>
    Uniform,

    /// <summary>Distribuída com variação linear num trecho (trapezoidal ou triangular, kN/m).</summary>
    Trapezoidal,

    /// <summary>Força concentrada (kN).</summary>
    Point,

    /// <summary>Momento concentrado (kN·m), em torno do eixo escolhido.</summary>
    Moment,

    /// <summary>Variação uniforme de temperatura (°C).</summary>
    Temperature,

    /// <summary>Alongamento imposto (falta de ajuste, encurtamento de tirante), em mm na tela; positivo alonga.</summary>
    Elongation,

    /// <summary>Momento distribuído (kN·m/m) num trecho, com variação linear, em torno do eixo escolhido.</summary>
    DistributedMoment,

    /// <summary>
    /// Diferença de temperatura entre as faces da seção (°C), na direção local y ou z: o sentido diz qual face é a
    /// mais quente. Vira o gradiente ΔT/h do núcleo, com h a altura da seção nessa direção.
    /// </summary>
    TemperatureGradient,
}

/// <summary>Eixos em que a direção da carga é dada.</summary>
public enum LoadAxes
{
    Global,
    Local,
}

/// <summary>
/// Carga em barra como a janela visual a descreve: tipo, eixos (globais ou locais), eixo (0 = x, 1 = y, 2 = z) e
/// sentido (+1 ou −1), valores sempre positivos (o sentido dá o sinal) e trecho. Posições em metros a partir do início
/// da barra, ou relativas (0 a 1) quando <see cref="RelativePositions"/>. <see cref="Build"/> cria as cargas do núcleo.
/// </summary>
public sealed record MemberLoadSpec
{
    public MemberLoadType Type { get; init; } = MemberLoadType.Uniform;

    public LoadAxes Axes { get; init; } = LoadAxes.Global;

    /// <summary>0 = x, 1 = y, 2 = z.</summary>
    public int Axis { get; init; } = 2;

    /// <summary>+1 no sentido do eixo, −1 contra (gravidade: eixo Z global, sentido −1).</summary>
    public int Sign { get; init; } = -1;

    /// <summary>Valor (uniforme, inicial do trapézio, força, momento ou temperatura), positivo.</summary>
    public double Value { get; init; } = 5;

    /// <summary>Valor final do trapézio.</summary>
    public double EndValue { get; init; } = 5;

    /// <summary>Início do trecho (trapézio) ou posição (força e momento).</summary>
    public double Start { get; init; }

    /// <summary>Fim do trecho do trapézio; nulo = até o fim da barra.</summary>
    public double? End { get; init; }

    public bool RelativePositions { get; init; } = true;

    /// <summary>Carga por comprimento projetado (só distribuídas em eixos globais).</summary>
    public bool Projected { get; init; }

    public LoadDirection Direction => (Axes == LoadAxes.Global ? LoadDirection.GlobalX : LoadDirection.LocalX) + Math.Clamp(Axis, 0, 2);

    /// <summary>Problema da descrição (posições fora da barra, trecho invertido), ou nulo.</summary>
    public string? Check(double length)
    {
        if (Type is MemberLoadType.Point or MemberLoadType.Moment or MemberLoadType.Trapezoidal or MemberLoadType.DistributedMoment)
        {
            var a = Position(Start, length);
            if (a < -1e-9 || a > length + 1e-9)
                return "A posição precisa ficar dentro da barra.";
            if (Type is MemberLoadType.Trapezoidal or MemberLoadType.DistributedMoment && End is { } e)
            {
                var b = Position(e, length);
                if (b > length + 1e-9 || b <= a)
                    return "O fim do trecho precisa ficar depois do início e dentro da barra.";
            }
        }

        return double.IsFinite(Value) && double.IsFinite(EndValue) ? null : "Valor inválido.";
    }

    /// <summary>Carga do núcleo para a barra.</summary>
    public object Build(Member m)
    {
        var s = Sign >= 0 ? 1.0 : -1.0;
        var length = m.Length;
        var projected = Projected && Axes == LoadAxes.Global;
        return Type switch
        {
            MemberLoadType.Uniform => new MemberUniformLoad(m, Direction, s * Value, projected),
            MemberLoadType.Trapezoidal => new MemberDistributedLoad(m, Direction, s * Value, s * EndValue, Position(Start, length),
                End is { } e ? Position(e, length) : null, projected),
            MemberLoadType.Point => new MemberPointLoad(m, Direction, s * Value, Position(Start, length)),
            MemberLoadType.Moment => new MemberPointMoment(m, Direction, s * Value, Position(Start, length)),
            MemberLoadType.Elongation => new MemberElongation(m, s * Value / 1000.0), // mm → m
            MemberLoadType.DistributedMoment => new MemberDistributedMoment(m, Direction, s * Value, s * EndValue, Position(Start, length),
                End is { } e2 ? Position(e2, length) : null),
            MemberLoadType.TemperatureGradient => Axis == 1
                ? new MemberTemperatureLoad(m, 0, GradientY: s * Value / Depth(m.Section, 1))
                : new MemberTemperatureLoad(m, 0, GradientZ: s * Value / Depth(m.Section, 2)),
            _ => new MemberTemperatureLoad(m, s * Value),
        };
    }

    /// <summary>
    /// Altura da seção na direção local y (1) ou z (2): pelo retângulo envolvente quando a seção o tem; senão a do
    /// retângulo de mesma área e inércia, √(12·I/A), exata para a seção retangular.
    /// </summary>
    public static double Depth(Section section, int axis)
    {
        if (section.Bounds is { } b)
            return axis == 1 ? b.YMax - b.YMin : b.ZMax - b.ZMin;
        var inertia = axis == 1 ? section.InertiaZ : section.InertiaY;
        return Math.Sqrt(12 * inertia / section.Area);
    }

    private double Position(double v, double length) => RelativePositions ? v * length : v;
}

/// <summary>Cores dos casos de carga (setas na vista, listas), pela ordem do caso. ARGB.</summary>
public static class CasePalette
{
    private static readonly uint[] Colors =
    [
        0xFFE8590C, // laranja
        0xFF1C7ED6, // azul
        0xFF2F9E44, // verde
        0xFFC2255C, // vinho
        0xFF7048E8, // violeta
        0xFFF08C00, // âmbar
        0xFF0C8599, // petróleo
        0xFF5C940D, // oliva
        0xFFD6336C, // rosa
        0xFF495057, // grafite
    ];

    /// <summary>Cor do caso na posição <paramref name="index"/> (0, 1, 2…); repete depois de dez.</summary>
    public static uint Of(int index) => Colors[((index % Colors.Length) + Colors.Length) % Colors.Length];

    public static string Hex(int index) => "#" + Of(index).ToString("X8", System.Globalization.CultureInfo.InvariantCulture);

    /// <summary>Cor do caso: a livre (formato 17, <c>#RRGGBB</c>) ou, sem ela, a da posição na lista.</summary>
    public static uint Of(Document.LoadCaseEntry c, int index) => LayerEdits.IsColor(c.Color) ? LayerEdits.Argb(c.Color!) : Of(index);

    public static string Hex(Document.LoadCaseEntry c, int index) => "#" + Of(c, index).ToString("X8", System.Globalization.CultureInfo.InvariantCulture);
}
