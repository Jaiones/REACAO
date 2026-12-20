using Reacao.Connections.Design;
using Reacao.Core.Model;
using Reacao.Solver;

namespace Reacao.Connections.Model;

/// <summary>Força e momento (globais, kN e kN·m) que a barra <paramref name="Member"/> aplica na ligação, no nó.</summary>
public sealed record MemberLoad(int Member, Vector3 Force, Vector3 Moment);

/// <summary>Maior tensão de von Mises de uma peça e o aproveitamento σ_vM/f_y.</summary>
/// <param name="Part">Mesmo número das <see cref="PartSolid"/>: id da chapa ou −id da barra.</param>
public sealed record FemPart(int Part, double MaxVonMises, double Fy, double Utilization);

/// <summary>Malha, resultado e tensões por peça da análise de elementos finitos da ligação.</summary>
/// <param name="Mesh">Modelo só de cascas, barras dos parafusos e elos das soldas.</param>
/// <param name="ShellPart">Peça de cada casca (id da casca → Part).</param>
public sealed record ConnectionFemResult(StructuralModel Mesh, AnalysisResult Result, IReadOnlyDictionary<int, int> ShellPart, IReadOnlyList<FemPart> Parts);

/// <summary>
/// Elementos finitos de casca da ligação genérica (8.6a, ADR 0162), no solver do Reação, análise linear elástica.
/// <para>
/// Chapas e um trecho de cada barra (mesas e alma pela superfície média, de comprimento max(2·d; 0,3 m) por padrão, a partir do
/// corte) viram quadriláteros; os parafusos são barras elásticas entre corpos rígidos com os nós de cada peça em volta
/// do furo; as soldas são elos curtos e rígidos dos nós da chapa encostados na outra peça ao nó mais próximo dela. Na
/// ponta de cada barra um corpo rígido recebe a carga (barras apoiadas) ou fica preso (a barra que apoia); na base, os
/// chumbadores ficam presos.
/// </para>
/// </summary>
public static class ConnectionFem
{
    private const double SteelE = 200e6;
    private const double SteelG = SteelE / 2.6;

    /// <summary>Monta e resolve; <paramref name="meshSize"/> é o lado máximo dos elementos (m) e <paramref name="depths"/> o comprimento do trecho de cada barra, em alturas do perfil (mínimo 0,3 m).</summary>
    public static ConnectionFemResult Analyze(StructuralModel model, GenericConnection c, IReadOnlyList<MemberLoad> loads, double meshSize = 0.015, double depths = 2)
    {
        ArgumentNullException.ThrowIfNull(model);
        ArgumentNullException.ThrowIfNull(c);
        ArgumentNullException.ThrowIfNull(loads);
        if (!(meshSize > 0) || !(depths > 0))
        {
            throw new ArgumentException("O tamanho dos elementos e o comprimento das barras precisam ser positivos.");
        }

        var b = new Builder(model, c, meshSize, depths);
        var (mesh, load) = b.Build(loads);
        var result = LinearStaticAnalysis.Run(mesh, load);
        var parts = b.ShellPart
            .GroupBy(p => p.Value)
            .Select(g =>
            {
                var s = g.Max(p => result.ShellStress(p.Key).MaxVonMises);
                var fy = b.Fy(g.Key);
                return new FemPart(g.Key, s, fy, s / fy);
            })
            .OrderBy(p => p.Part)
            .ToList();
        return new ConnectionFemResult(mesh, result, b.ShellPart, parts);
    }

    private sealed class Builder(StructuralModel model, GenericConnection c, double size, double depths)
    {
        private readonly StructuralModel _mesh = new();
        private readonly Dictionary<int, List<Node>> _partNodes = new();
        private readonly Dictionary<int, List<ShellElement>> _partShells = new();
        private readonly Dictionary<int, (Node Master, Vector3 Node)> _ends = new();
        private readonly HashSet<Node> _tied = new();
        private readonly Material _steel = new("aço", SteelE, ShearModulus: SteelG);
        private int _node;
        private int _shell;
        private int _member;

        public Dictionary<int, int> ShellPart { get; } = new();

        public double Fy(int part)
        {
            if (part > 0)
            {
                return ConnectionMaterials.Steel(c.Operations.OfType<PlateOperation>().First(p => p.Id == part).Steel).Fy;
            }

            var m = model.Members.First(x => x.Id == -part);
            // shortcut: aço da barra pelo nome do material; sem catálogo, f_y de 250 MPa (MR250), até a barra guardar o aço.
            return Catalogs.Materials.SteelGrades.Find(m.Material.Name)?.Fy ?? 250e3;
        }

        public (StructuralModel, LoadCase) Build(IReadOnlyList<MemberLoad> loads)
        {
            var bolts = BoltPoints().ToList();
            foreach (var id in new[] { c.SupportingMember, c.SupportedMember }.Where(x => x != 0).Distinct())
            {
                Stub(id, bolts);
            }

            foreach (var p in c.Operations.OfType<PlateOperation>())
            {
                Plate(p, bolts);
            }

            foreach (var w in c.Operations.OfType<WeldOperation>())
            {
                Weld(w);
            }

            foreach (var (op, point, axis, parts, layout) in bolts)
            {
                Bolt(op, point, axis, parts, layout.Diameter);
            }

            var load = new LoadCase("ligação");
            foreach (var (id, (master, node)) in _ends)
            {
                var l = loads.FirstOrDefault(x => x.Member == id);
                if (l is null)
                {
                    continue;
                }

                // Leva a carga do nó para a ponta do trecho sem mudar a resultante em relação ao nó.
                var arm = new Vector3(master.X, master.Y, master.Z) - node;
                var m = l.Moment - Vector3.Cross(arm, l.Force);
                load.Add(new NodalLoad(master, l.Force.X, l.Force.Y, l.Force.Z, m.X, m.Y, m.Z));
            }

            _mesh.AddLoadCase(load);
            return (_mesh, load);
        }

        /// <summary>Cada parafuso (ou chumbador): ponto no plano da operação, eixo (normal), peças e grupo.</summary>
        private IEnumerable<(int Op, Vector3 Point, Vector3 Axis, IReadOnlyList<int> Parts, BoltGroup Layout)> BoltPoints()
        {
            foreach (var op in c.Operations)
            {
                var (layout, at, parts) = op switch
                {
                    BoltOperation b => (b.Layout, b.At, b.Parts),
                    AnchorOperation a => (a.Layout, a.At, a.Parts),
                    _ => (null!, null!, null!),
                };
                if (layout is null)
                {
                    continue;
                }

                var f = ConnectionGeometry.Frame(model, c.Node, at);
                // Na operação, um número de chapa já criada é a chapa; os demais são barras (−id, como em PartSolid).
                var plates = c.Operations.TakeWhile(o => o != op).OfType<PlateOperation>().Select(o => o.Id).ToHashSet();
                // shortcut: a genérica não separa chapa e barra de mesmo número; o primeiro é a chapa e a repetição é a barra.
                var used = new HashSet<int>();
                var resolved = parts.Select(x => plates.Contains(x) && used.Add(x) ? x : -x).ToList();
                if (op is AnchorOperation)
                {
                    resolved.Add(0);
                }

                for (var i = 0; i < layout.Rows; i++)
                {
                    for (var j = 0; j < layout.Columns; j++)
                    {
                        var (u, v) = ((j - (layout.Columns - 1) / 2.0) * layout.Gauge, (i - (layout.Rows - 1) / 2.0) * layout.Pitch);
                        yield return (op.Id, f.Origin + f.U * u + f.V * v, f.N, resolved, layout);
                    }
                }
            }
        }

        private void Stub(int id, IReadOnlyList<(int Op, Vector3 Point, Vector3 Axis, IReadOnlyList<int> Parts, BoltGroup Layout)> bolts)
        {
            var m = model.Members.First(x => x.Id == id);
            double D(string n) => ConnectionChecks.Dimension(m, n)
                ?? throw new ArgumentException($"Ligação {c.Id}: a barra {id} precisa de perfil I de catálogo para os elementos finitos.");
            var (d, bf, tw, tf) = (D("d"), D("bf"), D("tw"), D("tf"));
            var start = c.Operations.OfType<CutOperation>().Where(o => o.Member == id).Select(o => o.Distance).DefaultIfEmpty(0).Max();
            var length = Math.Max(depths * d, 0.3);
            var lying = m.Section.AxisOnLocalY == SectionAxis.Y ? Math.PI / 2 : 0;
            // u = largura (y local), v = altura (z local), n = ao longo da barra.
            var f = ConnectionGeometry.Frame(model, c.Node, new PartPlacement(id, start, 0, 0, PartPlane.YZ, lying));
            var hm = (d - tf) / 2;
            var mine = bolts.Where(b => b.Parts.Contains(-id)).Select(b => Local(f, b.Point)).ToList();
            var along = Lines(0, length, mine.Select(p => p.N));
            var across = Lines(-bf / 2, bf / 2, mine.Select(p => p.U).Append(0));
            var up = Lines(-hm, hm, mine.Select(p => p.V));
            var nodes = new Dictionary<(int, long, long), Node>();
            Node At(int k, double u, double v)
            {
                var key = (k, (long)Math.Round(u * 1e6), (long)Math.Round(v * 1e6));
                if (!nodes.TryGetValue(key, out var n))
                {
                    var p = f.Origin + f.U * u + f.V * v + f.N * along[k];
                    nodes[key] = n = Add(-id, p);
                }

                return n;
            }

            for (var k = 0; k + 1 < along.Count; k++)
            {
                for (var i = 0; i + 1 < up.Count; i++)
                {
                    Quad(-id, tw, At(k, 0, up[i]), At(k + 1, 0, up[i]), At(k + 1, 0, up[i + 1]), At(k, 0, up[i + 1]));
                }

                foreach (var v in new[] { -hm, hm })
                {
                    for (var i = 0; i + 1 < across.Count; i++)
                    {
                        Quad(-id, tf, At(k, across[i], v), At(k + 1, across[i], v), At(k + 1, across[i + 1], v), At(k, across[i + 1], v));
                    }
                }
            }

            var last = along.Count - 1;
            var ring = nodes.Where(x => x.Key.Item1 == last).Select(x => x.Value).ToList();
            var center = f.Origin + f.N * along[last];
            _tied.UnionWith(ring);
            if (id == c.SupportingMember)
            {
                // Preso nos próprios nós: a reação sai das cascas (um corpo rígido sem elemento no nó mestre não devolve reação).
                foreach (var n in ring)
                {
                    _mesh.AddSupport(new Support(n, new[] { true, true, true, true, true, true }));
                }

                return;
            }

            var master = Add(int.MinValue, center);
            _mesh.AddRigidBody($"ponta {id}", ring.Prepend(master).ToArray());
            var node = model.Nodes.First(n => n.Id == c.Node);
            _ends[id] = (master, new Vector3(node.X, node.Y, node.Z));
        }

        private void Plate(PlateOperation p, IReadOnlyList<(int Op, Vector3 Point, Vector3 Axis, IReadOnlyList<int> Parts, BoltGroup Layout)> bolts)
        {
            var us = p.Outline.Select(q => q.U).Distinct().ToList();
            var vs = p.Outline.Select(q => q.V).Distinct().ToList();
            if (p.Outline.Count != 4 || us.Count != 2 || vs.Count != 2)
            {
                // shortcut: só chapa retangular alinhada ao plano; malha de polígono quando a genérica pedir chapas recortadas.
                throw new ArgumentException($"Ligação {c.Id}, chapa {p.Id}: os elementos finitos ainda pedem chapa retangular.");
            }

            var f = ConnectionGeometry.Frame(model, c.Node, p.At);
            var mine = bolts.Where(b => b.Parts.Contains(p.Id)).Select(b => Local(f, b.Point)).ToList();
            var u = Lines(us.Min(), us.Max(), mine.Select(q => q.U));
            var v = Lines(vs.Min(), vs.Max(), mine.Select(q => q.V));
            var grid = new Node[u.Count, v.Count];
            for (var i = 0; i < u.Count; i++)
            {
                for (var j = 0; j < v.Count; j++)
                {
                    grid[i, j] = Add(p.Id, f.Origin + f.U * u[i] + f.V * v[j] + f.N * (p.Thickness / 2));
                }
            }

            for (var i = 0; i + 1 < u.Count; i++)
            {
                for (var j = 0; j + 1 < v.Count; j++)
                {
                    Quad(p.Id, p.Thickness, grid[i, j], grid[i + 1, j], grid[i + 1, j + 1], grid[i, j + 1]);
                }
            }
        }

        /// <summary>Elo rígido de cada nó da chapa que encosta na outra peça (até meia espessura de cada uma) ao nó mais próximo dela.</summary>
        private void Weld(WeldOperation w)
        {
            var target = w.TargetIsMember ? -w.Target : w.Target;
            if (target == 0 || !_partShells.ContainsKey(target) || !_partShells.ContainsKey(w.Part))
            {
                return;
            }

            var t = _partShells[w.Part][0].Thickness;
            foreach (var n in _partNodes[w.Part])
            {
                var p = new Vector3(n.X, n.Y, n.Z);
                if (!_partShells[target].Any(s => Touches(s, p, (t + s.Thickness) / 2 + 0.1 * size)))
                {
                    continue;
                }

                var other = _partNodes[target].MinBy(x => (new Vector3(x.X, x.Y, x.Z) - p).Length)!;
                Link(n, other, 1e-2);
            }
        }

        private void Bolt(int op, Vector3 point, Vector3 axis, IReadOnlyList<int> parts, double diameter)
        {
            var masters = new List<(double S, Node Node)>();
            foreach (var part in parts)
            {
                if (part == 0)
                {
                    // Chumbador: o nó da ponta no concreto fica preso.
                    var tip = Add(int.MinValue, point - axis * 0.05);
                    _mesh.AddSupport(new Support(tip, new[] { true, true, true, true, true, true }));
                    masters.Add((-0.05, tip));
                    continue;
                }

                var pool = _partNodes[part];
                var radius = Math.Max(diameter, 0.6 * size);
                // Só a face da peça mais perto do plano do grupo (a outra mesa do pilar fica de fora) e nós ainda livres.
                var near = pool.Where(n => Distance(n, point, axis) <= radius && !_tied.Contains(n)).ToList();
                if (near.Count == 0)
                {
                    near.Add(pool.Where(n => !_tied.Contains(n)).MinBy(n => Distance(n, point, axis))!);
                }

                var face = near.Select(Axial).MinBy(Math.Abs);
                var ring = near.Where(n => Math.Abs(Axial(n) - face) < 1e-4).ToList();
                _tied.UnionWith(ring);
                double Axial(Node n) => Vector3.Dot(new Vector3(n.X, n.Y, n.Z) - point, axis);

                var s = ring.Average(n => Vector3.Dot(new Vector3(n.X, n.Y, n.Z) - point, axis));
                var master = Add(int.MinValue, point + axis * s);
                _mesh.AddRigidBody($"parafuso {op} em {part}", ring.Prepend(master).ToArray());
                masters.Add((s, master));
            }

            masters.Sort((a, b) => a.S.CompareTo(b.S));
            for (var i = 0; i + 1 < masters.Count; i++)
            {
                Link(masters[i].Node, masters[i + 1].Node, Math.PI * diameter * diameter / 4);
            }
        }

        private void Link(Node a, Node b, double area)
        {
            var r = Math.Sqrt(area / Math.PI);
            var inertia = Math.PI * Math.Pow(r, 4) / 4;
            _mesh.AddMember(new Member(++_member, a, b, new Section("elo", area, inertia, inertia, 2 * inertia), _steel));
        }

        private Node Add(int part, Vector3 p)
        {
            var n = _mesh.AddNode(++_node, p.X, p.Y, p.Z);
            if (part != int.MinValue)
            {
                (_partNodes.TryGetValue(part, out var l) ? l : _partNodes[part] = new List<Node>()).Add(n);
            }

            return n;
        }

        private void Quad(int part, double t, Node a, Node b, Node c2, Node d)
        {
            var s = _mesh.AddShell(new ShellElement(++_shell, a, b, c2, d, t, _steel));
            ShellPart[s.Id] = part;
            (_partShells.TryGetValue(part, out var l) ? l : _partShells[part] = new List<ShellElement>()).Add(s);
        }

        /// <summary>Divisões de <paramref name="a"/> a <paramref name="b"/> passando pelos valores dados, com vão máximo igual ao tamanho.</summary>
        private List<double> Lines(double a, double b, IEnumerable<double> through)
        {
            var keys = through.Where(x => x > a + 1e-6 && x < b - 1e-6).Append(a).Append(b).Order().ToList();
            var lines = new List<double> { keys[0] };
            for (var i = 1; i < keys.Count; i++)
            {
                var gap = keys[i] - lines[^1];
                if (gap < 1e-6)
                {
                    continue;
                }

                var n = (int)Math.Ceiling(gap / size - 1e-9);
                var start = lines[^1];
                for (var k = 1; k <= n; k++)
                {
                    lines.Add(start + gap * k / n);
                }
            }

            return lines;
        }

        private static (double U, double V, double N) Local((Vector3 Origin, Vector3 U, Vector3 V, Vector3 N) f, Vector3 p)
        {
            var r = p - f.Origin;
            return (Vector3.Dot(r, f.U), Vector3.Dot(r, f.V), Vector3.Dot(r, f.N));
        }

        private static double Distance(Node n, Vector3 point, Vector3 axis)
        {
            var r = new Vector3(n.X, n.Y, n.Z) - point;
            return (r - axis * Vector3.Dot(r, axis)).Length;
        }

        /// <summary>O ponto está a até <paramref name="gap"/> do plano da casca e cai dentro dela, com a mesma folga nas bordas.</summary>
        private static bool Touches(ShellElement s, Vector3 p, double gap)
        {
            var (x, y, z, center) = s.LocalAxes();
            var r = p - center;
            if (Math.Abs(Vector3.Dot(r, z)) > gap)
            {
                return false;
            }

            var pts = s.Nodes.Select(n => new Vector3(n.X, n.Y, n.Z) - center).ToList();
            var (u, v) = (Vector3.Dot(r, x), Vector3.Dot(r, y));
            return u >= pts.Min(q => Vector3.Dot(q, x)) - gap && u <= pts.Max(q => Vector3.Dot(q, x)) + gap
                && v >= pts.Min(q => Vector3.Dot(q, y)) - gap && v <= pts.Max(q => Vector3.Dot(q, y)) + gap;
        }
    }
}
