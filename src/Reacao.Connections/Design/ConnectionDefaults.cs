using Reacao.Core.Model;
using Reacao.Connections.Model;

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
        // U baixo: nas costas da alma não há raio de concordância, e a chapa vai quase até as mesas, se não houver recorte.
        if (model.Members.FirstOrDefault(m => m.Id == supportedMember) is { } beam && WebShape.Of(beam) is { Channel: true } && bolts.EdgeDistance < Edge
            && new ShearPlateConnection(id, node, supportingMember, supportedMember, face, new ConnectionPlate(Plate, 0.090, 0.130, Steel), bolts, Weld) is var tall
            && ConnectionChecks.WebHeight(model, beam, tall) >= tall.Plate.Height)
        {
            bolts = bolts with { Pitch = 0.060, EdgeDistance = Edge };
        }

        var height = Height(bolts);
        ShearPlateConnection Make(double width, double throat)
        {
            var plate = new ConnectionPlate(Plate, width, height, Steel);
            return new(id, node, supportingMember, supportedMember, face, plate, bolts, Weld with { Leg = Math.Max(Weld.Leg, ShearPlateDesign.MinLeg(plate, throat)), Length = height });
        }

        // Viga esconsa: a chapa cresce o que a ponta da viga recua, de 5 em 5 mm.
        var square = Make(0.090, 1);
        var skew = BeamSkew.Of(model, square) is { } turned && turned.Angle <= BeamSkew.Limit + 1e-6 ? turned : null;
        // Viga inclinada: também o que a ponta recua na fila de parafusos mais perto do apoio, depois de 10 mm (o furo fica a 35 mm da ponta).
        var gap = skew?.Gap ?? ConnectionTemplates.Gap;
        var extra = gap - ConnectionTemplates.Gap + Math.Max(0, (BeamSlope.Of(model, square)?.Retreat(bolts, gap) ?? gap) - gap - 0.010);
        return extra > 1e-9 ? Make(0.090 + Math.Ceiling(extra / 0.005 - 1e-6) * 0.005, skew?.Throat ?? 1) : square;
    }

    /// <summary>
    /// Duas cantoneiras L 76 × 8 com uma coluna de parafusos em cada aba, a 45 mm do canto (31 mm da ponta, como nas
    /// tabelas da Gerdau): do eixo à face de dentro da outra aba ficam 37 mm, acima da folga da chave de 3/4"
    /// (<see cref="ConnectionAssembly.Required"/>); a 38 mm do canto ficavam só 30 mm.
    /// </summary>
    public static DoubleAngleConnection DoubleAngle(StructuralModel model, int id, int node, int supportingMember, int supportedMember, SupportFace face = SupportFace.ColumnFlange)
    {
        var bolts = Bolts(model, supportedMember, 1, 0) with { EndDistance = 0.031 };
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
        var depth = (beam is null ? null : ConnectionChecks.Dimension(beam, "d")) ?? 0.300;
        var flange = (beam is null ? null : ConnectionChecks.Dimension(beam, "bf")) ?? 0.150;
        var tf = (beam is null ? null : ConnectionChecks.Dimension(beam, "tf")) ?? 0;
        // A chapa tem a altura da viga: a alma vai soldada na altura livre toda (SCI P358: na chapa de extremidade, a solda da alma vai na altura da chapa),
        // senão a alma junto à solda governa a viga pesada (prédio de 8 pavimentos, 22/12).
        return new(id, node, supportingMember, supportedMember, face, new ConnectionPlate(Plate, Math.Max(flange + 0.020, 0.180), depth, Steel), bolts,
            Weld with { Length = flange }, Weld with { Length = Math.Max(Height(bolts), depth - 2 * tf) });
    }

    /// <summary>
    /// Base tipo 1 com 4 chumbadores de 19 mm a a₁ = 40 mm da face, placa de 25 mm em ASTM A36 com 50 mm a mais que a
    /// mesa do pilar e ao menos 80 mm entre chumbadores (4·d_a, ACI 318-19, 17.9.2), sobre concreto de 25 MPa.
    /// </summary>
    public static ColumnBaseConnection ColumnBase(StructuralModel model, int id, int node, int column)
    {
        ArgumentNullException.ThrowIfNull(model);
        var member = model.Members.FirstOrDefault(m => m.Id == column);
        var bf = (member is null ? null : ConnectionChecks.BaseShape(member)?.Bf) ?? 0.200;
        const double a1 = 0.040;
        return new(id, node, column, 1, 4, 0.019, a1, Math.Max(bf + 0.050 - 2 * a1, 0.080), 0.025, Steel, Steel, 25e3);
    }

    /// <summary>
    /// Emenda com tala de cada mesa na espessura da mesa e na largura dela, 2 × 2 parafusos de cada lado; duas talas na
    /// alma com 80% da espessura da alma (Pfeil, 8. ed., 9.4.2) e uma coluna de parafusos de cada lado.
    /// </summary>
    public static SpliceConnection Splice(StructuralModel model, int id, int node, int memberA, int memberB)
    {
        ArgumentNullException.ThrowIfNull(model);
        var member = model.Members.FirstOrDefault(m => m.Id == memberA);
        double? D(string n) => member is null ? null : ConnectionChecks.Dimension(member, n);
        var (bf, tf, tw) = (D("bf") ?? 0.150, D("tf") ?? 0.0095, D("tw") ?? 0.0063);
        var flangeBolts = new BoltGroup(Bolt, Grade, 2, 2, Math.Max(bf - 2 * Edge, Pitch), Pitch, Edge, 0.040, ThreadsInShearPlane: true);
        var webBolts = Bolts(model, memberA, 1, 0) with { EndDistance = 0.040 };
        return new(id, node, memberA, memberB,
            new ConnectionPlate(tf, 2 * (0.040 + Pitch + Edge), bf, Steel), flangeBolts,
            new ConnectionPlate(Math.Max(0.8 * tw, 0.005), 2 * (0.040 + Edge), Height(webBolts), Steel), webBolts);
    }

    private static BoltGroup Bolts(StructuralModel model, int supportedMember, int columns, double gauge)
    {
        ArgumentNullException.ThrowIfNull(model);
        var beam = model.Members.FirstOrDefault(m => m.Id == supportedMember);
        var web = beam is not null && WebShape.Of(beam) is { } shape ? shape.Depth - 2 * shape.FlangeThickness : 0.280;
        // Viga baixa (W 150): duas linhas a 70 mm não cabem na alma; a 50 mm (3·d_b), com 28 mm de borda (Tabela 16), cabem.
        if (columns == 1 && web < 0.150)
        {
            return new BoltGroup(Bolt, Grade, 2, columns, 0.050, gauge, 0.028, Edge, ThreadsInShearPlane: true);
        }

        var rows = Math.Clamp((int)Math.Floor((0.6 * web - 2 * Edge) / Pitch) + 1, 2, 10);
        return new BoltGroup(Bolt, Grade, rows, columns, Pitch, gauge, Edge, Edge, ThreadsInShearPlane: true);
    }

    private static double Height(BoltGroup g) => (g.Rows - 1) * g.Pitch + 2 * g.EdgeDistance;
}
