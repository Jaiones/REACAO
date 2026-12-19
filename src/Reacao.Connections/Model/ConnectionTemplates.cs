using Reacao.Connections.Design;
using Reacao.Core.Model;

namespace Reacao.Connections.Model;

/// <summary>
/// Modelos prontos da ligação genérica (8.5): a chapa de cisalhamento, as cantoneiras de alma e a chapa de extremidade
/// viram a lista de operações equivalente, para a janela de Ligações mostrar em 3D e o usuário seguir editando.
/// <para>
/// Peças nos eixos locais da viga (perfil em pé, alma no plano x–z), com x a partir do nó. A face do apoio fica a
/// meia altura do pilar (mesa) ou a meia espessura da alma (alma do pilar ou da viga principal), pelo perfil de
/// catálogo; sem catálogo, no nó. Os grupos de parafusos ficam centrados na altura; a posição <c>At</c> de um grupo é
/// o seu centro. Os ids saem 1, 2, 3... na ordem das operações.
/// </para>
/// </summary>
public static class ConnectionTemplates
{
    /// <summary>Folga entre a ponta da viga cortada e a face do apoio (m).</summary>
    public const double Gap = 0.010;

    /// <summary>A ligação genérica equivalente; recusa a genérica e tipos sem modelo pronto.</summary>
    public static GenericConnection ToGeneric(StructuralModel model, SteelConnection c)
    {
        ArgumentNullException.ThrowIfNull(model);
        ArgumentNullException.ThrowIfNull(c);
        var beam = model.Members.FirstOrDefault(m => m.Id == c.SupportedMember)
            ?? throw new ArgumentException($"Ligação {c.Id}: barra {c.SupportedMember} fora do modelo.");
        var support = model.Members.FirstOrDefault(m => m.Id == c.SupportingMember)
            ?? throw new ArgumentException($"Ligação {c.Id}: barra {c.SupportingMember} fora do modelo.");
        var face = (c.Face == SupportFace.ColumnFlange ? ConnectionChecks.Dimension(support, "d") : ConnectionChecks.Dimension(support, "tw")) / 2 ?? 0;
        var tw = ConnectionChecks.Dimension(beam, "tw") ?? 0;
        var b = beam.Id;
        var s = support.Id;

        static PlateOperation Rectangle(int id, double u0, double u1, double v0, double v1, double t, string steel, PartPlacement at) =>
            new(id, new[] { (u0, v0), (u1, v0), (u1, v1), (u0, v1) }, t, steel, at);

        IReadOnlyList<ConnectionOperation> ops = c switch
        {
            ShearPlateConnection p => new ConnectionOperation[]
            {
                new CutOperation(1, b, face + Gap),
                // Chapa encostada num lado da alma (normal −y local: espessura para fora da alma).
                Rectangle(2, face, face + p.Plate.Width, -p.Plate.Height / 2, p.Plate.Height / 2, p.Plate.Thickness, p.Plate.Steel,
                    new PartPlacement(b, 0, -tw / 2, 0, PartPlane.XZ)),
                new BoltOperation(3, p.Bolts, new PartPlacement(b, face + p.Plate.Width - p.Bolts.EndDistance - (p.Bolts.Columns - 1) * p.Bolts.Gauge / 2, 0, 0, PartPlane.XZ), new[] { 2, b }),
                new WeldOperation(4, 2, s, true, p.Weld),
            },
            EndPlateConnection p => new ConnectionOperation[]
            {
                new CutOperation(1, b, face + p.Plate.Thickness),
                Rectangle(2, -p.Plate.Width / 2, p.Plate.Width / 2, -p.Plate.Height / 2, p.Plate.Height / 2, p.Plate.Thickness, p.Plate.Steel,
                    new PartPlacement(b, face, 0, 0, PartPlane.YZ)),
                new BoltOperation(3, p.Bolts, new PartPlacement(b, face, 0, 0, PartPlane.YZ), new[] { 2, s }),
                new WeldOperation(4, 2, b, true, p.FlangeWeld),
                new WeldOperation(5, 2, b, true, p.WebWeld),
            },
            DoubleAngleConnection a => Angles(a, b, s, face, tw),
            _ => throw new ArgumentException($"Ligação {c.Id}: {c.GetType().Name} não tem modelo pronto."),
        };
        return new GenericConnection(c.Id, c.Node, c.SupportingMember, c.SupportedMember, c.Face, ops);
    }

    /// <summary>Cada cantoneira vira duas chapas (aba na viga no plano x–z, aba no apoio no plano y–z), uma de cada lado da alma.</summary>
    private static ConnectionOperation[] Angles(DoubleAngleConnection c, int beam, int support, double face, double tw)
    {
        var a = c.Angles;
        var h = a.Length / 2;
        var ops = new List<ConnectionOperation> { new CutOperation(1, beam, face + Gap) };
        var id = 2;
        var beamLegs = new List<int>();
        foreach (var side in new[] { -1.0, 1.0 })
        {
            // Aba na viga: do canto (face + t; o canto fica com a aba no apoio) até a ponta da aba, encostada na alma. No lado +y a normal −y fica para
            // dentro da alma, então a chapa começa a tw/2 + t e cresce até tw/2.
            var y = side < 0 ? -tw / 2 : tw / 2 + a.Thickness;
            var onBeam = id++;
            ops.Add(new PlateOperation(onBeam, new[] { (face + a.Thickness, -h), (face + a.LegOnBeam, -h), (face + a.LegOnBeam, h), (face + a.Thickness, h) }, a.Thickness, a.Steel,
                new PartPlacement(beam, 0, y, 0, PartPlane.XZ)));
            beamLegs.Add(onBeam);

            // Aba no apoio: encostada na face, do lado de fora da aba na viga.
            var (u0, u1) = side < 0 ? (-tw / 2 - a.LegOnSupport, -tw / 2) : (tw / 2, tw / 2 + a.LegOnSupport);
            var onSupport = id++;
            ops.Add(new PlateOperation(onSupport, new[] { (u0, -h), (u1, -h), (u1, h), (u0, h) }, a.Thickness, a.Steel,
                new PartPlacement(beam, face, 0, 0, PartPlane.YZ)));

            // Parafusos no apoio: centro da coluna de furos a EndDistance da ponta da aba.
            var g = c.SupportBolts;
            var reach = (side < 0 ? u0 : u1) - side * (g.EndDistance + (g.Columns - 1) * g.Gauge / 2);
            ops.Add(new BoltOperation(id++, g, new PartPlacement(beam, face, reach, 0, PartPlane.YZ), new[] { onSupport, support }));
        }

        var bb = c.BeamBolts;
        var x = face + a.LegOnBeam - bb.EndDistance - (bb.Columns - 1) * bb.Gauge / 2;
        ops.Add(new BoltOperation(id, bb, new PartPlacement(beam, x, 0, 0, PartPlane.XZ), new[] { beamLegs[0], beam, beamLegs[1] }));
        return ops.ToArray();
    }
}
