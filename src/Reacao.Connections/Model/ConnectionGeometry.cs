using Reacao.Core.Model;

namespace Reacao.Connections.Model;

/// <summary>Uma peça como faces planas em coordenadas globais (m), para a vista 3D da janela de ligações.</summary>
/// <param name="Part">Número da operação que criou a peça (chapa ou grupo de parafusos), ou −número da barra.</param>
/// <param name="Faces">Contornos das faces, cada um em ordem.</param>
public sealed record PartSolid(int Part, IReadOnlyList<Vector3[]> Faces);

/// <summary>Geometria 3D das peças da ligação genérica (8.5), a partir dos eixos locais das barras do modelo.</summary>
public static class ConnectionGeometry
{
    /// <summary>
    /// As chapas como prismas: face de baixo, face de cima e uma face lateral por lado do contorno, todas com a ordem dos
    /// vértices dando a normal para fora quando o contorno é anti-horário em (u, v).
    /// </summary>
    public static IReadOnlyList<PartSolid> Plates(StructuralModel model, GenericConnection c)
    {
        ArgumentNullException.ThrowIfNull(model);
        ArgumentNullException.ThrowIfNull(c);
        c = ConnectionOperations.Prepared(model, c);
        return c.Operations.OfType<PlateOperation>()
            .Select(p => new PartSolid(p.Id, Prism(Frame(model, c.Node, p.At), p.Outline, 0, p.Thickness)))
            .Concat(c.Operations.OfType<StiffenerOperation>()
                .Select(s => new PartSolid(s.Id, Stiffener(model, c, s).SelectMany(x => Prism(x.Frame, x.Outline, 0, s.Thickness)).ToList())))
            .ToList();
    }

    /// <summary>
    /// Contornos (anti-horários em u, v) do enrijecedor de cada lado da alma, com os cantos junto à alma e às mesas
    /// chanfrados, e o plano da face de baixo: a seção a <see cref="StiffenerOperation.Position"/> da ponta da barra
    /// (depois dos cortes), menos meia espessura. u na largura (lado da frente = +u), v na altura, normal ao longo da barra.
    /// </summary>
    internal static IEnumerable<((Vector3 Origin, Vector3 U, Vector3 V, Vector3 N) Frame, (double U, double V)[] Outline)> Stiffener(
        StructuralModel model, GenericConnection c, StiffenerOperation s)
    {
        var m = model.Members.First(x => x.Id == s.Member);
        double D(string n) => Design.ConnectionChecks.Dimension(m, n)
            ?? throw new ArgumentException($"Ligação {c.Id}: o enrijecedor {s.Id} precisa de barra com perfil I de catálogo.");
        var (h, b, w, k) = (D("d") / 2 - D("tf"), D("bf") / 2, D("tw") / 2, s.Chamfer);
        var f = MemberFrame(model, c, m);
        f.Origin += f.N * (s.Position - s.Thickness / 2);
        (double U, double V)[] front = new[] { (w, -h + k), (w + k, -h), (b, -h), (b, h), (w + k, h), (w, h - k) };
        front = front.Where((q, i) => i == 0 || q != front[i - 1]).ToArray();
        foreach (var side in s.BothSides ? new[] { 1, -1 } : new[] { s.Side == PartSide.Front ? 1 : -1 })
        {
            yield return (f, side > 0 ? front : front.Select(q => (-q.U, q.V)).Reverse().ToArray());
        }
    }

    /// <summary>Eixos do trecho da barra: origem na ponta (depois dos cortes), u na largura, v na altura, normal ao longo da barra.</summary>
    internal static (Vector3 Origin, Vector3 U, Vector3 V, Vector3 N) MemberFrame(StructuralModel model, GenericConnection c, Member m)
    {
        var start = c.Operations.OfType<CutOperation>().Where(o => o.Member == m.Id).Select(o => o.Distance).DefaultIfEmpty(0).Max();
        var lying = m.Section.AxisOnLocalY == SectionAxis.Y ? Math.PI / 2 : 0;
        return Frame(model, c.Node, new PartPlacement(m.Id, start, 0, 0, PartPlane.YZ, lying));
    }

    /// <summary>
    /// As barras da ligação como prismas do perfil I (cotas do catálogo), do corte (ou do nó) até
    /// <paramref name="length"/> ao longo da barra. Part = −número da barra, para não colidir com as operações. Barra sem
    /// perfil I de catálogo fica de fora.
    /// </summary>
    public static IReadOnlyList<PartSolid> Members(StructuralModel model, GenericConnection c, double length = 0.6)
    {
        ArgumentNullException.ThrowIfNull(model);
        ArgumentNullException.ThrowIfNull(c);
        c = ConnectionOperations.Prepared(model, c);
        var solids = new List<PartSolid>();
        foreach (var id in new[] { c.SupportingMember, c.SupportedMember }.Where(x => x != 0).Distinct())
        {
            var m = model.Members.First(x => x.Id == id);
            double? D(string n) => Design.ConnectionChecks.Dimension(m, n);
            if (D("d") is not { } d || D("bf") is not { } bf || D("tw") is not { } tw || D("tf") is not { } tf)
            {
                continue;
            }

            var start = c.Operations.OfType<CutOperation>().Where(o => o.Member == id).Select(o => o.Distance).DefaultIfEmpty(0).Max();
            if (start >= length)
            {
                continue;
            }

            var (h, b, w, f) = (d / 2, bf / 2, tw / 2, tf);
            var outline = new[]
            {
                (-b, -h), (b, -h), (b, -h + f), (w, -h + f), (w, h - f), (b, h - f),
                (b, h), (-b, h), (-b, h - f), (-w, h - f), (-w, -h + f), (-b, -h + f),
            };
            // Perfil deitado: a alma fica no y local.
            var lying = m.Section.AxisOnLocalY == SectionAxis.Y ? Math.PI / 2 : 0;
            solids.Add(new PartSolid(-id, Prism(Frame(model, c.Node, new PartPlacement(id, start, 0, 0, PartPlane.YZ, lying)), outline, 0, length - start)));
        }

        return solids;
    }

    /// <summary>
    /// Os parafusos (e os chumbadores) de cada grupo como um só sólido por operação (Part = número da operação): fuste em prisma de 12
    /// lados, cabeça e porca sextavadas, na grade do grupo centrada na posição da operação.
    /// </summary>
    public static IReadOnlyList<PartSolid> Bolts(StructuralModel model, GenericConnection c)
    {
        ArgumentNullException.ThrowIfNull(model);
        ArgumentNullException.ThrowIfNull(c);
        c = ConnectionOperations.Prepared(model, c);
        var solids = new List<PartSolid>();
        foreach (var op in c.Operations.OfType<BoltOperation>())
        {
            var frame = Frame(model, c.Node, op.At);
            var g = op.Layout;
            var r = g.Diameter / 2;
            // shortcut: fuste de 1,5·d para cada lado do plano, cabeça e porca de 0,65·d; trocar pela pega real quando a
            // espessura das peças atravessadas entrar no cálculo.
            var half = 1.5 * g.Diameter;
            var faces = new List<Vector3[]>();
            for (var i = 0; i < g.Rows; i++)
            {
                for (var j = 0; j < g.Columns; j++)
                {
                    var (u, v) = ((j - (g.Columns - 1) / 2.0) * g.Gauge, (i - (g.Rows - 1) / 2.0) * g.Pitch);
                    faces.AddRange(Prism(frame, Circle(u, v, r, 12), -half, half));
                    faces.AddRange(Prism(frame, Circle(u, v, 1.7 * r, 6), half, half + 0.65 * g.Diameter));
                    faces.AddRange(Prism(frame, Circle(u, v, 1.7 * r, 6), -half - 0.65 * g.Diameter, -half));
                }
            }

            solids.Add(new PartSolid(op.Id, faces));
        }

        // Chumbadores: barra do topo (porca sobre a placa) até a ancoragem no concreto, do lado de −normal.
        foreach (var op in c.Operations.OfType<AnchorOperation>())
        {
            var frame = Frame(model, c.Node, op.At);
            var g = op.Layout;
            var r = g.Diameter / 2;
            var top = c.Operations.OfType<PlateOperation>().Where(p => op.Parts.Contains(p.Id)).Select(p => p.Thickness).DefaultIfEmpty(0).Max();
            var faces = new List<Vector3[]>();
            for (var i = 0; i < g.Rows; i++)
            {
                for (var j = 0; j < g.Columns; j++)
                {
                    var (u, v) = ((j - (g.Columns - 1) / 2.0) * g.Gauge, (i - (g.Rows - 1) / 2.0) * g.Pitch);
                    faces.AddRange(Prism(frame, Circle(u, v, r, 12), -op.Embedment, top + 1.5 * g.Diameter));
                    faces.AddRange(Prism(frame, Circle(u, v, 1.7 * r, 6), top, top + 0.8 * g.Diameter));
                }
            }

            solids.Add(new PartSolid(op.Id, faces));
        }

        return solids;
    }

    private static (double, double)[] Circle(double u, double v, double r, int sides) =>
        Enumerable.Range(0, sides).Select(k => (u + r * Math.Cos(2 * Math.PI * k / sides), v + r * Math.Sin(2 * Math.PI * k / sides))).ToArray();

    /// <summary>Prisma do contorno (anti-horário em u, v) entre as alturas <paramref name="h0"/> e <paramref name="h1"/> da normal.</summary>
    private static List<Vector3[]> Prism((Vector3 Origin, Vector3 U, Vector3 V, Vector3 N) f, IReadOnlyList<(double U, double V)> outline, double h0, double h1)
    {
        Vector3 At(double a, double b, double h) => f.Origin + f.U * a + f.V * b + f.N * h;
        var bottom = outline.Select(q => At(q.U, q.V, h0)).ToArray();
        var top = outline.Select(q => At(q.U, q.V, h1)).ToArray();
        var faces = new List<Vector3[]> { bottom.Reverse().ToArray(), top };
        for (var i = 0; i < outline.Count; i++)
        {
            var a = outline[i];
            var b = outline[(i + 1) % outline.Count];
            faces.Add(new[] { At(a.U, a.V, h0), At(b.U, b.V, h0), At(b.U, b.V, h1), At(a.U, a.V, h1) });
        }

        return faces;
    }

    /// <summary>
    /// Origem e eixos (u, v, normal) da peça: x local da barra apontando do nó para dentro dela, y e z locais.
    /// </summary>
    internal static (Vector3 Origin, Vector3 U, Vector3 V, Vector3 N) Frame(StructuralModel model, int nodeId, PartPlacement at)
    {
        var member = model.Members.FirstOrDefault(m => m.Id == at.Member)
            ?? throw new ArgumentException($"Barra {at.Member} fora do modelo.");
        var r = member.LocalAxes();
        var sign = member.Start.Id == nodeId ? 1.0 : member.End.Id == nodeId ? -1.0
            : throw new ArgumentException($"A barra {member.Id} não chega ao nó {nodeId}.");
        var x = new Vector3(r[0, 0], r[0, 1], r[0, 2]) * sign;
        var y = new Vector3(r[1, 0], r[1, 1], r[1, 2]);
        var z = new Vector3(r[2, 0], r[2, 1], r[2, 2]);
        var node = model.Nodes.First(n => n.Id == nodeId);
        var origin = new Vector3(node.X, node.Y, node.Z) + x * at.X + y * at.Y + z * at.Z;
        var (u, v, normal) = at.Plane switch
        {
            PartPlane.XY => (x, y, z),
            PartPlane.XZ => (x, z, y * -1),
            _ => (y, z, x),
        };
        var (cos, sin) = (Math.Cos(at.Rotation), Math.Sin(at.Rotation));
        return (origin, u * cos + v * sin, v * cos - u * sin, normal);
    }
}
