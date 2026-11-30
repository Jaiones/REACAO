namespace Reacao.Core.Model;

/// <summary>
/// Nó do modelo. Sistema global dextrogiro: X e Y horizontais, Z vertical (para cima).
/// Graus de liberdade: Ux, Uy, Uz, Rx, Ry, Rz (rotações pela regra da mão direita, em radianos).
/// </summary>
public sealed class Node
{
    public Node(int id, double x, double y, double z)
    {
        Id = id;
        X = x;
        Y = y;
        Z = z;
    }

    public int Id { get; }
    public double X { get; }
    public double Y { get; }
    public double Z { get; }

    public override string ToString() => $"N{Id} ({X}; {Y}; {Z})";
}
