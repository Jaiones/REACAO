using Reacao.Core.Model;

namespace Reacao.Connections.Design;

/// <summary>
/// Valores iniciais de cada tipo de ligação viga-pilar, para a janela de Ligações (8.4) propor e o usuário ajustar.
/// Parafusos ASTM A325 de 16 mm a 70 mm, chapas e cantoneiras em ASTM A36, filete de 6 mm com E70XX. O número de
/// linhas sai da altura da alma da viga de catálogo (cerca de 60%); sem perfil de catálogo, supõe viga de 300 mm.
/// Não é dimensionamento: a ligação proposta ainda passa por <see cref="ConnectionChecks"/>.
/// </summary>
public static class ConnectionDefaults
{
    private const double Bolt = 0.016, Pitch = 0.070, Edge = 0.035, Plate = 0.0095;
    private const string Grade = "ASTM F3125 A325", Steel = "ASTM A36";
    private static readonly FilletWeld Weld = new(0.006, 0.1, 485e3);

    /// <summary>Chapa de cisalhamento de 9,5 mm com uma coluna de parafusos.</summary>
    public static ShearPlateConnection ShearPlate(StructuralModel model, int id, int node, int supportingMember, int supportedMember, SupportFace face = SupportFace.ColumnFlange)
    {
        var bolts = Bolts(model, supportedMember, 1, 0);
        var height = Height(bolts);
        return new(id, node, supportingMember, supportedMember, face, new ConnectionPlate(Plate, 0.090, height, Steel), bolts, Weld with { Length = height });
    }

    /// <summary>Duas cantoneiras L 76 × 8 com uma coluna de parafusos em cada aba.</summary>
    public static DoubleAngleConnection DoubleAngle(StructuralModel model, int id, int node, int supportingMember, int supportedMember, SupportFace face = SupportFace.ColumnFlange)
    {
        var bolts = Bolts(model, supportedMember, 1, 0) with { EndDistance = 0.038 };
        return new(id, node, supportingMember, supportedMember, face, new AngleCleat(0.076, 0.076, 0.008, Height(bolts), Steel), bolts, bolts);
    }

    /// <summary>
    /// Chapa de extremidade de 9,5 mm na altura da viga e 20 mm mais larga que a mesa (no mínimo 180 mm), soldada nas
    /// mesas e na alma, com duas colunas de parafusos a 100 mm na altura da alma.
    /// </summary>
    public static EndPlateConnection EndPlate(StructuralModel model, int id, int node, int supportingMember, int supportedMember, SupportFace face = SupportFace.ColumnFlange)
    {
        var bolts = Bolts(model, supportedMember, 2, 0.100);
        var beam = model.Members.FirstOrDefault(m => m.Id == supportedMember);
        var depth = (beam is null ? null : ConnectionChecks.Thickness(beam, "d")) ?? 0.300;
        var flange = (beam is null ? null : ConnectionChecks.Thickness(beam, "bf")) ?? 0.150;
        return new(id, node, supportingMember, supportedMember, face, new ConnectionPlate(Plate, Math.Max(flange + 0.020, 0.180), depth, Steel), bolts,
            Weld with { Length = flange }, Weld with { Length = Height(bolts) });
    }

    private static BoltGroup Bolts(StructuralModel model, int supportedMember, int columns, double gauge)
    {
        ArgumentNullException.ThrowIfNull(model);
        var beam = model.Members.FirstOrDefault(m => m.Id == supportedMember);
        var depth = beam is null ? null : ConnectionChecks.Thickness(beam, "d");
        var flange = beam is null ? null : ConnectionChecks.Thickness(beam, "tf");
        var web = (depth ?? 0.300) - 2 * (flange ?? 0.010);
        var rows = Math.Clamp((int)Math.Floor((0.6 * web - 2 * Edge) / Pitch) + 1, 2, 10);
        return new BoltGroup(Bolt, Grade, rows, columns, Pitch, gauge, Edge, Edge, ThreadsInShearPlane: true);
    }

    private static double Height(BoltGroup g) => (g.Rows - 1) * g.Pitch + 2 * g.EdgeDistance;
}
