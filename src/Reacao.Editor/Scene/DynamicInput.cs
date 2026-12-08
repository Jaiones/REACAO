using System.Globalization;

namespace Reacao.Editor.Scene;

/// <summary>Modos da entrada dinâmica, como no CYPE 3D.</summary>
public enum DynamicInputMode
{
    /// <summary>Comprimento na direção do cursor.</summary>
    Length,

    /// <summary>Comprimento e ângulo no plano de trabalho (o ângulo sai do primeiro eixo do plano para o segundo).</summary>
    LengthAngle,

    /// <summary>Deslocamento ΔX, ΔY, ΔZ a partir do ponto anterior.</summary>
    Displacement,

    /// <summary>Coordenadas absolutas X, Y, Z.</summary>
    Coordinates,
}

/// <summary>
/// Entrada dinâmica (tela de 08/12, itens 1 e 2): os campos de cada modo e o ponto que eles dão. Campo vazio vale zero,
/// menos o comprimento, que é obrigatório. Decimal com vírgula ou ponto.
/// </summary>
public static class DynamicInput
{
    /// <summary>Nomes dos campos do modo (chaves de tradução "dyn.field.*").</summary>
    public static IReadOnlyList<string> Fields(DynamicInputMode mode) => mode switch
    {
        DynamicInputMode.Length => ["length"],
        DynamicInputMode.LengthAngle => ["length", "angle"],
        DynamicInputMode.Displacement => ["dx", "dy", "dz"],
        _ => ["x", "y", "z"],
    };

    /// <summary>Precisa de ponto anterior (todos menos as coordenadas absolutas).</summary>
    public static bool NeedsPrevious(DynamicInputMode mode) => mode != DynamicInputMode.Coordinates;

    /// <param name="metersPerUnit">Metros por unidade digitada nos comprimentos (o ângulo fica em graus).</param>
    public static CoordinateParse Place(DynamicInputMode mode, IReadOnlyList<string> values, Vec3? previous, Vec3? toward, WorkPlane plane,
        double metersPerUnit = 1)
    {
        var v = new double[values.Count];
        for (var i = 0; i < values.Count; i++)
        {
            var t = (values[i] ?? "").Trim();
            if (t.Length == 0)
            {
                if (i == 0 && mode is DynamicInputMode.Length or DynamicInputMode.LengthAngle)
                    return new(null, "coord.error.empty");
                continue;
            }

            if (!double.TryParse(t.Replace(',', '.').Replace('−', '-'), NumberStyles.Float, CultureInfo.InvariantCulture, out v[i])
                || !double.IsFinite(v[i]))
                return new(null, "coord.error.number");
            if (!(mode == DynamicInputMode.LengthAngle && i == 1))
                v[i] *= metersPerUnit;
        }

        if (mode == DynamicInputMode.Coordinates)
            return new(new Vec3(v[0], v[1], v[2]), null);
        if (previous is not { } from)
            return new(null, "coord.error.noPrevious");
        switch (mode)
        {
            case DynamicInputMode.Length:
                if (toward is not { } to || (to - from).Length < 1e-9)
                    return new(null, "coord.error.direction");
                return new(from + (to - from) * (v[0] / (to - from).Length), null);
            case DynamicInputMode.LengthAngle:
                var a = v[1] * Math.PI / 180;
                return new(from + plane.AxisA * (v[0] * Math.Cos(a)) + plane.AxisB * (v[0] * Math.Sin(a)), null);
            default:
                return new(from + new Vec3(v[0], v[1], v[2]), null);
        }
    }
}
