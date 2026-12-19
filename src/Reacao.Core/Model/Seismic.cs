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
