namespace Reacao.Editor.Scene;

/// <summary>
/// Planos das vistas criadas por pontos, como no CYPE 3D (Janela › Abrir nova): corte vertical por dois pontos e plano
/// qualquer por três pontos não alinhados (ADR 0038).
/// </summary>
public static class ViewPlanes
{
    private const double Tolerance = 1e-6;

    /// <summary>Plano vertical que passa por a e b (a linha do corte vista em planta); nulo se a e b coincidem em planta.</summary>
    public static WorkPlane? Vertical(Vec3 a, Vec3 b)
    {
        var along = new Vec3(b.X - a.X, b.Y - a.Y, 0);
        return along.Length < Tolerance ? null : new WorkPlane(a, along.Normalized(), Vec3.UnitZ);
    }

    /// <summary>Plano por três pontos, com o eixo A de a para b; nulo se os pontos estão alinhados.</summary>
    public static WorkPlane? Through(Vec3 a, Vec3 b, Vec3 c)
    {
        var ab = b - a;
        var normal = Vec3.Cross(ab, c - a);
        if (ab.Length < Tolerance || normal.Length < Tolerance * ab.Length)
            return null;
        var axisA = ab.Normalized();
        return new WorkPlane(a, axisA, Vec3.Cross(normal.Normalized(), axisA));
    }
}
