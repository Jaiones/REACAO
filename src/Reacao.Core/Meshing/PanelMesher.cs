using Reacao.Core.Model;

namespace Reacao.Core.Meshing;

/// <summary>Propriedades comuns aos elementos de casca gerados para um painel (laje, parede, radier).</summary>
public sealed record PanelProperties(double Thickness, Material Material)
{
    public bool ThinPlate { get; init; }
    public double FoundationModulus { get; init; }
    public FoundationContact FoundationContact { get; init; } = FoundationContact.Both;
    public OrthotropicMaterial? Orthotropy { get; init; }
    public Vector3? MaterialDirection { get; init; }
}

/// <summary>
/// Malha de um painel: <see cref="Grid"/> traz os nós por linha e coluna (i ao longo do lado 1–2, j ao longo do
/// lado 1–4; nulo onde uma abertura retirou todos os elementos vizinhos) e <see cref="Shells"/> os elementos criados.
/// </summary>
public sealed record PanelMesh(Node?[,] Grid, IReadOnlyList<ShellElement> Shells)
{
    /// <summary>Nós da malha, sem os vazios das aberturas.</summary>
    public IEnumerable<Node> Nodes => Grid.Cast<Node?>().Where(n => n is not null).Select(n => n!);

    /// <summary>Nós de um dos quatro lados do painel: 0 = lado 1–2, 1 = lado 2–3, 2 = lado 4–3, 3 = lado 1–4.</summary>
    public IReadOnlyList<Node> Edge(int edge)
    {
        var ni = Grid.GetLength(0);
        var nj = Grid.GetLength(1);
        var nodes = edge switch
        {
            0 => Enumerable.Range(0, ni).Select(i => Grid[i, 0]),
            1 => Enumerable.Range(0, nj).Select(j => Grid[ni - 1, j]),
            2 => Enumerable.Range(0, ni).Select(i => Grid[i, nj - 1]),
            3 => Enumerable.Range(0, nj).Select(j => Grid[0, j]),
            _ => throw new ArgumentOutOfRangeException(nameof(edge), "O lado vai de 0 a 3."),
        };
        return nodes.Where(n => n is not null).Select(n => n!).ToList();
    }
}

/// <summary>
/// Geração automática de malha de cascas para painéis de quatro lados retos e divisão das barras nos nós da malha,
/// para que lajes, paredes e vigas fiquem ligadas nó a nó.
/// </summary>
public static class PanelMesher
{
    /// <summary>
    /// Malha regular (mapeada) de um painel de quatro cantos, dados em sequência ao redor do painel. Os nós que
    /// coincidem com nós já existentes no modelo (dentro de <paramref name="tolerance"/>) são reaproveitados: é assim
    /// que painéis vizinhos, pilares e vigas ficam ligados.
    /// </summary>
    /// <param name="divisions12">Número de elementos ao longo dos lados 1–2 e 4–3.</param>
    /// <param name="divisions14">Número de elementos ao longo dos lados 1–4 e 2–3.</param>
    /// <param name="isOpening">Devolve verdadeiro para o centro de um elemento que cai numa abertura (não é criado).</param>
    public static PanelMesh Quadrilateral(
        StructuralModel model,
        Vector3 corner1,
        Vector3 corner2,
        Vector3 corner3,
        Vector3 corner4,
        int divisions12,
        int divisions14,
        PanelProperties properties,
        Func<Vector3, bool>? isOpening = null,
        double tolerance = 1e-6)
    {
        if (divisions12 < 1 || divisions14 < 1)
        {
            throw new ArgumentException("O painel precisa de pelo menos um elemento em cada direção.");
        }

        Vector3 Point(double r, double s) =>
            corner1 * ((1 - r) * (1 - s)) + corner2 * (r * (1 - s)) + corner3 * (r * s) + corner4 * ((1 - r) * s);

        var keep = new bool[divisions12, divisions14];
        for (var i = 0; i < divisions12; i++)
        {
            for (var j = 0; j < divisions14; j++)
            {
                keep[i, j] = isOpening is null || !isOpening(Point((i + 0.5) / divisions12, (j + 0.5) / divisions14));
            }
        }

        return Build(
            model, divisions12, divisions14, (i, j) => Point((double)i / divisions12, (double)j / divisions14), keep, properties, tolerance);
    }

    /// <summary>Cria os nós (reaproveitando os existentes) e os elementos de uma grade, sem as células retiradas.</summary>
    private static PanelMesh Build(
        StructuralModel model, int ni, int nj, Func<int, int, Vector3> point, bool[,] keep, PanelProperties properties, double tolerance)
    {
        var locator = new NodeLocator(model, tolerance);
        var nextNode = model.Nodes.Count == 0 ? 1 : model.Nodes.Max(n => n.Id) + 1;
        var grid = new Node?[ni + 1, nj + 1];
        for (var i = 0; i <= ni; i++)
        {
            for (var j = 0; j <= nj; j++)
            {
                var used = false;
                for (var a = Math.Max(0, i - 1); a <= Math.Min(ni - 1, i) && !used; a++)
                {
                    for (var b = Math.Max(0, j - 1); b <= Math.Min(nj - 1, j) && !used; b++)
                    {
                        used = keep[a, b];
                    }
                }

                if (!used)
                {
                    continue;
                }

                var p = point(i, j);
                var node = locator.Find(p);
                if (node is null)
                {
                    node = model.AddNode(nextNode++, p.X, p.Y, p.Z);
                    locator.Add(node);
                }

                grid[i, j] = node;
            }
        }

        var nextShell = model.Shells.Count == 0 ? 1 : model.Shells.Max(s => s.Id) + 1;
        var shells = new List<ShellElement>();
        for (var j = 0; j < nj; j++)
        {
            for (var i = 0; i < ni; i++)
            {
                if (!keep[i, j])
                {
                    continue;
                }

                var shell = new ShellElement(
                    nextShell++, grid[i, j]!, grid[i + 1, j]!, grid[i + 1, j + 1]!, grid[i, j + 1]!, properties.Thickness, properties.Material)
                {
                    ThinPlate = properties.ThinPlate,
                    FoundationModulus = properties.FoundationModulus,
                    FoundationContact = properties.FoundationContact,
                    Orthotropy = properties.Orthotropy,
                    MaterialDirection = properties.MaterialDirection,
                };
                shells.Add(model.AddShell(shell));
            }
        }

        return new PanelMesh(grid, shells);
    }

    /// <summary>
    /// Malha de um painel plano de contorno ortogonal (em L, T, U, com reentrâncias) e aberturas retangulares: todos
    /// os lados do contorno e das aberturas precisam ser paralelos ou perpendiculares ao primeiro lado. As linhas da
    /// malha passam por todos os vértices e nenhum elemento passa de <paramref name="maxSize"/>, de modo que o
    /// contorno é representado exatamente. Contornos com lados inclinados ou curvos ainda não são malhados aqui:
    /// divida-os em painéis de quatro lados (<see cref="Quadrilateral"/>), que se ligam pelos nós comuns.
    /// </summary>
    /// <param name="outline">Vértices do contorno, em sequência (o sentido define a normal dos elementos).</param>
    /// <param name="openings">Vértices de cada abertura, em sequência.</param>
    /// <param name="through">Pontos por onde a malha precisa passar (pilares, pontas de paredes e de vigas, cargas):
    /// viram nós, e as linhas da malha por eles servem de lados para cargas em linha e para dividir as barras.</param>
    public static PanelMesh Rectilinear(
        StructuralModel model,
        IReadOnlyList<Vector3> outline,
        double maxSize,
        PanelProperties properties,
        IReadOnlyList<IReadOnlyList<Vector3>>? openings = null,
        IReadOnlyList<Vector3>? through = null,
        double tolerance = 1e-6)
    {
        if (outline.Count < 4)
        {
            throw new ArgumentException("O contorno ortogonal precisa de pelo menos quatro vértices.", nameof(outline));
        }

        if (maxSize <= 0)
        {
            throw new ArgumentException("O tamanho máximo do elemento precisa ser positivo.", nameof(maxSize));
        }

        // Normal pelo método de Newell (vale para contorno não convexo) e eixos do painel.
        var normal = Vector3.Zero;
        for (var i = 0; i < outline.Count; i++)
        {
            normal += Vector3.Cross(outline[i], outline[(i + 1) % outline.Count]);
        }

        normal = normal.Normalized();
        var origin = outline[0];
        var u = (outline[1] - origin).Normalized();
        var v = Vector3.Cross(normal, u);

        List<(double U, double V)> Project(IReadOnlyList<Vector3> polygon, string what)
        {
            var result = new List<(double, double)>();
            foreach (var p in polygon)
            {
                var d = p - origin;
                if (Math.Abs(Vector3.Dot(d, normal)) > tolerance)
                {
                    throw new ArgumentException($"{what}: os vértices precisam estar no mesmo plano.");
                }

                result.Add((Vector3.Dot(d, u), Vector3.Dot(d, v)));
            }

            for (var i = 0; i < result.Count; i++)
            {
                var (u0, v0) = result[i];
                var (u1, v1) = result[(i + 1) % result.Count];
                if (Math.Abs(u1 - u0) > tolerance && Math.Abs(v1 - v0) > tolerance)
                {
                    throw new NotSupportedException(
                        $"{what}: há um lado inclinado. Esta malha só aceita contornos ortogonais; divida o painel em quadriláteros.");
                }
            }

            return result;
        }

        var boundary = Project(outline, "Contorno");
        var holes = (openings ?? Array.Empty<IReadOnlyList<Vector3>>()).Select(h => Project(h, "Abertura")).ToList();
        var extra = (through ?? Array.Empty<Vector3>())
            .Select(p => (U: Vector3.Dot(p - origin, u), V: Vector3.Dot(p - origin, v)))
            .ToList();

        List<double> Stations(Func<(double U, double V), double> pick)
        {
            var breaks = boundary.Concat(holes.SelectMany(h => h)).Concat(extra).Select(pick).OrderBy(x => x).ToList();
            var unique = new List<double>();
            foreach (var x in breaks)
            {
                if (unique.Count == 0 || x - unique[^1] > tolerance)
                {
                    unique.Add(x);
                }
            }

            var stations = new List<double> { unique[0] };
            for (var i = 0; i + 1 < unique.Count; i++)
            {
                var parts = Math.Max(1, (int)Math.Ceiling((unique[i + 1] - unique[i]) / maxSize - 1e-9));
                for (var k = 1; k <= parts; k++)
                {
                    stations.Add(unique[i] + (unique[i + 1] - unique[i]) * k / parts);
                }
            }

            return stations;
        }

        var us = Stations(p => p.U);
        var vs = Stations(p => p.V);

        static bool Inside(List<(double U, double V)> polygon, double pu, double pv)
        {
            var inside = false;
            for (int i = 0, j = polygon.Count - 1; i < polygon.Count; j = i++)
            {
                var (ui, vi) = polygon[i];
                var (uj, vj) = polygon[j];
                if ((vi > pv) != (vj > pv) && pu < (uj - ui) * (pv - vi) / (vj - vi) + ui)
                {
                    inside = !inside;
                }
            }

            return inside;
        }

        var keep = new bool[us.Count - 1, vs.Count - 1];
        for (var i = 0; i + 1 < us.Count; i++)
        {
            for (var j = 0; j + 1 < vs.Count; j++)
            {
                var cu = (us[i] + us[i + 1]) / 2;
                var cv = (vs[j] + vs[j + 1]) / 2;
                keep[i, j] = Inside(boundary, cu, cv) && !holes.Any(h => Inside(h, cu, cv));
            }
        }

        return Build(model, us.Count - 1, vs.Count - 1, (i, j) => origin + u * us[i] + v * vs[j], keep, properties, tolerance);
    }

    /// <summary>
    /// Malha regular com o número de divisões escolhido para que nenhum lado de elemento passe de
    /// <paramref name="maxSize"/>.
    /// </summary>
    public static PanelMesh QuadrilateralBySize(
        StructuralModel model,
        Vector3 corner1,
        Vector3 corner2,
        Vector3 corner3,
        Vector3 corner4,
        double maxSize,
        PanelProperties properties,
        Func<Vector3, bool>? isOpening = null,
        double tolerance = 1e-6)
    {
        if (maxSize <= 0)
        {
            throw new ArgumentException("O tamanho máximo do elemento precisa ser positivo.", nameof(maxSize));
        }

        var side12 = Math.Max((corner2 - corner1).Length, (corner3 - corner4).Length);
        var side14 = Math.Max((corner4 - corner1).Length, (corner3 - corner2).Length);
        var n12 = Math.Max(1, (int)Math.Ceiling(side12 / maxSize - 1e-9));
        var n14 = Math.Max(1, (int)Math.Ceiling(side14 / maxSize - 1e-9));
        return Quadrilateral(model, corner1, corner2, corner3, corner4, n12, n14, properties, isOpening, tolerance);
    }

    /// <summary>
    /// Divide as barras de pórtico nos nós do modelo que caem sobre o eixo entre os seus nós (por exemplo, os nós da
    /// malha de uma laje sobre uma viga). O primeiro trecho mantém o número da barra; as ligações de extremidade ficam
    /// só nas pontas originais; trechos rígidos e base elástica são interpolados. Barras de treliça, de seção variável
    /// ou com carga aplicada não são divididas (as cargas referem-se à barra inteira: malhe antes de carregar).
    /// Devolve, para cada barra dividida, a lista dos trechos na ordem do início para o fim.
    /// </summary>
    public static IReadOnlyDictionary<int, IReadOnlyList<Member>> SplitMembersAtNodes(StructuralModel model, double tolerance = 1e-6)
    {
        var loaded = new HashSet<int>();
        foreach (var lc in model.LoadCases)
        {
            foreach (var id in lc.UniformLoads.Select(l => l.Member.Id)
                .Concat(lc.DistributedLoads.Select(l => l.Member.Id))
                .Concat(lc.PointLoads.Select(l => l.Member.Id))
                .Concat(lc.PointMoments.Select(l => l.Member.Id))
                .Concat(lc.DistributedMoments.Select(l => l.Member.Id))
                .Concat(lc.TemperatureLoads.Select(l => l.Member.Id))
                .Concat(lc.Elongations.Select(l => l.Member.Id)))
            {
                loaded.Add(id);
            }
        }

        var result = new Dictionary<int, IReadOnlyList<Member>>();
        var nextId = model.Members.Count == 0 ? 1 : model.Members.Max(m => m.Id) + 1;
        foreach (var m in model.Members.ToList())
        {
            if (m.Behavior != MemberBehavior.Frame || m.SectionAtEnd is not null || loaded.Contains(m.Id)
                || m.WarpingRestraint != WarpingRestraint.None)
            {
                continue;
            }

            var a = new Vector3(m.Start.X, m.Start.Y, m.Start.Z);
            var axis = new Vector3(m.End.X, m.End.Y, m.End.Z) - a;
            var length = axis.Length;
            if (length <= tolerance)
            {
                continue;
            }

            var cuts = new List<(double T, Node Node)>();
            foreach (var n in model.Nodes)
            {
                if (ReferenceEquals(n, m.Start) || ReferenceEquals(n, m.End))
                {
                    continue;
                }

                var p = new Vector3(n.X, n.Y, n.Z) - a;
                var t = Vector3.Dot(p, axis) / (length * length);
                if (t <= tolerance / length || t >= 1 - tolerance / length)
                {
                    continue;
                }

                if ((p - axis * t).Length <= tolerance)
                {
                    cuts.Add((t, n));
                }
            }

            if (cuts.Count == 0)
            {
                continue;
            }

            cuts.Sort((x, y) => x.T.CompareTo(y.T));
            var stations = new List<(double T, Node Node)> { (0.0, m.Start) };
            stations.AddRange(cuts);
            stations.Add((1.0, m.End));

            Vector3 Offset(double t) => m.OffsetAtStart * (1 - t) + m.OffsetAtEnd * t;
            model.RemoveMember(m.Id);
            var pieces = new List<Member>();
            for (var i = 0; i + 1 < stations.Count; i++)
            {
                var (t0, n0) = stations[i];
                var (t1, n1) = stations[i + 1];
                ElasticFoundation? foundation = null;
                if (m.Foundation is { } f)
                {
                    var k0 = f.At(t0);
                    var k1 = f.At(t1);
                    foundation = new ElasticFoundation(k0[1], k0[2], k0[0], k1[1], k1[2], k1[0]) { Contact = f.Contact };
                }

                var piece = new Member(i == 0 ? m.Id : nextId++, n0, n1, m.Section, m.Material, m.Behavior)
                {
                    RollAngle = m.RollAngle,
                    ConnectionAtStart = i == 0 ? m.ConnectionAtStart : EndConnection.Rigid,
                    ConnectionAtEnd = i + 2 == stations.Count ? m.ConnectionAtEnd : EndConnection.Rigid,
                    OffsetAtStart = Offset(t0),
                    OffsetAtEnd = Offset(t1),
                    AxialLimit = m.AxialLimit,
                    Foundation = foundation,
                };
                pieces.Add(model.AddMember(piece));
            }

            result[m.Id] = pieces;
        }

        return result;
    }

    /// <summary>Busca de nó por posição, com tolerância (malha de células).</summary>
    private sealed class NodeLocator
    {
        private readonly Dictionary<(long, long, long), List<Node>> _cells = new();
        private readonly double _tolerance;
        private readonly double _cell;

        public NodeLocator(StructuralModel model, double tolerance)
        {
            _tolerance = tolerance;
            _cell = Math.Max(4 * tolerance, 1e-12);
            foreach (var n in model.Nodes)
            {
                Add(n);
            }
        }

        private (long, long, long) Key(double x, double y, double z) =>
            ((long)Math.Floor(x / _cell), (long)Math.Floor(y / _cell), (long)Math.Floor(z / _cell));

        public void Add(Node n)
        {
            var key = Key(n.X, n.Y, n.Z);
            if (!_cells.TryGetValue(key, out var list))
            {
                _cells[key] = list = new List<Node>();
            }

            list.Add(n);
        }

        public Node? Find(Vector3 p)
        {
            var (cx, cy, cz) = Key(p.X, p.Y, p.Z);
            for (var dx = -1L; dx <= 1; dx++)
            {
                for (var dy = -1L; dy <= 1; dy++)
                {
                    for (var dz = -1L; dz <= 1; dz++)
                    {
                        if (!_cells.TryGetValue((cx + dx, cy + dy, cz + dz), out var list))
                        {
                            continue;
                        }

                        foreach (var n in list)
                        {
                            if ((new Vector3(n.X, n.Y, n.Z) - p).Length <= _tolerance)
                            {
                                return n;
                            }
                        }
                    }
                }
            }

            return null;
        }
    }
}
