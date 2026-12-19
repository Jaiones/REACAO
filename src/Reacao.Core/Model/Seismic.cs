namespace Reacao.Core.Model;

/// <summary>
/// Espectro de projeto de pseudoaceleração: aceleração (na unidade do modelo, m/s² com kN e m) para um período em
/// segundos. A frente de Normas implementa o da NBR 15421; <c>ResponseSpectrum</c>, do solver, é o espectro por pontos.
/// </summary>
public interface IDesignSpectrum
{
    double Acceleration(double period);
}

/// <summary>Como as respostas das direções do sismo são somadas.</summary>
public enum DirectionCombination
{
    /// <summary>Raiz quadrada da soma dos quadrados das direções.</summary>
    Srss,

    /// <summary>Regra dos 100/30: 100% de uma direção mais 30% de cada outra, o maior entre as escolhas.</summary>
    Percent30,
}

/// <summary>
/// Caso de carga sísmico por espectro de resposta (roteiro v0.7, item 7.2c): o espectro de projeto e o fator de cada
/// direção global (0 = a direção não entra; 1 = espectro inteiro). A vertical costuma ficar em 0. O amortecimento
/// entra na CQC.
/// </summary>
public sealed record SeismicCase(string Name, IDesignSpectrum Spectrum)
{
    public double FactorX { get; init; } = 1.0;

    public double FactorY { get; init; } = 1.0;

    public double FactorZ { get; init; }

    public DirectionCombination Directions { get; init; } = DirectionCombination.Srss;

    /// <summary>Fração do amortecimento crítico (5% é o usual dos espectros de projeto).</summary>
    public double Damping { get; init; } = 0.05;

    /// <summary>Fatores das direções X, Y e Z, nessa ordem.</summary>
    public IReadOnlyList<double> Factors => new[] { FactorX, FactorY, FactorZ };
}

/// <summary>
/// Espectro de projeto por pontos (formato 16, ADR 0240): pares (período, aceleração), interpolação linear entre os
/// pontos e valor constante fora da faixa, como o <c>ResponseSpectrum</c> do solver. É a forma em que o arquivo grava
/// qualquer espectro; <see cref="Source"/> guarda os parâmetros da norma que o gerou, para refazê-lo.
/// </summary>
public sealed record TabulatedSpectrum : IDesignSpectrum, ISpectrumParameters
{
    /// <summary>Conferido na criação: listas não vazias e do mesmo tamanho, períodos finitos, ≥ 0 e estritamente crescentes, acelerações e escala finitas.</summary>
    public TabulatedSpectrum(IReadOnlyList<double> periods, IReadOnlyList<double> accelerations, double scale = 1.0)
    {
        ArgumentNullException.ThrowIfNull(periods);
        ArgumentNullException.ThrowIfNull(accelerations);
        if (periods.Count == 0 || periods.Count != accelerations.Count)
            throw new ArgumentException("O espectro precisa de períodos e acelerações em listas não vazias e do mesmo tamanho.");
        if (periods.Any(t => !double.IsFinite(t) || t < 0) || accelerations.Any(a => !double.IsFinite(a)) || !double.IsFinite(scale))
            throw new ArgumentException("O espectro tem período negativo ou valor (período, aceleração ou escala) que não é um número finito.");
        for (var i = 1; i < periods.Count; i++)
        {
            if (!(periods[i] > periods[i - 1]))
                throw new ArgumentException($"Os períodos do espectro precisam ser estritamente crescentes (ponto {i + 1}: {periods[i]} depois de {periods[i - 1]}).");
        }

        Periods = periods.ToArray();
        Accelerations = accelerations.ToArray();
        Scale = scale;
    }

    public IReadOnlyList<double> Periods { get; }

    public IReadOnlyList<double> Accelerations { get; }

    public double Scale { get; }

    /// <summary>Parâmetros da norma que gerou o espectro (por exemplo os da NBR 15421); nulo quando é do usuário.</summary>
    public IReadOnlyDictionary<string, string>? Source { get; init; }

    IReadOnlyDictionary<string, string>? ISpectrumParameters.Parameters => Source;

    public double Acceleration(double period)
    {
        if (period <= Periods[0])
            return Scale * Accelerations[0];
        for (var i = 1; i < Periods.Count; i++)
        {
            if (period <= Periods[i])
            {
                var t = (period - Periods[i - 1]) / (Periods[i] - Periods[i - 1]);
                return Scale * (Accelerations[i - 1] + t * (Accelerations[i] - Accelerations[i - 1]));
            }
        }

        return Scale * Accelerations[^1];
    }

    /// <summary>
    /// O espectro por pontos: o próprio, se já for, ou amostrado de 0 a 4 s a cada 0,02 s (com os parâmetros, se o
    /// espectro os informar por <see cref="ISpectrumParameters"/>).
    /// </summary>
    /// <remarks>shortcut: a amostragem não inclui os períodos de canto do espectro da norma; incluir quando o Nbr15421Spectrum os informar.</remarks>
    public static TabulatedSpectrum From(IDesignSpectrum spectrum)
    {
        ArgumentNullException.ThrowIfNull(spectrum);
        if (spectrum is TabulatedSpectrum t)
            return t;
        var periods = Enumerable.Range(0, 201).Select(i => i * 0.02).ToArray();
        return new TabulatedSpectrum(periods, periods.Select(spectrum.Acceleration).ToArray())
        {
            Source = (spectrum as ISpectrumParameters)?.Parameters,
        };
    }
}

/// <summary>Espectro que informa os parâmetros da norma que o geraram, para o arquivo guardar e refazer.</summary>
public interface ISpectrumParameters
{
    IReadOnlyDictionary<string, string>? Parameters { get; }
}

/// <summary>
/// Chaves fixas de <see cref="ISpectrumParameters.Parameters"/>, para o Motor e o arquivo lerem os parâmetros sem
/// depender de quem gerou o espectro. Números gravados com ponto decimal (cultura invariante).
/// </summary>
public static class SpectrumParameterKeys
{
    /// <summary>Norma e edição, por exemplo "ABNT NBR 15421:2006".</summary>
    public const string Code = "norma";

    /// <summary>Zona sísmica (NBR 15421, 6.1, Tabela 1), de 0 a 4.</summary>
    public const string Zone = "zona";

    /// <summary>a_g/g, aceleração sísmica horizontal característica (NBR 15421, 6.1).</summary>
    public const string GroundAcceleration = "ag/g";

    /// <summary>Classe do terreno (NBR 15421, 6.2, Tabela 2), de A a E.</summary>
    public const string SiteClass = "classe";

    /// <summary>"sim" para o espectro vertical (50% do horizontal, NBR 15421, 6.3).</summary>
    public const string Vertical = "vertical";

    /// <summary>Fator de importância de utilização I (NBR 15421, 7.2, Tabela 4).</summary>
    public const string Importance = "I";

    /// <summary>Coeficiente de modificação de resposta R (NBR 15421, 8.2, Tabela 6).</summary>
    public const string ResponseModification = "R";

    /// <summary>Coeficiente de amplificação de deslocamentos C_d (NBR 15421, 8.2, Tabela 6).</summary>
    public const string DisplacementAmplification = "Cd";

    /// <summary>Cd/I do espectro (deslocamentos elásticos amplificados, NBR 15421), ou 1 quando ele não informa Cd; as forças já saem com a escala I/R.</summary>
    public static double DisplacementFactor(IDesignSpectrum spectrum)
    {
        var source = (spectrum as ISpectrumParameters)?.Parameters;
        double Read(string key, double fallback) => source is not null && source.TryGetValue(key, out var text)
            && double.TryParse(text, System.Globalization.NumberStyles.Float, System.Globalization.CultureInfo.InvariantCulture, out var v)
            && double.IsFinite(v) && v > 0 ? v : fallback;
        var cd = Read(DisplacementAmplification, 0);
        return cd > 0 ? cd / Read(Importance, 1) : 1;
    }

}

/// <summary>
/// Imperfeição geométrica inicial por desaprumo (formato 16, ADR 0240; <c>GeometricImperfection.Sway</c>): direção
/// horizontal (X, Y) e razão h/n (333 da NBR 8800).
/// </summary>
public sealed record SwayImperfection(double X, double Y, double Ratio = 333);
