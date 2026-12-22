using Reacao.Core.Model;
using MemberEndForces = Reacao.Connections.Design.MemberEndForces;
using SectionForces = Reacao.Codes.Design.SectionForces;

namespace Reacao.Connections.Model;

public static partial class ConnectionFem
{
    /// <summary>Sobrerresistência padrão do dimensionamento por capacidade: 1,1·γ_ov com γ_ov = 1,25 (EN 1998-1, 6.2).</summary>
    public const double DefaultOverstrength = 1.1 * 1.25;

    /// <summary>
    /// Carga pela resistência da barra (8.8d, "elemento dissipativo" do fluxo de referência): os esforços escolhidos
    /// em <paramref name="components"/> valem a resistência plástica do perfil I de catálogo, vezes
    /// <paramref name="overstrength"/>: N = A·f_y; na flexão forte V = 0,6·f_y·d·t_w e M = Z_x·f_y; na fraca
    /// V = 0,6·f_y·2·b_f·t_f e M = Z_y·f_y; todos positivos nos eixos locais da seção no nó. A torção não entra.
    /// </summary>
    public static MemberLoad CapacityLoad(StructuralModel model, SteelConnection c, int member, ForceComponents components, double overstrength = DefaultOverstrength)
    {
        ArgumentNullException.ThrowIfNull(model);
        ArgumentNullException.ThrowIfNull(c);
        if (!(overstrength > 0))
        {
            throw new ArgumentOutOfRangeException(nameof(overstrength), "A sobrerresistência precisa ser positiva.");
        }

        var m = model.Members.FirstOrDefault(x => x.Id == member) ?? throw new ArgumentException($"Barra {member} fora do modelo.");
        double D(string n) => Design.ConnectionChecks.Dimension(m, n)
            ?? throw new ArgumentException($"Ligação {c.Id}: a barra {member} precisa de perfil I de catálogo.");
        var (d, bf, tw, tf) = (D("d"), D("bf"), D("tw"), D("tf"));
        var fy = overstrength * (Catalogs.Materials.SteelGrades.Find(m.Material.Name)?.Fy ?? 250e3);
        var hw = d - 2 * tf;
        double If(ForceComponents k, double value) => components.HasFlag(k) ? value : 0;
        var (vStrong, vWeak) = (0.6 * fy * d * tw, 0.6 * fy * 2 * bf * tf);
        var (mStrong, mWeak) = ((bf * tf * (d - tf) + tw * hw * hw / 4) * fy, (tf * bf * bf / 2 + hw * tw * tw / 4) * fy);
        // Perfil em pé: alma no z local (flexão forte em M_y); deitado (AxisOnLocalY = Y), o contrário.
        var lying = m.Section.AxisOnLocalY == SectionAxis.Y;
        var s = new SectionForces(0,
            If(ForceComponents.N, (2 * bf * tf + hw * tw) * fy),
            If(ForceComponents.Vy, lying ? vStrong : vWeak),
            If(ForceComponents.Vz, lying ? vWeak : vStrong),
            0,
            If(ForceComponents.My, lying ? mWeak : mStrong),
            If(ForceComponents.Mz, lying ? mStrong : mWeak));
        return At(model, c.Node, new MemberEndForces(member, "capacidade", s));
    }
}
