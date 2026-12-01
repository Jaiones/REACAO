namespace Reacao.Core.Model;

/// <summary>
/// Apoio de um nó. Cada um dos seis graus de liberdade pode estar fixo ou ter mola elástica.
/// Uma mola só é considerada quando o grau de liberdade correspondente não está fixo.
/// Com <see cref="Axes"/>, as restrições e as molas valem nos eixos próprios do apoio (apoio inclinado).
/// </summary>
public sealed class Support
{
    /// <param name="fixes">Seis valores na ordem Ux, Uy, Uz, Rx, Ry, Rz.</param>
    /// <param name="springs">Rigidezes de mola na mesma ordem (força/comprimento ou momento/radiano); nulo = sem molas.</param>
    public Support(Node node, IReadOnlyList<bool> fixes, IReadOnlyList<double>? springs = null)
    {
        if (fixes.Count != 6)
        {
            throw new ArgumentException("Informe seis restrições: Ux, Uy, Uz, Rx, Ry, Rz.", nameof(fixes));
        }

        if (springs is not null && springs.Count != 6)
        {
            throw new ArgumentException("Informe seis rigidezes de mola: Ux, Uy, Uz, Rx, Ry, Rz.", nameof(springs));
        }

        if (springs is not null && springs.Any(k => k < 0))
        {
            throw new ArgumentOutOfRangeException(nameof(springs), "Rigidez de mola não pode ser negativa.");
        }

        Node = node;
        Fixes = fixes.ToArray();
        Springs = springs?.ToArray() ?? new double[6];
    }

    public Node Node { get; }

    /// <summary>Restrições na ordem Ux, Uy, Uz, Rx, Ry, Rz (nos eixos do apoio).</summary>
    public IReadOnlyList<bool> Fixes { get; }

    /// <summary>Molas na ordem Ux, Uy, Uz, Rx, Ry, Rz (nos eixos do apoio).</summary>
    public IReadOnlyList<double> Springs { get; }

    /// <summary>
    /// Eixos próprios do apoio: matriz 3×3 ortonormal cujas linhas são os eixos x', y', z' do apoio em
    /// componentes globais. Nulo = eixos globais.
    /// </summary>
    public double[,]? Axes { get; init; }

    /// <summary>Engaste: os seis graus de liberdade fixos.</summary>
    public static Support Fixed(Node node) => new(node, new[] { true, true, true, true, true, true });

    /// <summary>Apoio fixo (rótula): translações fixas, rotações livres.</summary>
    public static Support Pinned(Node node) => new(node, new[] { true, true, true, false, false, false });

    /// <summary>Apoio móvel que impede apenas o deslocamento vertical (Z).</summary>
    public static Support RollerZ(Node node) => new(node, new[] { false, false, true, false, false, false });

    /// <summary>Apoio móvel que impede apenas o deslocamento em X.</summary>
    public static Support RollerX(Node node) => new(node, new[] { true, false, false, false, false, false });

    /// <summary>
    /// Eixos de um apoio inclinado no plano XZ: x' faz o ângulo <paramref name="angle"/> (radianos) com o X global,
    /// medido de X para Z; y' = Y global; z' é a normal ao plano de rolamento.
    /// </summary>
    public static double[,] AxesInclinedInPlaneXZ(double angle)
    {
        var c = Math.Cos(angle);
        var s = Math.Sin(angle);
        return new[,]
        {
            { c, 0, s },
            { 0, 1, 0 },
            { -s, 0, c },
        };
    }
}
