using Reacao.Connections.Design;
using Reacao.Core.Model;

namespace Reacao.Connections.Model;

/// <summary>
/// Modelos prontos da ligação genérica (8.5): a chapa de cisalhamento, as cantoneiras de alma, a chapa de extremidade, a emenda e a base de pilar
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

    /// <summary>
    /// Chapa retangular de u0..u1 × v0..v1 no plano de <paramref name="at"/>, gravada como retângulo centrado (formato
    /// 25, para a tela mostrar largura e altura) com a origem levada ao centro.
    /// </summary>
    private static PlateOperation Rectangle(int id, double u0, double u1, double v0, double v1, double t, string steel, PartPlacement at)
    {
        var (cu, cv) = ((u0 + u1) / 2, (v0 + v1) / 2);
        // Frame: XY → (x, y), XZ → (x, z), YZ → (y, z); os modelos prontos não giram a chapa no plano.
        var center = at.Plane switch
        {
            PartPlane.XY => at with { X = at.X + cu, Y = at.Y + cv },
            PartPlane.XZ => at with { X = at.X + cu, Z = at.Z + cv },
            _ => at with { Y = at.Y + cu, Z = at.Z + cv },
        };
        return at.Rotation == 0
            ? PlateOperation.Rectangle(id, u1 - u0, v1 - v0, t, steel, center)
            : new PlateOperation(id, new[] { (u0, v0), (u1, v0), (u1, v1), (u0, v1) }, t, steel, at);
    }

    /// <summary>A ligação genérica equivalente; recusa a genérica e tipos sem modelo pronto.</summary>
    public static GenericConnection ToGeneric(StructuralModel model, SteelConnection c)
    {
        ArgumentNullException.ThrowIfNull(model);
        ArgumentNullException.ThrowIfNull(c);
        if (c is SpliceConnection sp)
        {
            return new GenericConnection(c.Id, c.Node, sp.MemberA, sp.MemberB, c.Face, Splice(model, sp));
        }

        if (c is ColumnBaseConnection cb)
        {
            return new GenericConnection(c.Id, c.Node, 0, cb.Column, c.Face, Base(model, cb));
        }

        var beam = model.Members.FirstOrDefault(m => m.Id == c.SupportedMember)
            ?? throw new ArgumentException($"Ligação {c.Id}: barra {c.SupportedMember} fora do modelo.");
        var support = model.Members.FirstOrDefault(m => m.Id == c.SupportingMember)
            ?? throw new ArgumentException($"Ligação {c.Id}: barra {c.SupportingMember} fora do modelo.");
        var face = ConnectionChecks.TubeColumn(support) is { } tube ? ConnectionChecks.TubeFace(support, tube, ConnectionGeometry.Frame(model, c.Node, new PartPlacement(beam.Id, 0, 0, 0, PartPlane.XY)).U)
            : (c.Face == SupportFace.ColumnFlange ? ConnectionChecks.Dimension(support, "d") : ConnectionChecks.Dimension(support, "tw")) / 2 ?? 0;
        var tw = ConnectionChecks.Dimension(beam, "tw") ?? 0;
        var shape = WebShape.Of(beam);
        if (c.Face == SupportFace.GirderWeb && WebShape.Of(support) is { Channel: true } girder)
        {
            face = girder.Facing(model, c.Node, support, beam).Face;
        }

        var b = beam.Id;
        var s = support.Id;


        if (c is EndPlateConnection skew && c.Face == SupportFace.ColumnFlange && SkewedEndPlate(model, skew, beam, support, face) is { } skewed)
        {
            return new GenericConnection(c.Id, c.Node, c.SupportingMember, c.SupportedMember, c.Face, skewed);
        }

        var gap = Gap;
        if (c is ShearPlateConnection && BeamSkew.Of(model, c) is { } angled)
        {
            // Viga esconsa: o eixo dela fura a face do apoio mais longe, e a ponta recua até a quina da mesa passar.
            (face, gap) = (face / Math.Cos(angled.Angle), angled.Gap);
        }

        var slope = BeamSlope.Of(model, c);
        face /= Math.Cos(slope?.Angle ?? 0);
        IReadOnlyList<ConnectionOperation> ops = c switch
        {
            ShearPlateConnection p when slope is not null => Sloped(p, slope, b, s, face, gap, shape is { Channel: true } w ? w.Back : -tw / 2, shape is { Channel: true }),
            ShearPlateConnection p => new ConnectionOperation[]
            {
                // Alma da principal U além do eixo dela: a viga passa do nó.
                face + gap >= 0 ? new CutOperation(1, b, face + gap) : new ExtendOperation(1, b, -(face + gap)),
                // Chapa encostada num lado da alma (normal −y local: espessura para fora da alma); nas costas do U, para o lado delas.
                Rectangle(2, face, face + p.Plate.Width, -p.Plate.Height / 2, p.Plate.Height / 2, p.Plate.Thickness, p.Plate.Steel,
                    new PartPlacement(b, 0, shape is { Channel: true } u ? u.Back + (u.Back > 0 ? p.Plate.Thickness : 0) : -tw / 2, 0, PartPlane.XZ)),
                new BoltOperation(3, p.Bolts, new PartPlacement(b, face + p.Plate.Width - p.Bolts.EndDistance - (p.Bolts.Columns - 1) * p.Bolts.Gauge / 2, shape is { Channel: true } v ? v.Back : 0, 0, PartPlane.XZ), new[] { 2, -b }),
                new WeldOperation(4, 2, s, true, p.Weld),
            },
            EndPlateConnection p => new ConnectionOperation[]
            {
                new CutOperation(1, b, face + p.Plate.Thickness),
                Rectangle(2, -p.Plate.Width / 2, p.Plate.Width / 2, -p.Plate.Height / 2, p.Plate.Height / 2, p.Plate.Thickness, p.Plate.Steel,
                    new PartPlacement(b, face, 0, 0, PartPlane.YZ)),
                new BoltOperation(3, p.Bolts, new PartPlacement(b, face, 0, 0, PartPlane.YZ), new[] { 2, -s }),
                new WeldOperation(4, 2, b, true, p.FlangeWeld),
                new WeldOperation(5, 2, b, true, p.WebWeld),
            }.Concat(ColumnTop(model, c.Node, support) && c.Face == SupportFace.ColumnFlange
                // Topo do pilar: o pilar sobe até a borda de cima da chapa (formato 28) e fecha com uma chapa de topo
                // entre as mesas, rente à ponta, da espessura da chapa de extremidade.
                ? new ConnectionOperation[]
                {
                    new ExtendOperation(6, s, p.Plate.Height / 2),
                    new StiffenerOperation(7, s, p.Plate.Thickness / 2, p.Plate.Thickness, 0, p.Plate.Steel, PartSide.Front, true),
                }
                : []).ToArray(),
            DoubleAngleConnection a => Angles(a, b, s, face, tw),
            _ => throw new ArgumentException($"Ligação {c.Id}: {c.GetType().Name} não tem modelo pronto."),
        };
        if (BeamNotch.Of(model, c) is { } notch)
        {
            var next = ops.Max(o => o.Id) + 1;
            ops = [.. ops, .. new[] { (Depth: notch.Top, Top: true), (Depth: notch.Bottom, Top: false) }.Where(x => x.Depth > 0)
                .Select((x, i) => new CopeOperation(next + i, b, notch.Length, x.Depth, x.Top))];
        }

        if (c.Face == SupportFace.GirderWeb && !model.Members.Any(m => m != support && (m.Start.Id == c.Node || m.End.Id == c.Node)
            && Vector3.Dot(BracingTemplates.Direction(m, c.Node), BracingTemplates.Direction(support, c.Node)) < -0.99))
        {
            // Viga de borda na ponta do balanço: a alma segue até cobrir a mesa da viga e as cantoneiras.
            var reach = Math.Max(shape?.HalfWidth ?? 0, c is DoubleAngleConnection l ? tw / 2 + l.Angles.LegOnSupport : 0);
            ops = [.. ops, new ExtendOperation(ops.Max(o => o.Id) + 1, s, reach + Gap)];
        }

        return CoverColumnTop(model, new GenericConnection(c.Id, c.Node, c.SupportingMember, c.SupportedMember, c.Face, ops));
    }

    /// <summary>
    /// Chapa de cisalhamento de viga inclinada: a borda soldada fica no plano da face do apoio, as outras seguem a viga, e a ponta da viga é
    /// cortada paralela à face.
    /// </summary>
    private static ConnectionOperation[] Sloped(ShearPlateConnection p, BeamSlope slope, int beam, int support, double face, double gap, double web, bool channel)
    {
        var (half, tan, end) = (p.Plate.Height / 2, Math.Tan(slope.Angle), face + p.Plate.Width);
        IReadOnlyList<(double U, double V)> outline = [(face - half * tan, -half), (end, -half), (end, half), (face + half * tan, half)];
        return
        [
            new ReferencePlaneOperation(1, new PartPlacement(beam, face + gap / Math.Cos(slope.Angle), 0, 0, PartPlane.YZ) { Tilt = slope.Angle }) { Name = "Ponta da viga, paralela ao apoio" },
            new PlateOperation(2, outline, p.Plate.Thickness, p.Plate.Steel, new PartPlacement(beam, 0, web > 0 ? web + p.Plate.Thickness : web, 0, PartPlane.XZ)) { Shape = PlateShape.Polygon },
            new BoltOperation(3, p.Bolts, new PartPlacement(beam, end - p.Bolts.EndDistance - (p.Bolts.Columns - 1) * p.Bolts.Gauge / 2, channel ? web : 0, 0, PartPlane.XZ), new[] { 2, -beam }),
            new WeldOperation(4, 2, support, true, p.Weld),
            new CutOperation(5, beam, 0) { Part = 1 },
        ];
    }

    /// <summary>
    /// Chapa de extremidade de viga inclinada (mais de 1° fora da normal da mesa): a chapa fica no plano da mesa do pilar,
    /// encostada nela e centrada onde o eixo da viga a encontra, com a altura da viga projetada (d/cos θ); os parafusos
    /// ficam perpendiculares à mesa e a viga termina rente à chapa, cortada pelo plano dela (formato 29). Nulo = viga
    /// perpendicular à mesa (modelo de sempre).
    /// </summary>
    private static ConnectionOperation[]? SkewedEndPlate(StructuralModel model, EndPlateConnection p, Member beam, Member support, double face)
    {
        var (b, s) = (beam.Id, support.Id);
        var local = ConnectionGeometry.Frame(model, p.Node, new PartPlacement(s, 0, 0, 0, PartPlane.XY));
        // Mesa do pilar: normal no z local (perfil em pé) ou no y local (deitado); a chapa fica no plano da mesa.
        var lying = support.Section.AxisOnLocalY == SectionAxis.Y;
        var plane = lying ? PartPlane.XZ : PartPlane.XY;
        var normal = lying ? local.V * -1 : local.N;
        var along = ConnectionGeometry.Frame(model, p.Node, new PartPlacement(b, 0, 0, 0, PartPlane.YZ)).N;
        var cos = Vector3.Dot(along, normal);
        if (Math.Abs(cos) > Math.Cos(Math.PI / 180) || Math.Abs(cos) < 0.1)
        {
            return null;
        }

        // Ponto em que o eixo da viga fura a face da mesa; a chapa cresce na normal da mesa para fora (do lado da viga).
        var side = Math.Sign(cos);
        var hit = along * (face / Math.Abs(cos));
        var origin = side > 0 ? hit : hit - normal * p.Plate.Thickness;
        var (x, y, z) = (Vector3.Dot(origin, local.U), Vector3.Dot(origin, local.V), Vector3.Dot(origin, local.N));
        var height = p.Plate.Height / Math.Abs(cos);
        var at = new PartPlacement(s, x, y, z, plane);
        var ops = new List<ConnectionOperation>
        {
            // A chapa vem antes do corte que a usa.
            PlateOperation.Rectangle(1, height, p.Plate.Width, p.Plate.Thickness, p.Plate.Steel, at),
            new CutOperation(2, b, 0) { Part = 1 },
            // Grade girada de 90° no plano: colunas na largura da mesa, linhas ao longo do pilar.
            new BoltOperation(3, p.Bolts with { Pitch = p.Bolts.Pitch / Math.Abs(cos) },
                new PartPlacement(s, Vector3.Dot(hit, local.U), Vector3.Dot(hit, local.V), Vector3.Dot(hit, local.N), plane, Math.PI / 2), new[] { 1, -s }),
            new WeldOperation(4, 1, b, true, p.FlangeWeld),
            new WeldOperation(5, 1, b, true, p.WebWeld),
        };
        if (ColumnTop(model, p.Node, support))
        {
            // Topo do pilar: o pilar sobe até a borda de cima da chapa (x do pilar aponta para baixo, para dentro dele).
            var top = height / 2 - x;
            if (top > 0)
            {
                ops.Add(new ExtendOperation(6, s, top));
                ops.Add(new StiffenerOperation(7, s, p.Plate.Thickness / 2, p.Plate.Thickness, 0, p.Plate.Steel, PartSide.Front, true));
            }
        }

        return ops.ToArray();
    }

    /// <summary>
    /// No topo do pilar, prolonga o pilar até a mais alta das chapas e dos parafusos da ligação (em 10 mm), para que o que
    /// a verificação conta na mesa ou na alma do pilar exista de fato; não encurta um prolongamento que já passe disso.
    /// </summary>
    internal static GenericConnection CoverColumnTop(StructuralModel model, GenericConnection c)
    {
        if (model.Members.FirstOrDefault(m => m.Id == c.SupportingMember) is not { } support || !ColumnTop(model, c.Node, support))
        {
            return c;
        }

        var z = model.Nodes.First(n => n.Id == c.Node).Z;
        var top = ConnectionGeometry.Plates(model, c).Concat(ConnectionGeometry.Bolts(model, c))
            .SelectMany(p => p.Faces).SelectMany(f => f).Select(v => v.Z - z).DefaultIfEmpty(0).Max();
        var now = c.Operations.OfType<ExtendOperation>().Where(e => e.Enabled && e.Member == support.Id).Sum(e => e.Distance);
        if (top <= now + 1e-3)
        {
            return c;
        }

        var next = c.Operations.Max(o => o.Id) + 1;
        foreach (var e in c.Operations.OfType<ExtendOperation>().Where(e => e.Member == support.Id).ToList())
        {
            c = c.Without(e.Id);
        }

        return c.With(new ExtendOperation(next, support.Id, Math.Ceiling(top / 0.010 - 1e-9) * 0.010));
    }

    /// <summary>
    /// Topo do pilar: a barra de apoio é quase vertical (até 25°), desce do nó, e nenhuma barra quase vertical sobe dele.
    /// </summary>
    internal static bool ColumnTop(StructuralModel model, int node, Member support)
    {
        var cos = Math.Cos(25 * Math.PI / 180);
        double Up(Member m)
        {
            var (a, b) = m.Start.Id == node ? (m.Start, m.End) : (m.End, m.Start);
            var d = new Vector3(b.X - a.X, b.Y - a.Y, b.Z - a.Z);
            return d.Z / d.Length;
        }

        return Up(support) <= -cos && !model.Members.Any(m => (m.Start.Id == node || m.End.Id == node) && Up(m) >= cos);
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
            ops.Add(Rectangle(onBeam, face + a.Thickness, face + a.LegOnBeam, -h, h, a.Thickness, a.Steel,
                new PartPlacement(beam, 0, y, 0, PartPlane.XZ)));
            beamLegs.Add(onBeam);

            // Aba no apoio: encostada na face, do lado de fora da aba na viga.
            var (u0, u1) = side < 0 ? (-tw / 2 - a.LegOnSupport, -tw / 2) : (tw / 2, tw / 2 + a.LegOnSupport);
            var onSupport = id++;
            ops.Add(Rectangle(onSupport, u0, u1, -h, h, a.Thickness, a.Steel,
                new PartPlacement(beam, face, 0, 0, PartPlane.YZ)));

            // Parafusos no apoio: centro da coluna de furos a EndDistance da ponta da aba.
            var g = c.SupportBolts;
            var reach = (side < 0 ? u0 : u1) - side * (g.EndDistance + (g.Columns - 1) * g.Gauge / 2);
            ops.Add(new BoltOperation(id++, g, new PartPlacement(beam, face, reach, 0, PartPlane.YZ), new[] { onSupport, -support }));
        }

        var bb = c.BeamBolts;
        var x = face + a.LegOnBeam - bb.EndDistance - (bb.Columns - 1) * bb.Gauge / 2;
        ops.Add(new BoltOperation(id++, bb, new PartPlacement(beam, x, 0, 0, PartPlane.XZ), new[] { beamLegs[0], -beam, beamLegs[1] }));
        // As duas abas de cada cantoneira são uma peça só: nos elementos finitos ficam unidas no canto (sem isso a aba
        // no apoio solta da aba na viga e a malha vira mecanismo).
        foreach (var leg in beamLegs)
        {
            ops.Add(new ContactOperation(id++, leg, leg + 1, ContactKind.Welded));
        }

        return ops.ToArray();
    }

    /// <summary>
    /// Emenda: talas por fora das duas mesas (plano x–y) e uma tala de cada lado da alma (plano x–z), centradas na junta
    /// (x = 0, no nó), nos eixos da barra A; a barra B fica em x negativo. As duas pontas recuam meia folga da junta. Cada grupo de parafusos aparece duas vezes, um
    /// de cada lado da junta, com o centro a <c>EndDistance + (colunas − 1)·gabarito/2</c> da junta.
    /// </summary>
    private static ConnectionOperation[] Splice(StructuralModel model, SpliceConnection c)
    {
        var a = model.Members.FirstOrDefault(m => m.Id == c.MemberA)
            ?? throw new ArgumentException($"Ligação {c.Id}: barra {c.MemberA} fora do modelo.");
        var h = (ConnectionChecks.Dimension(a, "d") ?? 0) / 2;
        var tw = ConnectionChecks.Dimension(a, "tw") ?? 0;
        var (fp, wp) = (c.FlangePlate, c.WebPlate);
        var (fb, wb) = (c.FlangeBolts, c.WebBolts);
        var id = 1;
        var ops = new List<ConnectionOperation>();

        static PlateOperation Centered(int id, ConnectionPlate p, PartPlacement at) => PlateOperation.Rectangle(id, p.Width, p.Height, p.Thickness, p.Steel, at);

        void Bolted(PlateOperation plate, BoltGroup g, Func<double, PartPlacement> at, params int[] through)
        {
            ops.Add(plate);
            var x = g.EndDistance + (g.Columns - 1) * g.Gauge / 2;
            foreach (var (side, member) in new[] { (1.0, c.MemberA), (-1.0, c.MemberB) })
            {
                ops.Add(new BoltOperation(id++, g, at(side * x), through.Append(-member).ToArray()));
            }
        }

        // Mesa de cima: a tala cresce para +z a partir da face externa; a de baixo começa a t abaixo dela.
        foreach (var z in new[] { h, -h - fp.Thickness })
        {
            var plate = Centered(id++, fp, new PartPlacement(c.MemberA, 0, 0, z, PartPlane.XY));
            Bolted(plate, fb, x => new PartPlacement(c.MemberA, x, 0, z, PartPlane.XY), plate.Id);
        }

        // Alma: no plano x–z a normal é −y; a tala do lado −y encosta em −tw/2, a do lado +y começa em tw/2 + t.
        var minus = Centered(id++, wp, new PartPlacement(c.MemberA, 0, -tw / 2, 0, PartPlane.XZ));
        var plus = Centered(id++, wp, new PartPlacement(c.MemberA, 0, tw / 2 + wp.Thickness, 0, PartPlane.XZ));
        ops.Add(minus);
        Bolted(plus, wb, x => new PartPlacement(c.MemberA, x, 0, 0, PartPlane.XZ), minus.Id, plus.Id);
        // Folga na junta: sem ela as cascas das duas barras dividem os nós e o momento não passa pelas talas.
        ops.Add(new CutOperation(id++, c.MemberA, Gap / 2));
        ops.Add(new CutOperation(id, c.MemberB, Gap / 2));
        return ops.ToArray();
    }

    /// <summary>
    /// Base: placa no plano y–z sob o pilar (de x = −t_p a 0), L_x = d + 4·a_1 na altura do perfil (z local) e
    /// L_y = (n/2 − 1)·a_2 + 2·a_1 na largura, como em <c>Nbr8800ColumnBase</c>; chumbadores em duas linhas a ±a do eixo
    /// (a = braço dado ou d/2 + a_1 na tipo 1), n/2 por linha a a_2; solda em volta do perfil; dente sob a placa, se houver.
    /// </summary>
    private static ConnectionOperation[] Base(StructuralModel model, ColumnBaseConnection c)
    {
        var column = model.Members.FirstOrDefault(m => m.Id == c.Column)
            ?? throw new ArgumentException($"Ligação {c.Id}: barra {c.Column} fora do modelo.");
        var (d, _, _, tf, bf) = ConnectionChecks.BaseShape(column)
            ?? throw new ArgumentException($"Ligação {c.Id}: o pilar {c.Column} precisa de perfil I de catálogo ou de dois U em caixão.");
        var arm = c.AnchorArm ?? (c.Type == 1 ? d / 2 + c.A1
            : throw new ArgumentException($"Ligação {c.Id}: na base tipo 2 informe o braço a dos chumbadores."));
        var (lx, ly) = (d + 4 * c.A1, (0.5 * c.Anchors - 1) * c.A2 + 2 * c.A1);
        var under = new PartPlacement(c.Column, -c.PlateThickness, 0, 0, PartPlane.YZ);
        var ops = new List<ConnectionOperation>
        {
            PlateOperation.Rectangle(1, ly, lx, c.PlateThickness, c.PlateSteel, under),
            // shortcut: ancoragem de 12·d_b só para o desenho; trocar quando a verificação da ancoragem no concreto entrar.
            new AnchorOperation(2, new BoltGroup(c.AnchorDiameter, c.AnchorSteel, 2, c.Anchors / 2, 2 * arm, c.A2, c.A1, c.A1), under, new[] { 1 }, 12 * c.AnchorDiameter),
            new WeldOperation(3, 1, c.Column, true, new FilletWeld(c.WeldLeg, 4 * bf + 2 * (d - 2 * tf), 485e3)),
        };
        if (c.ShearLug is { } lug)
        {
            // Dente no plano x–z (normal −y), centrado na alma, descendo da face de baixo da placa.
            ops.Add(Rectangle(4, -c.PlateThickness - lug.Depth, -c.PlateThickness, -lug.Width / 2, lug.Width / 2,
                lug.Thickness, c.PlateSteel, new PartPlacement(c.Column, 0, lug.Thickness / 2, 0, PartPlane.XZ)));
            ops.Add(new WeldOperation(5, 4, 1, false, new FilletWeld(Design.ColumnBaseDesign.LugWeldLeg(lug, c.PlateThickness), 2 * lug.Width, 485e3)));
        }

        return ops.ToArray();
    }
}
