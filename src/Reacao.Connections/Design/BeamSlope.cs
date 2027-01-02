using Reacao.Connections.Model;
using Reacao.Core.Model;

namespace Reacao.Connections.Design;

/// <summary>
/// Viga inclinada na chapa de cisalhamento: a borda soldada da chapa e a ponta da viga ficam no plano da face do apoio, e os parafusos
/// seguem o eixo da viga. A linha de cima ou a de baixo fica mais perto da ponta, e a chapa cresce o que ela recua.
/// </summary>
/// <param name="Angle">Inclinação em relação à normal da face, positiva se a viga sobe a partir do apoio (rad).</param>
public sealed record BeamSlope(double Angle)
{
    /// <summary>Até 1° vale a chapa no esquadro, como na chapa de extremidade.</summary>
    private const double Level = Math.PI / 180;

    /// <summary>Do eixo da viga a um ponto <paramref name="height"/> acima ou abaixo dele, quanto a face avança ao longo da viga (m).</summary>
    public double Lean(double height) => height * Math.Abs(Math.Tan(Angle));

    /// <summary>Da face do apoio, no eixo da viga, à ponta dela na altura da fila de parafusos mais perto (m), com a folga <paramref name="gap"/> do esquadro.</summary>
    public double Retreat(BoltGroup bolts, double gap)
    {
        ArgumentNullException.ThrowIfNull(bolts);
        return gap / Math.Cos(Angle) + Lean((bolts.Rows - 1) * bolts.Pitch / 2);
    }

    /// <summary>A parcela paralela à face do apoio da reação com cortante e normal na viga, do lado seguro (kN).</summary>
    public double Along(double shear, double axial) => shear * Math.Cos(Angle) + Math.Abs(axial * Math.Sin(Angle));

    /// <summary>A inclinação da viga da ligação; nula na viga em nível com a normal da face, ou se a ligação não é a chapa de cisalhamento.</summary>
    public static BeamSlope? Of(StructuralModel model, SteelConnection c)
    {
        ArgumentNullException.ThrowIfNull(model);
        return c is ShearPlateConnection && model.Members.FirstOrDefault(m => m.Id == c.SupportingMember) is { } support
            && model.Members.FirstOrDefault(m => m.Id == c.SupportedMember) is { } beam ? Of(model, c.Node, support, beam, c.Face) : null;
    }

    /// <inheritdoc cref="Of(StructuralModel, SteelConnection)"/>
    internal static BeamSlope? Of(StructuralModel model, int node, Member support, Member beam, SupportFace face)
    {
        var s = ConnectionGeometry.Frame(model, node, new PartPlacement(support.Id, 0, 0, 0, PartPlane.XY));
        var b = ConnectionGeometry.Frame(model, node, new PartPlacement(beam.Id, 0, 0, 0, PartPlane.XY));
        // Paralela à face no plano da viga: o eixo do pilar, ou a altura da viga principal.
        var up = face != SupportFace.GirderWeb ? s.U : support.Section.AxisOnLocalY == SectionAxis.Y ? s.V : s.N;
        up *= Math.Sign(Vector3.Dot(up, b.N)) is 0 or 1 ? 1 : -1;
        var angle = Math.Asin(Math.Clamp(Vector3.Dot(b.U, up), -1, 1));
        return Math.Abs(angle) <= Level || beam.Section.AxisOnLocalY == SectionAxis.Y ? null : new(angle);
    }
}
