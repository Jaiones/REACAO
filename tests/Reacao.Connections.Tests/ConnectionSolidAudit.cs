using Reacao.Connections.Design;
using Reacao.Connections.Model;
using Reacao.Core.Model;

namespace Reacao.Connections.Tests;

/// <summary>
/// Conferência geométrica da ligação pelo sólido das peças, com conta própria (não usa <see cref="ConnectionGeometry.Welds"/>,
/// <see cref="ConnectionInterference"/> nem os passos da verificação): a solda declarada tem onde encostar, o parafuso
/// atravessa as peças que une, e as peças não se cruzam.
/// </summary>
internal static class ConnectionSolidAudit
{
    /// <summary>Tipo do defeito, operação ou par de peças, e as medidas em mm.</summary>
    internal sealed record Finding(string Kind, string Where, double Declared, double Found);

    /// <summary>Folga de montagem entre as peças da junta (m).</summary>
    private const double Gap = 0.002;

    /// <summary>Penetração abaixo da qual é encosto (m).</summary>
    private const double Touch = 0.001;

    // Direção genérica: o raio não corre dentro de face nenhuma das peças.
    private static readonly Vector3 Ray = new Vector3(0.5377, 0.2718, 0.7981).Normalized();

    internal static List<Finding> Check(StructuralModel model, GenericConnection c)
    {
        var found = new List<Finding>();
        c = AsBuilt(model, ConnectionOperations.Prepared(model, c), found);
        // Barras até passar das chapas (mísula, cartela comprida).
        var plates = ConnectionGeometry.Plates(model, c);
        var node = model.Nodes.First(n => n.Id == c.Node);
        var length = plates.SelectMany(p => p.Faces).SelectMany(f => f).Select(v => (v - new Vector3(node.X, node.Y, node.Z)).Length).DefaultIfEmpty(0).Max() + 0.3;
        var solids = plates.Concat(Seated(model, c, ConnectionGeometry.Members(model, c, length)));
        // Perfil composto (2L, duplo I) sai desenhado como uma peça só: fica fora da medida.
        // shortcut: medir quando o sólido trouxer as duas peças.
        var composite = model.Members.Where(m => m.Section.Profile?.Arrangement is not null).Select(m => -m.Id).ToHashSet();
        var parts = solids.Where(p => p.Faces.Count > 0 && !composite.Contains(p.Part)).ToDictionary(p => p.Part, p => new Solid(p.Faces));
        foreach (var pair in c.Operations.OfType<WeldOperation>().GroupBy(w => (w.Part, Target: w.TargetIsMember ? -w.Target : w.Target)))
        {
            if (composite.Contains(pair.Key.Part) || composite.Contains(pair.Key.Target))
            {
                continue;
            }

            if (!parts.TryGetValue(pair.Key.Part, out var a) || !parts.TryGetValue(pair.Key.Target, out var b))
            {
                found.Add(new("solda sem peça", $"{pair.Key.Part}×{pair.Key.Target}", 0, 0));
                continue;
            }

            // shortcut: boca de lobo no tubo redondo não tem recorte no sólido; medir quando ele for desenhado.
            if (model.Members.FirstOrDefault(m => m.Id == -pair.Key.Target) is { } chord && pair.Key.Part < 0 && BracingDesign.Section(chord) is { Shape: BraceShape.CircularTube })
            {
                continue;
            }

            var declared = pair.Sum(w => w.Weld.Length);
            // Nó de U com chapas prolongando a aba: o filete da barra corre na borda e no rasgo delas.
            var onto = c.Template == nameof(BracingTemplates.ChannelJoint) ? [b, .. parts.Where(p => p.Key > 0).Select(p => p.Value)] : new[] { b };
            var seat = onto.Sum(t => Seat(a, t, pair.Max(w => w.Weld.Leg)) + Seat(t, a, pair.Max(w => w.Weld.Leg)));
            found.Add(new("solda", $"{pair.Key.Part}×{pair.Key.Target}", declared * 1000, seat * 1000));
        }

        foreach (var (id, layout, at, through) in c.Operations.OfType<BoltOperation>().Select(o => (o.Id, o.Layout, o.At, o.Parts))
            .Concat(c.Operations.OfType<AnchorOperation>().Select(o => (o.Id, o.Layout, o.At, o.Parts))))
        {
            var f = ConnectionGeometry.Frame(model, c.Node, at);
            for (var k = 0; k < layout.Count; k++)
            {
                var axis = f.Origin + f.U * ((k % layout.Columns - (layout.Columns - 1) / 2.0) * layout.Gauge) + f.V * ((k / layout.Columns - (layout.Rows - 1) / 2.0) * layout.Pitch);
                var grip = new List<(double A, double B)>();
                foreach (var part in through.Where(x => !composite.Contains(x)))
                {
                    if (!parts.TryGetValue(part, out var solid))
                    {
                        found.Add(new("parafuso sem peça", $"{id}/{k} {part}", 0, 0));
                        continue;
                    }

                    // O eixo e quatro geratrizes do fuste cruzam a peça na mesma faixa.
                    var lines = new[] { Vector3.Zero, f.U, f.U * -1, f.V, f.V * -1 }.Select(d => solid.Inside(axis + d * (layout.Diameter / 2), f.N).Where(x => Math.Abs((x.A + x.B) / 2) < 0.15).ToList()).ToList();
                    if (lines.Any(l => l.Count == 0))
                    {
                        found.Add(new("parafuso fora da peça", $"{id}/{k} {part}", 5, lines.Count(l => l.Count > 0)));
                        continue;
                    }

                    grip.Add(lines[0].MinBy(x => Math.Abs((x.A + x.B) / 2)));
                }

                grip = grip.OrderBy(x => x.A).ToList();
                for (var i = 1; i < grip.Count; i++)
                {
                    if (grip[i].A - grip[i - 1].B > Gap)
                    {
                        found.Add(new("peças afastadas no parafuso", $"{id}/{k}", 0, (grip[i].A - grip[i - 1].B) * 1000));
                    }
                }
            }
        }

        // Corrente e X de barra redonda passam por furo e fecham com porca: cruzar a peça é a ligação.
        if (c.Template == nameof(PurlinTemplates.SagRod))
        {
            return found;
        }

        var ids = parts.Keys.ToList();
        for (var i = 0; i < ids.Count; i++)
        {
            for (var j = i + 1; j < ids.Count; j++)
            {
                var depth = Math.Max(Pierce(parts[ids[i]], parts[ids[j]]), Pierce(parts[ids[j]], parts[ids[i]]));
                if (depth > Touch)
                {
                    found.Add(new("peças se cruzam", $"{ids[i]}×{ids[j]}", 0, depth * 1000));
                }
            }
        }

        return found;
    }

    /// <summary>
    /// Peças de ligações vizinhas do mesmo nó que se cruzam: a chapa de uma contra a chapa ou a barra cortada da outra, sem as barras comuns
    /// (o apoio, desenhado através do nó). Achado da frente Revit, 27/12: a aba de fora de uma mão-francesa entrava na
    /// cartela da outra, e cada ligação sozinha passava.
    /// </summary>
    // shortcut: os parafusos ficam fora (só chapas e barras); medi-los quando aparecer parafuso batendo na peça vizinha sem a peça dele bater.
    internal static List<Finding> CheckNeighbors(StructuralModel model, IReadOnlyList<GenericConnection> atNode)
    {
        static HashSet<int> Bars(GenericConnection c) => new[] { c.SupportingMember, c.SupportedMember }.Concat(c.OtherMembers ?? []).Select(x => -x).ToHashSet();
        var each = atNode.Select(c =>
        {
            var built = ConnectionOperations.Prepared(model, c);
            var parts = ConnectionGeometry.Plates(model, built).Concat(Seated(model, built, ConnectionGeometry.Members(model, built))).Where(x => x.Faces.Count > 0).ToList();
            return (Connection: c, Parts: parts);
        }).ToList();
        var found = new List<Finding>();
        for (var i = 0; i < each.Count; i++)
        {
            for (var j = i + 1; j < each.Count; j++)
            {
                var common = Bars(each[i].Connection);
                common.IntersectWith(Bars(each[j].Connection));
                foreach (var a in each[i].Parts.Where(x => !common.Contains(x.Part)))
                {
                    // Barra contra barra fica de fora: cada ligação desenha as suas barras sem os cortes que a outra dá.
                    foreach (var b in each[j].Parts.Where(x => !common.Contains(x.Part) && (x.Part > 0 || a.Part > 0)))
                    {
                        var (sa, sb) = (new Solid(a.Faces), new Solid(b.Faces));
                        var depth = Math.Max(Pierce(sa, sb), Pierce(sb, sa));
                        if (depth > Touch)
                        {
                            found.Add(new("peças de ligações vizinhas se cruzam", $"{each[i].Connection.Id}:{a.Part}×{each[j].Connection.Id}:{b.Part}", 0, depth * 1000));
                        }
                    }
                }
            }
        }

        return found;
    }

    /// <summary>
    /// A ligação como fica montada: com os cortes e prolongamentos que as outras do mesmo nó dão às barras dela, sem a
    /// continuação do apoio (já desenhada através do nó).
    /// </summary>
    private static GenericConnection AsBuilt(StructuralModel model, GenericConnection c, List<Finding> found)
    {
        var members = new[] { c.SupportingMember, c.SupportedMember }.Concat(c.OtherMembers ?? []).ToHashSet();
        var next = c.Operations.Select(o => o.Id).DefaultIfEmpty(0).Max() + 1;
        var ops = c.Operations.ToList();
        foreach (var o in model.Connections.Where(x => x.Node == c.Node && x.Id != c.Id).OfType<GenericConnection>().SelectMany(x => x.Operations).Where(o => o.Enabled))
        {
            if (o is CutOperation { Part: null } cut && members.Contains(cut.Member) || o is ExtendOperation { Part: null } extend && members.Contains(extend.Member))
            {
                ops.Add(o with { Id = next++ });
            }
        }

        var through = ConnectionGeometry.Continuation(model, c);
        return new GenericConnection(c.Id, c.Node, c.SupportingMember, c.SupportedMember, c.Face, ops, c.OtherMembers?.Where(m => m != through || ops.OfType<WeldOperation>().Any(w => w.Part == -m || w.TargetIsMember && w.Target == m)).ToList()) { Template = c.Template };
    }

    /// <summary>A terça na chapa de apoio, no eixo do nó no modelo de barras, sobe até assentar no apoio, como é montada.</summary>
    private static IEnumerable<PartSolid> Seated(StructuralModel model, GenericConnection c, IReadOnlyList<PartSolid> members)
    {
        if (c.Template is not (nameof(PurlinTemplates.Cleat) or nameof(PurlinTemplates.Lap) or nameof(PurlinTemplates.FlangeSeat) or nameof(PurlinTemplates.FlangeInfill) or nameof(PurlinTemplates.FlyBrace)) || members.FirstOrDefault(m => m.Part == -c.SupportingMember) is not { } support)
        {
            return members;
        }

        var plate = c.Operations.OfType<PlateOperation>().First();
        var up = ConnectionGeometry.Frame(model, c.Node, plate.At).V * Math.Sign(plate.Outline.Average(q => q.V));
        if (c.Template == nameof(PurlinTemplates.FlangeInfill))
        {
            // Chapa rente às pontas das mesas: para fora é do nó para ela.
            up = ConnectionGeometry.Frame(model, c.Node, plate.At).Origin - ConnectionGeometry.Frame(model, c.Node, plate.At with { Y = 0, Z = 0 }).Origin;
            up *= 1 / up.Length;
        }

        if (c.Template == nameof(PurlinTemplates.FlyBrace))
        {
            // A chapa fica embaixo, na tesoura: para cima é da chapa para o nó.
            up *= -1;
        }

        double Reach(PartSolid s, int sign)
        {
            var f = ConnectionGeometry.Frame(model, c.Node, new PartPlacement(-s.Part, 0, 0, 0, PartPlane.YZ));
            return s.Faces.SelectMany(x => x).Max(v => sign * Vector3.Dot(v - f.Origin - f.N * Vector3.Dot(v - f.Origin, f.N), up));
        }

        // No assento em tê a terça assenta na chapa deitada, e não no apoio.
        var top = c.Template == nameof(PurlinTemplates.FlangeSeat) ? FlangeSeatLayout.Height + c.Operations.OfType<PlateOperation>().Last().Thickness : 0;
        return members.Select(m => m == support ? m : new PartSolid(m.Part, m.Faces.Select(f => f.Select(v => v + up * (top + Reach(support, 1) + Reach(m, -1))).ToArray()).ToList()));
    }

    /// <summary>
    /// Comprimento das arestas de <paramref name="owner"/> que correm junto de uma face de <paramref name="other"/> com
    /// canto para o filete: as duas pernas cabem, uma em cada face, e as faces abrem de 60° a 120° (NBR 8800, 6.2.6.2;
    /// AWS D1.1, filete). Aresta com aresta (quina com quina) não tem face para a perna.
    /// </summary>
    private static double Seat(Solid owner, Solid other, double leg)
    {
        const double step = 0.002;
        // Perna conferida até 4 mm: o que importa é haver face, não a sobra na borda.
        var room = Math.Min(leg, 0.004);
        var total = 0.0;
        // Só quina de verdade: a aresta entre duas facetas do canto arredondado não recebe filete.
        foreach (var (p, q, sides) in owner.Edges.Where(e => e.Sides.Any(x => Math.Abs(Vector3.Dot(x.N, e.Sides[0].N)) < 0.9) && other.Near(e.P, e.Q, Gap)))
        {
            var n = Math.Max(1, (int)Math.Round((q - p).Length / step));
            for (var i = 0; i < n; i++)
            {
                var at = p + (q - p) * ((i + 0.5) / n);
                if (other.Faces.Any(face => Fits(face, at)))
                {
                    total += (q - p).Length / n;
                }
            }

            bool Fits(Face face, Vector3 at)
            {
                var h = Vector3.Dot(at - face.Origin, face.N);
                if (Math.Abs(h) > Gap)
                {
                    return false;
                }

                var root = at - face.N * h;
                foreach (var side in sides)
                {
                    // Direção na face da peça dona, da aresta para dentro dela.
                    var into = Vector3.Cross(side.N, (q - p).Normalized());
                    if (!side.Contains(at + into * 1e-4))
                    {
                        into *= -1;
                    }

                    // Perna na face da outra, para fora da peça dona; o ângulo aberto é o entre as duas pernas.
                    var along = side.N - face.N * Vector3.Dot(side.N, face.N);
                    if (along.Length < 0.1)
                    {
                        continue;
                    }

                    along = along.Normalized();
                    var angle = Math.Acos(Math.Clamp(Vector3.Dot(into, along), -1, 1)) * 180 / Math.PI;
                    if (Vector3.Dot(into, face.N) > 0 && angle is >= 60 - 0.5 and <= 120 + 0.5 && face.Contains(root + along * room))
                    {
                        return true;
                    }
                }

                return false;
            }
        }

        return total;
    }

    /// <summary>Maior profundidade (até a face mais próxima) dos trechos das arestas de <paramref name="a"/> dentro de <paramref name="b"/>.</summary>
    private static double Pierce(Solid a, Solid b)
    {
        if (!a.Near(b))
        {
            return 0;
        }

        var depth = 0.0;
        foreach (var (p, q, _) in a.Edges.Where(e => b.Near(e.P, e.Q, 0)))
        {
            var d = q - p;
            foreach (var (s, e) in b.Inside(p, d))
            {
                var (lo, hi) = (Math.Max(s, 0), Math.Min(e, 1));
                if (hi > lo)
                {
                    foreach (var t in new[] { 0.25, 0.5, 0.75 })
                    {
                        depth = Math.Max(depth, b.Depth(p + d * (lo + t * (hi - lo))));
                    }
                }
            }
        }

        return depth;
    }

    internal sealed class Face
    {
        internal Face(Vector3[] points)
        {
            Points = points;
            var n = Vector3.Zero;
            for (var i = 0; i < points.Length; i++)
            {
                n += Vector3.Cross(points[i] - points[0], points[(i + 1) % points.Length] - points[0]);
            }

            (N, Origin) = (n.Normalized(), points[0]);
            U = points.Select((p, i) => points[(i + 1) % points.Length] - p).MaxBy(e => e.Length).Normalized();
            V = Vector3.Cross(N, U);
            Flat = points.Select(To).ToArray();
        }

        internal Vector3[] Points { get; }

        internal Vector3 N { get; private set; }

        internal Vector3 Origin { get; }

        private Vector3 U { get; }

        private Vector3 V { get; }

        private (double X, double Y)[] Flat { get; }

        internal void Flip() => N *= -1;

        private (double X, double Y) To(Vector3 p) => (Vector3.Dot(p - Origin, U), Vector3.Dot(p - Origin, V));

        /// <summary>A projeção do ponto cai dentro do contorno.</summary>
        internal bool Contains(Vector3 p)
        {
            var (x, y) = To(p);
            var inside = false;
            for (int i = 0, j = Flat.Length - 1; i < Flat.Length; j = i++)
            {
                var (a, b) = (Flat[i], Flat[j]);
                if ((a.Y > y) != (b.Y > y) && x < (b.X - a.X) * (y - a.Y) / (b.Y - a.Y) + a.X)
                {
                    inside = !inside;
                }
            }

            return inside;
        }

        internal double Distance(Vector3 p)
        {
            var h = Math.Abs(Vector3.Dot(p - Origin, N));
            if (Contains(p))
            {
                return h;
            }

            var (x, y) = To(p);
            var best = double.MaxValue;
            for (int i = 0, j = Flat.Length - 1; i < Flat.Length; j = i++)
            {
                var (a, b) = (Flat[i], Flat[j]);
                var (ex, ey) = (b.X - a.X, b.Y - a.Y);
                var l2 = ex * ex + ey * ey;
                var t = l2 > 0 ? Math.Clamp(((x - a.X) * ex + (y - a.Y) * ey) / l2, 0, 1) : 0;
                best = Math.Min(best, Math.Pow(a.X + t * ex - x, 2) + Math.Pow(a.Y + t * ey - y, 2));
            }

            return Math.Sqrt(best + h * h);
        }
    }

    internal sealed class Solid
    {
        internal Solid(IReadOnlyList<Vector3[]> faces)
        {
            Faces = faces.Where(f => f.Length >= 3).Select(f => new Face(f)).ToList();
            var all = faces.SelectMany(f => f).ToList();
            (Min, Max) = (new(all.Min(p => p.X), all.Min(p => p.Y), all.Min(p => p.Z)), new(all.Max(p => p.X), all.Max(p => p.Y), all.Max(p => p.Z)));
            // Normal para fora, face a face: um passo pela normal a partir de um ponto da face sai do sólido.
            foreach (var f in Faces)
            {
                var (p, q) = f.Points.Select((x, i) => (x, f.Points[(i + 1) % f.Points.Length])).MaxBy(e => (e.Item2 - e.x).Length);
                var into = Vector3.Cross(f.N, (q - p).Normalized());
                var at = (p + q) * 0.5 + into * 2e-4;
                if (!f.Contains(at))
                {
                    at = (p + q) * 0.5 - into * 2e-4;
                }

                if (Contains(at + f.N * 1e-4))
                {
                    f.Flip();
                }
            }

            static (long, long, long) R(Vector3 v) => ((long)Math.Round(v.X * 1e5), (long)Math.Round(v.Y * 1e5), (long)Math.Round(v.Z * 1e5));
            Edges = Faces.SelectMany(f => f.Points.Select((p, i) => (P: p, Q: f.Points[(i + 1) % f.Points.Length], Face: f)))
                .Where(e => (e.Q - e.P).Length > 1e-5)
                .GroupBy(e => R(e.P).CompareTo(R(e.Q)) <= 0 ? (R(e.P), R(e.Q)) : (R(e.Q), R(e.P)))
                .Select(g => (g.First().P, g.First().Q, (IReadOnlyList<Face>)g.Select(x => x.Face).Distinct().ToList()))
                // Ponte da tampa do tubo oco: a mesma face passa duas vezes, não é aresta.
                .Where(e => e.Item3.Count > 1).ToList();
        }

        internal List<Face> Faces { get; }

        internal List<(Vector3 P, Vector3 Q, IReadOnlyList<Face> Sides)> Edges { get; }

        private Vector3 Min { get; }

        private Vector3 Max { get; }

        internal bool Near(Solid o) => Min.X < o.Max.X && o.Min.X < Max.X && Min.Y < o.Max.Y && o.Min.Y < Max.Y && Min.Z < o.Max.Z && o.Min.Z < Max.Z;

        internal bool Near(Vector3 p, Vector3 q, double gap) =>
            Math.Min(p.X, q.X) < Max.X + gap && Min.X - gap < Math.Max(p.X, q.X) && Math.Min(p.Y, q.Y) < Max.Y + gap && Min.Y - gap < Math.Max(p.Y, q.Y)
            && Math.Min(p.Z, q.Z) < Max.Z + gap && Min.Z - gap < Math.Max(p.Z, q.Z);

        internal bool Contains(Vector3 p) => Faces.Count(f =>
        {
            var k = Vector3.Dot(Ray, f.N);
            var t = Math.Abs(k) < 1e-12 ? -1 : Vector3.Dot(f.Origin - p, f.N) / k;
            return t > 0 && f.Contains(p + Ray * t);
        }) % 2 == 1;

        internal double Depth(Vector3 p) => Faces.Min(f => f.Distance(p));

        /// <summary>Trechos da reta p + t·d dentro do sólido, em t.</summary>
        internal List<(double A, double B)> Inside(Vector3 p, Vector3 d)
        {
            var cuts = new List<double>();
            foreach (var f in Faces)
            {
                var k = Vector3.Dot(d, f.N);
                if (Math.Abs(k) > 1e-9 * d.Length)
                {
                    var t = Vector3.Dot(f.Origin - p, f.N) / k;
                    if (f.Distance(p + d * t) < 1e-6)
                    {
                        cuts.Add(t);
                    }
                }
            }

            cuts.Sort();
            var result = new List<(double, double)>();
            for (var i = 1; i < cuts.Count; i++)
            {
                if ((cuts[i] - cuts[i - 1]) * d.Length > 1e-5 && Contains(p + d * ((cuts[i] + cuts[i - 1]) / 2)))
                {
                    if (result.Count > 0 && result[^1].Item2 >= cuts[i - 1] - 1e-9)
                    {
                        result[^1] = (result[^1].Item1, cuts[i]);
                    }
                    else
                    {
                        result.Add((cuts[i - 1], cuts[i]));
                    }
                }
            }

            return result;
        }
    }
}
