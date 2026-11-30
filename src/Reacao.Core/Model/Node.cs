namespace Reacao.Core.Model;

/// <summary>
/// Nó do modelo plano. Coordenadas no sistema global: X horizontal (para a direita),
/// Y vertical (para cima). Graus de liberdade: Ux, Uy e Rz (anti-horário positivo).
/// </summary>
public sealed class Node
{
    public Node(int id, double x, double y)
    {
        Id = id;
        X = x;
        Y = y;
    }

    public int Id { get; }
    public double X { get; }
    public double Y { get; }

    public override string ToString() => $"N{Id} ({X}; {Y})";
}
