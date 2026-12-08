using System.Globalization;
using System.Text.RegularExpressions;

namespace Reacao.Editor.Scene;

/// <summary>Resultado da leitura de coordenadas digitadas: o ponto ou a chave da mensagem de erro.</summary>
public readonly record struct CoordinateParse(Vec3? Point, string? ErrorKey)
{
    public bool Ok => Point is not null;
}

/// <summary>
/// Entrada de coordenadas pelo teclado, em metros e graus:
/// <list type="bullet">
/// <item><c>x; y; z</c> — absoluto, coordenadas globais.</item>
/// <item><c>a; b</c> — absoluto no plano de trabalho da vista (planta: X e Y; elevação: X e Z; corte: Y e Z).</item>
/// <item><c>@dx; dy; dz</c> ou <c>@da; db</c> — relativo ao ponto anterior.</item>
/// <item><c>@d&lt;ângulo</c> — polar no plano de trabalho, a partir do ponto anterior; o ângulo sai do primeiro eixo
/// do plano para o segundo.</item>
/// </list>
/// Separador: ponto e vírgula ou espaço; decimal com vírgula ou ponto. Sem ponto e vírgula nem espaço, a vírgula separa
/// (estilo "1.5,2,3").
/// <para>Cota dinâmica, como no CYPE 3D: com ponto anterior e o cursor na vista, um número só (vírgula é decimal) é o
/// comprimento na direção do cursor.</para>
/// </summary>
public static partial class CoordinateInput
{
    [GeneratedRegex(@"^\s*(@)?\s*([^<]+)<\s*([^<]+)\s*$")]
    private static partial Regex PolarPattern();

    /// <param name="metersPerUnit">Metros por unidade digitada (unidade de comprimento de exibição; 0,01 em cm).</param>
    public static CoordinateParse Parse(string? text, WorkPlane plane, Vec3? previous, Vec3? toward = null, double metersPerUnit = 1)
    {
        var t = (text ?? "").Trim();
        if (t.Length == 0)
            return new(null, "coord.error.empty");

        if (previous is { } from && toward is { } to && t.IndexOfAny([';', ' ', '\t', '@', '<']) < 0)
        {
            if (!TryNumber(t, out var length))
                return new(null, "coord.error.number");
            var dir = to - from;
            if (dir.Length < 1e-9)
                return new(null, "coord.error.direction");
            return new(from + dir * (length * metersPerUnit / dir.Length), null);
        }

        var polar = PolarPattern().Match(t);
        if (polar.Success)
        {
            if (!TryNumber(polar.Groups[2].Value, out var dist) || !TryNumber(polar.Groups[3].Value, out var angle))
                return new(null, "coord.error.number");
            var relative = polar.Groups[1].Success;
            if (relative && previous is null)
                return new(null, "coord.error.noPrevious");
            var a = angle * Math.PI / 180;
            dist *= metersPerUnit;
            var origin = relative ? previous!.Value : plane.Origin;
            return new(origin + plane.AxisA * (dist * Math.Cos(a)) + plane.AxisB * (dist * Math.Sin(a)), null);
        }

        var rel = t.StartsWith('@');
        if (rel)
            t = t[1..].Trim();
        if (rel && previous is null)
            return new(null, "coord.error.noPrevious");

        var parts = Split(t);
        var values = new double[parts.Length];
        for (var i = 0; i < parts.Length; i++)
        {
            if (!TryNumber(parts[i], out values[i]))
                return new(null, "coord.error.number");
            values[i] *= metersPerUnit;
        }

        Vec3 v;
        switch (values.Length)
        {
            case 2:
                v = plane.AxisA * values[0] + plane.AxisB * values[1];
                if (!rel)
                    v += plane.Origin;
                break;
            case 3:
                v = new Vec3(values[0], values[1], values[2]);
                break;
            default:
                return new(null, "coord.error.count");
        }

        return new(rel ? previous!.Value + v : v, null);
    }

    /// <summary>
    /// Cota dinâmica do trecho: comprimento e ângulo em graus. No plano de trabalho, o ângulo sai do primeiro eixo para o
    /// segundo; trecho fora do plano (um pilar numa vista em planta), o ângulo é com o plano (90° na vertical).
    /// </summary>
    public static (double Length, double Angle) Measure(Vec3 from, Vec3 to, WorkPlane plane)
    {
        var d = to - from;
        var a = Vec3.Dot(d, plane.AxisA);
        var b = Vec3.Dot(d, plane.AxisB);
        var n = Vec3.Dot(d, plane.Normal);
        var inPlane = Math.Sqrt(a * a + b * b);
        var angle = Math.Abs(n) > 1e-9 * Math.Max(1, d.Length) && Math.Abs(n) > 0.01 * inPlane
            ? Math.Atan2(n, inPlane)
            : Math.Atan2(b, a);
        return (d.Length, angle * 180 / Math.PI);
    }

    private static string[] Split(string t)
    {
        if (t.Contains(';'))
            return t.Split(';', StringSplitOptions.RemoveEmptyEntries | StringSplitOptions.TrimEntries);
        var bySpace = t.Split((char[]?)null, StringSplitOptions.RemoveEmptyEntries);
        if (bySpace.Length > 1)
            return bySpace;
        return t.Split(',', StringSplitOptions.RemoveEmptyEntries | StringSplitOptions.TrimEntries);
    }

    private static bool TryNumber(string s, out double value) =>
        double.TryParse(s.Trim().Replace(',', '.').Replace('−', '-'), NumberStyles.Float, CultureInfo.InvariantCulture, out value)
        && double.IsFinite(value);
}
