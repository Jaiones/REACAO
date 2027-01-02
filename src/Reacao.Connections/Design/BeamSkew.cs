using System.Globalization;
using Reacao.Connections.Model;
using Reacao.Core.Model;

namespace Reacao.Connections.Design;

/// <summary>
/// Viga esconsa: chega torta em planta à face do apoio. A ponta é cortada reto e afastada até a quina da mesa não encostar
/// nele, a chapa cresce junto, e a garganta do filete diminui do lado obtuso.
/// </summary>
/// <param name="Angle">Ângulo em planta entre a viga e a normal da face do apoio (rad).</param>
/// <param name="Gap">Da raiz da chapa, na face do apoio, à ponta da viga, medido ao longo dela (m).</param>
public sealed record BeamSkew(double Angle, double Gap)
{
    /// <summary>Até 2° vale o modelo no esquadro (tolerância de montagem).</summary>
    private const double Square = 2 * Math.PI / 180;

    /// <summary>Acima de 30° as faces do filete saem de 60° a 120° (EN 1993-1-8, 4.3.2.1).</summary>
    public const double Limit = 30 * Math.PI / 180;

    /// <summary>A mais na largura da peça, em relação à viga no esquadro (m).</summary>
    public double Extra => Gap - ConnectionTemplates.Gap;

    /// <summary>Garganta do filete do lado obtuso sobre a do filete no esquadro: cos[(90° + θ)/2]/cos 45°.</summary>
    public double Throat => Math.Cos((Math.PI / 2 + Angle) / 2) / Math.Cos(Math.PI / 4);

    /// <summary>A obliquidade da viga da ligação; nula no esquadro, no pilar tubular ou sem perfil I de catálogo.</summary>
    public static BeamSkew? Of(StructuralModel model, SteelConnection c)
    {
        ArgumentNullException.ThrowIfNull(model);
        ArgumentNullException.ThrowIfNull(c);
        return model.Members.FirstOrDefault(m => m.Id == c.SupportingMember) is { } support && model.Members.FirstOrDefault(m => m.Id == c.SupportedMember) is { } beam
            ? Of(model, c.Node, support, beam, c.Face) : null;
    }

    /// <inheritdoc cref="Of(StructuralModel, SteelConnection)"/>
    internal static BeamSkew? Of(StructuralModel model, int node, Member support, Member beam, SupportFace face)
    {
        double? D(Member m, string n) => ConnectionChecks.Dimension(m, n);
        if (D(beam, "bf") is not { } bf || (D(support, "d"), D(support, "bf"), D(support, "tf"), D(support, "tw")) is not ({ } d, { } bs, { } tf, { } tw))
            return null;
        var s = ConnectionGeometry.Frame(model, node, new PartPlacement(support.Id, 0, 0, 0, PartPlane.XY));
        var along = ConnectionGeometry.Frame(model, node, new PartPlacement(beam.Id, 0, 0, 0, PartPlane.XY)).U;
        // Normal da face (y local na alma do perfil em pé, z local na mesa) e a horizontal no plano dela.
        var n = (face != SupportFace.ColumnFlange) == (support.Section.AxisOnLocalY != SectionAxis.Y) ? s.V : s.N;
        var side = face == SupportFace.GirderWeb ? s.U : Vector3.Cross(s.U, n);
        var angle = Math.Atan2(Math.Abs(Vector3.Dot(along, side)), Math.Abs(Vector3.Dot(along, n)));
        // Além de 45° no pilar a face gravada não é a que a viga encontra (o gerador sempre pega a mais próxima): não é obliquidade.
        if (angle <= Square || face != SupportFace.GirderWeb && angle > Math.PI / 4 + 0.01)
            return null;
        var (sin, cos) = Math.SinCos(angle);
        var clear = ConnectionTemplates.Gap;
        // Entre as mesas do pilar a viga torta bate na mesa do lado: a ponta para antes delas.
        if (face == SupportFace.ColumnWeb && (bs - tw) / 2 * Math.Tan(angle) + bf / 2 / cos > d / 2 - tf)
            clear += (bs - tw) / 2;
        return new(angle, (clear + bf / 2 * sin) / cos);
    }

    /// <summary>Por que a ligação não serve para a viga esconsa; nulo se serve (chapa de cisalhamento, ou chapa de extremidade na mesa, até 30°).</summary>
    public static string? Problem(StructuralModel model, SteelConnection c)
    {
        if (c is not (ShearPlateConnection or DoubleAngleConnection or EndPlateConnection) || Of(model, c) is not { } skew)
            return null;
        return Steep(skew) ?? (c is DoubleAngleConnection || c is EndPlateConnection && c.Face != SupportFace.ColumnFlange
            ? $"viga esconsa ({Degrees(skew)} com a normal da face do apoio): a peça no esquadro não encosta no apoio; use a chapa de cisalhamento" : null);
    }

    /// <summary>O motivo da viga além do limite do filete; nulo dentro dele.</summary>
    private static string? Steep(BeamSkew skew) => skew.Angle <= Limit + 1e-6 ? null
        : $"viga esconsa ({Degrees(skew)} com a normal da face do apoio): acima de 30° o filete da chapa sai da faixa de 60° a 120° (EN 1993-1-8, 4.3.2.1); use a cantoneira dobrada";

    /// <summary>O motivo da viga que nem a cantoneira dobrada liga (<see cref="ClassicTemplates.SkewedClipAngle"/>, até 60°); nulo se liga.</summary>
    internal static string? TooSteep(BeamSkew skew) => skew.Angle <= Math.PI / 3 - 1e-6 ? null
        : $"viga esconsa ({Degrees(skew)} com a normal da face do apoio): acima de 60° não há modelo pronto; modele a ligação";

    internal static string Degrees(BeamSkew skew) => (skew.Angle * 180 / Math.PI).ToString("0", CultureInfo.InvariantCulture) + "°";
}
