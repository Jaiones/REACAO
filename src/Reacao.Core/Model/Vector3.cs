namespace Reacao.Core.Model;

/// <summary>Vetor no espaço, em componentes globais.</summary>
public readonly record struct Vector3(double X, double Y, double Z)
{
    public static Vector3 Zero { get; } = new(0, 0, 0);

    public bool IsZero => X == 0 && Y == 0 && Z == 0;
}
