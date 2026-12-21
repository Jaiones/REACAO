using Reacao.Connections.Design;
using Reacao.Core.Model;

namespace Reacao.Connections.Model;

/// <summary>
/// Modelos prontos das ligações clássicas que não têm registro próprio no arquivo (ADR 0164): saem direto como ligação
/// genérica (peças e operações), que o arquivo, a vista 3D e os elementos finitos já entendem.
/// </summary>
public static class ClassicTemplates
{
    /// <summary>Distância da linha de parafusos à face da mesa da viga, acima e abaixo dela (m).</summary>
    public const double RowFromFlange = 0.045;

    /// <summary>Distância da linha de parafusos de fora à borda da chapa estendida (m).</summary>
    public const double EndDistance = 0.045;

    /// <summary>Filetes da viga soldada no pilar, do mais leve ao mais pesado (m).</summary>
    public static readonly IReadOnlyList<double> WeldLegs = new[] { 0.006, 0.008, 0.010, 0.012, 0.014, 0.016 };

    /// <summary>
    /// Chapa de extremidade estendida (ligação rígida parafusada; disposição típica do SCI P398, seção 2, com quatro linhas
    /// como no exemplo C.1): a chapa passa da mesa de cima da viga e leva uma linha de parafusos fora dela, duas linhas
    /// logo abaixo da mesa tracionada, a 90 mm entre si, e uma junto da mesa de baixo, todas com duas colunas. Viga soldada
    /// na chapa pelas mesas e pela alma; na mesa do pilar, enrijecedores do pilar no nível das mesas da viga (no pilar contínuo, o de
    /// cima fica na continuação, com posição negativa, formato 30). No topo do pilar, o pilar sobe até a
    /// borda da chapa e fecha com chapa de topo.
    /// </summary>
    /// <param name="thickness">Espessura da chapa (m).</param>
    /// <param name="bolt">Diâmetro dos parafusos (m).</param>
    public static GenericConnection ExtendedEndPlate(StructuralModel model, int id, int node, int supportingMember, int supportedMember, SupportFace face,
        double thickness = 0.019, double bolt = 0.022, string steel = "ASTM A36", string grade = "ASTM F3125 A325")
    {
        ArgumentNullException.ThrowIfNull(model);
        var beam = model.Members.FirstOrDefault(m => m.Id == supportedMember) ?? throw new ArgumentException($"Ligação {id}: barra {supportedMember} fora do modelo.");
        var support = model.Members.FirstOrDefault(m => m.Id == supportingMember) ?? throw new ArgumentException($"Ligação {id}: barra {supportingMember} fora do modelo.");
        double D(Member m, string n) => ConnectionChecks.Dimension(m, n)
            ?? throw new ArgumentException($"Ligação {id}: a barra {m.Id} precisa de perfil I de catálogo.");
        var (h, bf, tf) = (D(beam, "d"), D(beam, "bf"), D(beam, "tf"));
        var at = face == SupportFace.ColumnFlange ? D(support, "d") / 2 : D(support, "tw") / 2;
        var (b, s) = (beam.Id, support.Id);

        var gauge = bf >= 0.250 ? 0.140 : 0.100;
        var width = bf + 0.040;
        var top = h / 2 + RowFromFlange + EndDistance;
        var bottom = h / 2 + 0.025;
        var rows = new[] { h / 2 + RowFromFlange, h / 2 - tf - RowFromFlange, h / 2 - tf - RowFromFlange - 0.090, -h / 2 + tf + RowFromFlange };
        var layout = new BoltGroup(bolt, grade, 1, 2, 0.090, gauge, (width - gauge) / 2, EndDistance, ThreadsInShearPlane: true);
        var weld = new FilletWeld(thickness > 0.0125 + 1e-9 ? 0.008 : 0.006, bf, 485e3);

        var ops = new List<ConnectionOperation>
        {
            new CutOperation(1, b, at + thickness),
            PlateOperation.Rectangle(2, width, top + bottom, thickness, steel, new PartPlacement(b, at, 0, (top - bottom) / 2, PartPlane.YZ)),
        };
        var next = 3;
        foreach (var z in rows)
        {
            ops.Add(new BoltOperation(next++, layout, new PartPlacement(b, at, 0, z, PartPlane.YZ), new[] { 2, -s }));
        }

        ops.Add(new WeldOperation(next++, 2, b, true, weld with { Length = 2 * bf }));
        ops.Add(new WeldOperation(next++, 2, b, true, weld with { Length = 2 * (h - 2 * tf) }));

        if (face == SupportFace.ColumnFlange)
        {
            // Enrijecedores do pilar nas mesas da viga, medidos da ponta do pilar (o nó, ou a ponta prolongada no topo).
            var columnTop = ConnectionTemplates.ColumnTop(model, node, support);
            var extend = columnTop ? top : 0;
            if (columnTop)
            {
                ops.Add(new ExtendOperation(next++, s, extend));
                ops.Add(new StiffenerOperation(next++, s, thickness / 2, thickness, 0, steel, PartSide.Front, true));
            }

            ColumnStiffeners(model, node, support, ops, next, extend, h, tf, thickness, steel);
        }

        return new GenericConnection(id, node, supportingMember, supportedMember, face, ops);
    }

    /// <summary>
    /// Viga soldada direto na mesa do pilar (ligação rígida soldada; SCI P398, apêndice F): a viga cortada na face da mesa
    /// do pilar, filete em volta das mesas e dos dois lados da alma (formato 30, a barra como peça soldada) e enrijecedores
    /// do pilar no nível das mesas da viga. Só com o pilar passando pelo nó; no topo do pilar segue a chapa estendida.
    /// </summary>
    /// <param name="leg">Perna do filete (m).</param>
    public static GenericConnection WeldedBeam(StructuralModel model, int id, int node, int supportingMember, int supportedMember, double leg = 0.008,
        string steel = "ASTM A36")
    {
        ArgumentNullException.ThrowIfNull(model);
        var beam = model.Members.FirstOrDefault(m => m.Id == supportedMember) ?? throw new ArgumentException($"Ligação {id}: barra {supportedMember} fora do modelo.");
        var support = model.Members.FirstOrDefault(m => m.Id == supportingMember) ?? throw new ArgumentException($"Ligação {id}: barra {supportingMember} fora do modelo.");
        double D(Member m, string n) => ConnectionChecks.Dimension(m, n)
            ?? throw new ArgumentException($"Ligação {id}: a barra {m.Id} precisa de perfil I de catálogo.");
        var (h, bf, tf, tw) = (D(beam, "d"), D(beam, "bf"), D(beam, "tf"), D(beam, "tw"));
        var weld = new FilletWeld(leg, 0, 485e3);
        var ops = new List<ConnectionOperation>
        {
            new CutOperation(1, beam.Id, D(support, "d") / 2),
            // Mesas: por fora e por dentro (a parte de dentro menos a alma); alma: dos dois lados, entre as mesas.
            new WeldOperation(2, -beam.Id, support.Id, true, weld with { Length = 4 * bf - 2 * tw }),
            new WeldOperation(3, -beam.Id, support.Id, true, weld with { Length = 2 * (h - 2 * tf) }),
        };
        ColumnStiffeners(model, node, support, ops, 4, 0, h, tf, 0, steel);
        return new GenericConnection(id, node, supportingMember, supportedMember, SupportFace.ColumnFlange, ops);
    }

    /// <summary>Folga entre a ponta da viga e a peça do apoio nas ligações de assento e de tê (m).</summary>
    public const double Gap = 0.010;

    /// <summary>
    /// Cantoneira de assento com cantoneira de topo (articulada parafusada; Hogan e Thomas, ASI 4. ed., e Tamboli): a viga,
    /// afastada da face do pilar, apoia a mesa de baixo numa cantoneira de 150 × 100 mm parafusada no pilar e na mesa, e
    /// a mesa de cima fica presa por uma cantoneira de 100 × 100 × 8 mm só para a estabilidade. Cada cantoneira são duas
    /// chapas soldadas entre si (a aba de pé termina na de deitar). Só na mesa do pilar.
    /// </summary>
    /// <param name="thickness">Espessura da cantoneira de assento (m).</param>
    /// <param name="bolt">Diâmetro dos parafusos (m).</param>
    public static GenericConnection SeatedAngle(StructuralModel model, int id, int node, int supportingMember, int supportedMember,
        double thickness = 0.0125, double bolt = 0.020, string steel = "ASTM A36", string grade = "ASTM F3125 A325")
    {
        ArgumentNullException.ThrowIfNull(model);
        var (beam, support) = Members(model, id, supportingMember, supportedMember);
        double D(Member m, string n) => ConnectionChecks.Dimension(m, n)
            ?? throw new ArgumentException($"Ligação {id}: a barra {m.Id} precisa de perfil I de catálogo.");
        var (h, bf) = (D(beam, "d"), D(beam, "bf"));
        var at = D(support, "d") / 2;
        var (b, s) = (beam.Id, support.Id);
        var width = Math.Max(bf, 0.160);
        var gauge = Math.Min(0.100, width - 0.070);
        var flangeGauge = Math.Min(0.100, bf - 0.060);
        BoltGroup Across(double g, double w) => new(bolt, grade, 1, 2, 0, g, 0.035, (w - g) / 2, ThreadsInShearPlane: true);
        BoltGroup Along(double g) => new(bolt, grade, 2, 1, g, 0, (bf - g) / 2, 0.035, ThreadsInShearPlane: true);

        var ops = new List<ConnectionOperation> { new CutOperation(1, b, at + Gap) };
        var next = 2;
        // Assento (aba de pé 150, deitada 100) embaixo e cantoneira de topo (100 × 100 × 8) em cima.
        foreach (var (up, leg, flat, t) in new[] { (-1, 0.150, 0.100, thickness), (1, 0.100, 0.100, 0.008) })
        {
            var face = up * h / 2;
            var (standing, lying) = (next, next + 1);
            ops.Add(PlateOperation.Rectangle(standing, width, leg - t, t, steel,
                new PartPlacement(b, at, 0, face + up * (t + (leg - t) / 2), PartPlane.YZ)));
            // A aba deitada encosta na mesa: embaixo dela no assento, em cima dela no topo.
            ops.Add(PlateOperation.Rectangle(lying, flat, width, t, steel,
                new PartPlacement(b, at + flat / 2, 0, up < 0 ? face - t : face, PartPlane.XY)));
            ops.Add(new ContactOperation(next + 2, standing, lying, ContactKind.Welded));
            ops.Add(new BoltOperation(next + 3, Across(gauge, width), new PartPlacement(b, at, 0, face + up * (t + (leg - t) / 2), PartPlane.YZ), new[] { standing, -s }));
            ops.Add(new BoltOperation(next + 4, Along(flangeGauge), new PartPlacement(b, at + (flat + Gap) / 2, 0, face, PartPlane.XY), new[] { lying, -b }));
            next += 5;
        }

        return new GenericConnection(id, node, supportingMember, supportedMember, SupportFace.ColumnFlange, ops);
    }

    /// <summary>
    /// Tê parafusado (articulada parafusada; Tamboli, Handbook of Structural Steel Connection Design and Details): a
    /// mesa do tê no apoio com duas colunas de parafusos e a alma do tê de um lado da alma da viga com uma coluna, as
    /// linhas como na chapa de cisalhamento. O tê são duas chapas soldadas entre si.
    /// </summary>
    /// <param name="thickness">Espessura da mesa e da alma do tê (m).</param>
    /// <param name="bolt">Diâmetro dos parafusos (m).</param>
    public static GenericConnection Tee(StructuralModel model, int id, int node, int supportingMember, int supportedMember, SupportFace face,
        double thickness = 0.0095, double bolt = 0.020, string steel = "ASTM A36", string grade = "ASTM F3125 A325")
    {
        ArgumentNullException.ThrowIfNull(model);
        var (beam, support) = Members(model, id, supportingMember, supportedMember);
        double D(Member m, string n) => ConnectionChecks.Dimension(m, n)
            ?? throw new ArgumentException($"Ligação {id}: a barra {m.Id} precisa de perfil I de catálogo.");
        var tw = D(beam, "tw");
        var at = face == SupportFace.ColumnFlange ? D(support, "d") / 2 : D(support, "tw") / 2;
        var (b, s) = (beam.Id, support.Id);
        var rows = ConnectionDefaults.ShearPlate(model, id, node, supportingMember, supportedMember, face).Bolts with { Diameter = bolt, Grade = grade };
        var height = 2 * rows.EdgeDistance + (rows.Rows - 1) * rows.Pitch;
        const double width = 0.150, gauge = 0.090, stem = 0.100;
        var ops = new List<ConnectionOperation>
        {
            new CutOperation(1, b, at + thickness + Gap),
            PlateOperation.Rectangle(2, width, height, thickness, steel, new PartPlacement(b, at, 0, 0, PartPlane.YZ)),
            // Alma do tê encostada na alma da viga, do lado +y (a normal do plano x–z aponta para −y).
            PlateOperation.Rectangle(3, stem, height, thickness, steel, new PartPlacement(b, at + thickness + stem / 2, tw / 2 + thickness, 0, PartPlane.XZ)),
            new ContactOperation(4, 2, 3, ContactKind.Welded),
            new BoltOperation(5, rows with { Columns = 2, Gauge = gauge, EndDistance = (width - gauge) / 2 }, new PartPlacement(b, at, 0, 0, PartPlane.YZ), new[] { 2, -s }),
            new BoltOperation(6, rows with { Columns = 1, Gauge = 0 }, new PartPlacement(b, at + thickness + stem - 0.035, 0, 0, PartPlane.XZ), new[] { 3, -b }),
        };
        return new GenericConnection(id, node, supportingMember, supportedMember, face, ops);
    }

    private static (Member Beam, Member Support) Members(StructuralModel model, int id, int supportingMember, int supportedMember) =>
        (model.Members.FirstOrDefault(m => m.Id == supportedMember) ?? throw new ArgumentException($"Ligação {id}: barra {supportedMember} fora do modelo."),
         model.Members.FirstOrDefault(m => m.Id == supportingMember) ?? throw new ArgumentException($"Ligação {id}: barra {supportingMember} fora do modelo."));

    /// <summary>
    /// Enrijecedores do pilar no nível das mesas da viga, com a posição medida da ponta do pilar (o nó, ou a ponta
    /// prolongada em <paramref name="extend"/> no topo) ao longo dele; do outro lado do nó, na continuação, a posição fica
    /// negativa (formato 30). Os que cairiam na chapa da ponta ficam de fora.
    /// </summary>
    private static void ColumnStiffeners(StructuralModel model, int node, Member support, List<ConnectionOperation> ops, int next, double extend,
        double h, double tf, double clear, string steel)
    {
        var columnTop = ConnectionTemplates.ColumnTop(model, node, support);
        var far = support.Start.Id == node ? support.End : support.Start;
        var here = model.Nodes.First(n => n.Id == node);
        var down = far.Z < here.Z ? 1 : -1; // a barra de apoio desce do nó: a posição cresce para baixo
        foreach (var level in new[] { h / 2 - tf / 2, -h / 2 + tf / 2 })
        {
            var position = extend - down * level;
            if (position > clear + 1e-9 || (!columnTop && position < -clear - 1e-9))
            {
                ops.Add(new StiffenerOperation(next++, support.Id, position, Math.Max(tf, 0.008), 0.015, steel, PartSide.Front, true));
            }
        }
    }
}
