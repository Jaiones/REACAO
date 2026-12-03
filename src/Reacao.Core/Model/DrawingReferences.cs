namespace Reacao.Core.Model;

/// <summary>
/// Eixo estrutural (linha A, B, C… ou 1, 2, 3…): segmento no plano XY, com faixa em Z opcional. É só referência de
/// desenho e de localização: não entra no cálculo e o solver o ignora.
/// </summary>
/// <param name="Name">Nome do eixo, único no modelo.</param>
/// <param name="StartX">Coordenada X do ponto inicial.</param>
/// <param name="StartY">Coordenada Y do ponto inicial.</param>
/// <param name="EndX">Coordenada X do ponto final.</param>
/// <param name="EndY">Coordenada Y do ponto final.</param>
public sealed record GridAxis(string Name, double StartX, double StartY, double EndX, double EndY)
{
    /// <summary>Cota inferior da faixa em Z em que o eixo vale; nulo = sem limite.</summary>
    public double? MinZ { get; init; }

    /// <summary>Cota superior da faixa em Z em que o eixo vale; nulo = sem limite.</summary>
    public double? MaxZ { get; init; }

    /// <summary>Comprimento do eixo em planta.</summary>
    public double Length => Math.Sqrt((EndX - StartX) * (EndX - StartX) + (EndY - StartY) * (EndY - StartY));
}

/// <summary>
/// Nível com nome (Térreo, Tipo 1, Cobertura…) numa cota Z. É só referência de desenho: não entra no cálculo e o
/// solver o ignora.
/// </summary>
/// <param name="Name">Nome do nível, único no modelo.</param>
/// <param name="Elevation">Cota Z.</param>
public sealed record Level(string Name, double Elevation);
