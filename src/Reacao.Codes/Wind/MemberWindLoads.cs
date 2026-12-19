using Reacao.Catalogs.Profiles;
using Reacao.Codes.Nbr;
using Reacao.Core.Model;

namespace Reacao.Codes.Wind;

/// <summary>Caso de vento sobre barras: o caso, a área de sombra total Ae (m²) e os avisos.</summary>
public sealed record MemberWindCase(LoadCase Case, double ShadowArea, IReadOnlyList<string> Warnings);

/// <summary>
/// Vento sobre barras e reticulados da Seção 8 da ABNT NBR 6123:2023 como carga distribuída nas barras (ADR 0120).
/// Fa = Ca·q·Ae (8.3 e 8.5) repartida pelas áreas de sombra: cada barra recebe, por metro, Ca·q(z)·c·sen α na direção
/// do vento, com c a largura da seção vista pelo vento e α o ângulo entre o vento e o eixo da barra (c·ℓ·sen α é a
/// projeção da barra no plano perpendicular ao vento). O Ca do conjunto vem de <see cref="MemberWind"/>.
/// </summary>
public static class MemberWindLoads
{
    private const double Tolerance = 1e-9;

    /// <summary>
    /// Pressão dinâmica q(z) em kN/m², com z medido do terreno em <paramref name="groundZ"/>, pela S2 da classe dada.
    /// </summary>
    public static Func<double, double> Pressure(
        Nbr6123 code, double v0, double s1, TerrainCategory category, BuildingClass buildingClass, int s3Group, double groundZ = 0)
    {
        ArgumentNullException.ThrowIfNull(code);
        var s3 = code.S3(s3Group).Value;
        return z => code.DynamicPressure(code.CharacteristicSpeed(v0, s1, code.S2(category, buildingClass, Math.Max(z - groundZ, 1e-6)).Value, s3));
    }

    /// <summary>
    /// Caso de vento horizontal a <paramref name="direction"/> graus (de X para Y, sentido para onde o vento sopra) sobre
    /// as barras dadas, com um Ca para todas (reticulado, Figuras 12 e 15 e Can de 8.4). A carga entra em X e Y globais,
    /// por metro de barra, com q na cota do meio de cada barra. Barra sem largura conhecida fica de fora, com aviso.
    /// </summary>
    public static MemberWindCase Lattice(
        string name, IEnumerable<Member> members, double ca, Func<double, double> pressure, double direction)
    {
        ArgumentNullException.ThrowIfNull(members);
        ArgumentNullException.ThrowIfNull(pressure);
        if (!(ca > 0) || !double.IsFinite(ca)) throw new ArgumentOutOfRangeException(nameof(ca), "Ca deve ser positivo.");
        var rad = direction * Math.PI / 180;
        var wind = new Vector3(Math.Cos(rad), Math.Sin(rad), 0);
        var load = new LoadCase(name) { Nature = LoadNature.Wind, WindOrigin = new WindCaseOrigin(direction, 0) };
        var warnings = new List<string>();
        var area = 0.0;
        foreach (var m in members)
        {
            var width = ShadowWidth(m, wind);
            if (width is null)
            {
                warnings.Add($"Barra {m.Id} sem vento: a seção \"{m.Section.Name}\" não tem dimensões (perfil de catálogo ou contorno).");
                continue;
            }
            if (width.Value < Tolerance) continue;
            area += width.Value * m.Length;
            var z = (m.StartPoint.Z + m.EndPoint.Z) / 2;
            var f = ca * pressure(z) * width.Value;
            if (Math.Abs(wind.X) > Tolerance) load.Add(new MemberUniformLoad(m, LoadDirection.GlobalX, f * wind.X));
            if (Math.Abs(wind.Y) > Tolerance) load.Add(new MemberUniformLoad(m, LoadDirection.GlobalY, f * wind.Y));
        }
        return new MemberWindCase(load, area, warnings);
    }

    /// <summary>
    /// Área de sombra por metro de barra, c·sen α (m²/m), para o vento na direção unitária <paramref name="wind"/>. Tubo
    /// e barra redonda do catálogo dão c = d; as demais seções usam o retângulo envolvente (<see cref="Section.Bounds"/>)
    /// projetado na reta perpendicular ao vento dentro do plano da seção. Nulo quando a seção não tem dimensões.
    /// </summary>
    public static double? ShadowWidth(Member member, Vector3 wind)
    {
        ArgumentNullException.ThrowIfNull(member);
        if (member.Section.Bounds is not { } b) return null;
        var r = member.LocalAxes();
        var x = new Vector3(r[0, 0], r[0, 1], r[0, 2]);
        var y = new Vector3(r[1, 0], r[1, 1], r[1, 2]);
        var z = new Vector3(r[2, 0], r[2, 1], r[2, 2]);
        var normal = wind - x * Vector3.Dot(wind, x);
        var sin = normal.Length;
        if (sin < Tolerance) return 0;
        var (wy, wz) = (b.YMax - b.YMin, b.ZMax - b.ZMin);
        if (IsCircular(member.Section)) return wy * sin;
        // reta da seção perpendicular ao vento: p = x × n̂; o retângulo projeta wy·|p·y| + wz·|p·z|.
        var p = Vector3.Cross(x, normal * (1 / sin));
        return (wy * Math.Abs(Vector3.Dot(p, y)) + wz * Math.Abs(Vector3.Dot(p, z))) * sin;
    }

    private static bool IsCircular(Section section)
    {
        if (section.Profile is not { } reference) return false;
        var catalog = ProfileCatalogs.All.FirstOrDefault(c => c.Name == reference.Catalog);
        return catalog is not null && catalog.TryFind(reference.Designation, out var profile)
            && profile.Shape is ProfileShape.CircularTube or ProfileShape.RoundBar;
    }
}
