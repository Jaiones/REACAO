namespace Reacao.Core.Model;

/// <summary>
/// Ponto da seção que fica sobre a linha entre os nós (formato 7, ADR 0050). A grade 3 × 3 é a do retângulo que
/// envolve a seção, nos eixos locais, vista do nó inicial para o final com o z local para cima: esquerda é o lado
/// do y local positivo, embaixo o do z local negativo. Numeração de 1 (embaixo à esquerda) a 9 (em cima à direita);
/// o centroide é o padrão.
/// </summary>
public enum InsertionPoint
{
    /// <summary>Centroide da seção (padrão).</summary>
    Centroid = 0,

    /// <summary>1: embaixo à esquerda.</summary>
    BottomLeft = 1,

    /// <summary>2: embaixo no centro.</summary>
    BottomCenter = 2,

    /// <summary>3: embaixo à direita.</summary>
    BottomRight = 3,

    /// <summary>4: no meio à esquerda.</summary>
    MiddleLeft = 4,

    /// <summary>5: centro do retângulo envolvente (difere do centroide em seção assimétrica).</summary>
    MiddleCenter = 5,

    /// <summary>6: no meio à direita.</summary>
    MiddleRight = 6,

    /// <summary>7: em cima à esquerda.</summary>
    TopLeft = 7,

    /// <summary>8: em cima no centro.</summary>
    TopCenter = 8,

    /// <summary>9: em cima à direita.</summary>
    TopRight = 9,
}

/// <summary>
/// Retângulo que envolve a seção, nos eixos locais y e z, medido a partir do centroide (m). Necessário para os
/// pontos de inserção 1 a 9.
/// </summary>
public sealed record SectionBounds(double YMin, double YMax, double ZMin, double ZMax)
{
    /// <summary>Posição do ponto de inserção em relação ao centroide, nos eixos locais (y, z).</summary>
    public (double Y, double Z) PointOf(InsertionPoint point)
    {
        if (point == InsertionPoint.Centroid)
        {
            return (0, 0);
        }

        var index = (int)point - 1;
        var row = index / 3;    // 0 embaixo, 1 meio, 2 em cima
        var column = index % 3; // 0 esquerda (y+), 1 centro, 2 direita (y−)
        var y = column switch { 0 => YMax, 1 => (YMin + YMax) / 2, _ => YMin };
        var z = row switch { 0 => ZMin, 1 => (ZMin + ZMax) / 2, _ => ZMax };
        return (y, z);
    }
}

/// <summary>
/// Disposição da seção na barra (formato 7, ADR 0050): ponto de inserção e deslocamentos do eixo da barra, em eixos
/// locais e globais, que podem ser diferentes nas duas pontas. Com <see cref="AffectsAnalysis"/>, a disposição vira
/// trecho rígido no modelo de análise (somado a <see cref="Member.OffsetAtStart"/> e <see cref="Member.OffsetAtEnd"/>);
/// sem ela, é só desenho.
/// </summary>
public sealed record SectionPlacement
{
    /// <summary>Ponto da seção sobre a linha entre os nós.</summary>
    public InsertionPoint Point { get; init; }

    /// <summary>Deslocamento do eixo no nó inicial, em eixos locais da linha entre os nós (x, y, z; m).</summary>
    public Vector3 LocalOffsetAtStart { get; init; } = Vector3.Zero;

    /// <summary>Deslocamento do eixo no nó final, em eixos locais (m).</summary>
    public Vector3 LocalOffsetAtEnd { get; init; } = Vector3.Zero;

    /// <summary>Deslocamento do eixo no nó inicial, em eixos globais (m).</summary>
    public Vector3 GlobalOffsetAtStart { get; init; } = Vector3.Zero;

    /// <summary>Deslocamento do eixo no nó final, em eixos globais (m).</summary>
    public Vector3 GlobalOffsetAtEnd { get; init; } = Vector3.Zero;

    /// <summary>"Considerar no cálculo": verdadeiro quando a disposição vira trecho rígido na análise.</summary>
    public bool AffectsAnalysis { get; init; }

    /// <summary>Verdadeiro quando a disposição não muda nada (centroide, sem deslocamentos).</summary>
    public bool IsNeutral =>
        Point == InsertionPoint.Centroid && LocalOffsetAtStart == Vector3.Zero && LocalOffsetAtEnd == Vector3.Zero
        && GlobalOffsetAtStart == Vector3.Zero && GlobalOffsetAtEnd == Vector3.Zero;

    /// <summary>
    /// Vetores globais do nó até o eixo da barra em cada ponta. O eixo passa pelo centroide; com o ponto de inserção
    /// p sobre o nó, o centroide fica em −p; somam-se os deslocamentos locais (eixos da linha entre os nós, com o
    /// ângulo de giro) e os globais.
    /// </summary>
    /// <param name="member">Barra (as posições dos nós e o ângulo de giro definem os eixos).</param>
    /// <param name="bounds">Retângulo envolvente da seção; obrigatório para os pontos 1 a 9.</param>
    public (Vector3 Start, Vector3 End) AxisOffsets(Member member, SectionBounds? bounds)
    {
        ArgumentNullException.ThrowIfNull(member);
        if (Point != InsertionPoint.Centroid && bounds is null)
        {
            throw new InvalidOperationException(
                $"Barra {member.Id}: o ponto de inserção {(int)Point} precisa das dimensões externas da seção.");
        }

        var line = new Member(member.Id, member.Start, member.End, member.Section, member.Material, member.Behavior)
        {
            RollAngle = member.RollAngle,
        };
        var r = line.LocalAxes();
        Vector3 ToGlobal(Vector3 v) => new(
            r[0, 0] * v.X + r[1, 0] * v.Y + r[2, 0] * v.Z,
            r[0, 1] * v.X + r[1, 1] * v.Y + r[2, 1] * v.Z,
            r[0, 2] * v.X + r[1, 2] * v.Y + r[2, 2] * v.Z);

        var (py, pz) = bounds?.PointOf(Point) ?? (0, 0);
        var insertion = new Vector3(0, -py, -pz);
        return (
            ToGlobal(insertion + LocalOffsetAtStart) + GlobalOffsetAtStart,
            ToGlobal(insertion + LocalOffsetAtEnd) + GlobalOffsetAtEnd);
    }
}
