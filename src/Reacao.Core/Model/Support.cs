namespace Reacao.Core.Model;

/// <summary>
/// Apoio de um nó. Cada grau de liberdade pode estar fixo ou ter uma mola elástica.
/// Uma mola só é considerada quando o grau de liberdade correspondente não está fixo.
/// </summary>
public sealed class Support
{
    public Support(
        Node node,
        bool fixUx,
        bool fixUy,
        bool fixRz,
        double springUx = 0.0,
        double springUy = 0.0,
        double springRz = 0.0)
    {
        if (springUx < 0 || springUy < 0 || springRz < 0)
        {
            throw new ArgumentOutOfRangeException(nameof(springUx), "Rigidez de mola não pode ser negativa.");
        }

        Node = node;
        FixUx = fixUx;
        FixUy = fixUy;
        FixRz = fixRz;
        SpringUx = springUx;
        SpringUy = springUy;
        SpringRz = springRz;
    }

    public Node Node { get; }
    public bool FixUx { get; }
    public bool FixUy { get; }
    public bool FixRz { get; }

    /// <summary>Rigidez da mola na direção X (força / comprimento).</summary>
    public double SpringUx { get; }

    /// <summary>Rigidez da mola na direção Y (força / comprimento).</summary>
    public double SpringUy { get; }

    /// <summary>Rigidez da mola à rotação (momento / radiano).</summary>
    public double SpringRz { get; }

    public static Support Fixed(Node node) => new(node, true, true, true);

    public static Support Pinned(Node node) => new(node, true, true, false);

    /// <summary>Apoio móvel que impede apenas o deslocamento vertical.</summary>
    public static Support RollerY(Node node) => new(node, false, true, false);

    /// <summary>Apoio móvel que impede apenas o deslocamento horizontal.</summary>
    public static Support RollerX(Node node) => new(node, true, false, false);
}
