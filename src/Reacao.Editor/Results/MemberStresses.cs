using Reacao.Catalogs;
using Reacao.Catalogs.Profiles;
using Reacao.Core.Model;
using Reacao.Solver;

namespace Reacao.Editor.Results;

/// <summary>Maior tração (≥ 0) e maior compressão (≤ 0) elásticas de uma barra no estado, em kN/m².</summary>
public sealed record MemberStress(int Member, double Tension, double Compression)
{
    /// <summary>O extremo de maior módulo, com o sinal (tração positiva).</summary>
    public double Governing => Tension >= -Compression ? Tension : Compression;
}

/// <summary>
/// Tensão normal elástica nas barras: σ = N/A + flexão oblíqua pela fórmula geral com o produto de inércia
/// (σ = N/A − a·z − b·y, a = (M_y·I_z − M_z·I_yz)/D, b = (M_z·I_y − M_y·I_yz)/D, D = I_y·I_z − I_yz²; M_y positivo
/// traciona a face −z, M_z a face −y, como em docs/convencoes.md), nos pontos reais do contorno do perfil de catálogo.
/// Assim a cantoneira, o U e o Z ficam certos sem passar por M/W de cada eixo. Sem contorno, os cantos do retângulo
/// envolvente (exato no I e no retângulo); sem nenhum dos dois, a barra fica de fora. Não é a verificação da norma.
/// </summary>
public static class MemberStresses
{
    /// <summary>Pontos da seção nos eixos locais centroidais (y, z) e o produto de inércia I_yz; nulo sem geometria.</summary>
    public static (IReadOnlyList<(double Y, double Z)> Points, double Iyz)? Geometry(Section section)
    {
        var lying = section.AxisOnLocalY == SectionAxis.Y;
        if (section.Profile is not { Arrangement: not null }
            && ProfileCatalogs.FindAll(section.Profile?.Designation ?? section.Name).FirstOrDefault() is { Properties: { Contour: { } contour } p }
            && Math.Abs(p.Area - section.Area) <= 0.01 * section.Area)
        {
            // Em pé: y local = x do perfil, z local = y; deitado: y = −y do perfil, z = x (como em CoreAdapters.ToCoreSection).
            var pts = contour.Loops.Where(l => !l.IsHole).SelectMany(l => l.Points).Select(q => lying ? (-q.Y, q.X) : (q.X, q.Y)).ToList();
            return (pts, lying ? -p.Ixy : p.Ixy);
        }

        return section.Bounds is { } b
            ? ([(b.YMin, b.ZMin), (b.YMin, b.ZMax), (b.YMax, b.ZMin), (b.YMax, b.ZMax)], 0)
            : null;
    }

    /// <summary>Maior tração e maior compressão da seção com os esforços dados.</summary>
    public static (double Tension, double Compression) At(Section section, (IReadOnlyList<(double Y, double Z)> Points, double Iyz) geometry,
        double n, double my, double mz)
    {
        var (iy, iz, iyz) = (section.InertiaY, section.InertiaZ, geometry.Iyz);
        var d = iy * iz - iyz * iyz;
        var a = d > 0 ? (my * iz - mz * iyz) / d : 0;
        var b = d > 0 ? (mz * iy - my * iyz) / d : 0;
        double max = double.NegativeInfinity, min = double.PositiveInfinity;
        foreach (var (y, z) in geometry.Points)
        {
            var s = n / section.Area - a * z - b * y;
            max = Math.Max(max, s);
            min = Math.Min(min, s);
        }

        return (Math.Max(0, max), Math.Min(0, min));
    }

    /// <summary>
    /// Seção na posição <paramref name="x"/> da barra de seção variável (<see cref="Member.SectionAt"/>) e os cantos do
    /// retângulo envolvente interpolados em linha entre as seções vizinhas (altura variável em linha); nulo sem envolvente.
    /// </summary>
    public static (Section Section, (IReadOnlyList<(double Y, double Z)> Points, double Iyz) Geometry)? SectionAt(Member member, double x)
    {
        var profile = member.SectionProfile();
        var i = 0;
        while (i + 2 < profile.Count && x > profile[i + 1].Position)
            i++;
        var (a, b) = (profile[i], profile[i + 1]);
        if (a.Section.Bounds is not { } ba || b.Section.Bounds is not { } bb)
            return null;
        var t = b.Position > a.Position ? Math.Clamp((x - a.Position) / (b.Position - a.Position), 0, 1) : 0;
        double L(double u, double v) => u + t * (v - u);
        var (y0, y1, z0, z1) = (L(ba.YMin, bb.YMin), L(ba.YMax, bb.YMax), L(ba.ZMin, bb.ZMin), L(ba.ZMax, bb.ZMax));
        return (member.SectionAt(x), ([(y0, z0), (y0, z1), (y1, z0), (y1, z1)], 0));
    }

    /// <summary>Extremos de cada barra do documento no estado, amostrada em <paramref name="samples"/> trechos.</summary>
    public static IReadOnlyList<MemberStress> Of(StructuralModel document, ResultState state, int samples = 20)
    {
        if (state.State is not { } result || state.IsEnvelope)
            return [];
        var list = new List<MemberStress>();
        foreach (var m in document.Members)
        {
            if (Geometry(m.Section) is not { } g || !(m.Section.Area > 0))
                continue;
            double tension = 0, compression = 0;
            try
            {
                for (var k = 0; k <= samples; k++)
                {
                    var along = m.Length * k / samples;
                    // Seção variável: a seção e o contorno da própria posição, e não os do início da barra (o máximo pode ficar no vão).
                    var (section, geometry) = m.IsPrismatic ? (m.Section, g) : SectionAt(m, along) ?? throw new InvalidOperationException();
                    var (id, x) = state.Locate(m.Id, along);
                    var f = result.InternalForcesAt(id, x);
                    var (t, c) = At(section, geometry, f.N, f.My, f.Mz);
                    (tension, compression) = (Math.Max(tension, t), Math.Min(compression, c));
                }
            }
            catch (Exception e) when (e is KeyNotFoundException or ArgumentException or InvalidOperationException)
            {
                continue; // barra fora do modelo de análise (tirante desligado, por exemplo) ou seção variável sem contorno
            }

            list.Add(new MemberStress(m.Id, tension, compression));
        }

        return list;
    }
}
