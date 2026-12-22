using Reacao.Catalogs;
using Reacao.Catalogs.Materials;
using Reacao.Catalogs.Profiles;
using Reacao.Core.Model;

namespace Reacao.Interop.Revit;

/// <summary>Modelo lido do pacote do Revit e o que não pôde ser aproveitado.</summary>
public sealed record RevitImportResult(StructuralModel Model, IReadOnlyList<string> Warnings);

/// <summary>Pacote para o Revit e o que ficou de fora.</summary>
public sealed record RevitExportResult(RevitPackage Package, IReadOnlyList<string> Warnings);

/// <summary>
/// Troca do modelo com o add-in do Revit (ADR 0180). O Revit tem uma barra por elemento físico e o Reação, uma por
/// trecho entre nós: na leitura a barra é dividida nos nós que caem sobre ela e os trechos viram uma peça
/// (<see cref="MemberPiece"/>); na escrita a peça volta a ser uma barra só. O primeiro trecho guarda o número do
/// elemento e os outros recebem números acima de todos, então o menor número da peça é o do elemento.
/// </summary>
public static class RevitExchange
{
    /// <summary>Pontas a menos disto viram o mesmo nó, e nó a menos disto do eixo divide a barra (m).</summary>
    public const double Tolerance = 0.005;

    /// <summary>Aviso da leitura sem apoios; a atualização de um modelo que já tem apoios o dispensa.</summary>
    public const string NoSupports = "O Revit não trouxe apoios: lance os apoios no Reação antes de calcular.";

    public static RevitImportResult Import(RevitPackage package)
    {
        ArgumentNullException.ThrowIfNull(package);
        var warnings = new List<string>(package.Warnings);
        var model = new StructuralModel();
        if (package.Project.Length > 0)
            model.Project = new ProjectInfo { Work = package.Project };
        References(model, package, warnings);

        // Retângulo e círculo não dizem o material: madeira quando todas as barras da seção são de madeira.
        var timber = package.Bars.GroupBy(b => b.Section).Where(g => g.All(b => package.MaterialOf(b).Kind == RevitMaterialKind.Timber)).Select(g => g.Key).ToHashSet();
        var sections = package.Sections.GroupBy(s => s.Name).ToDictionary(g => g.Key, g => SectionOf(g.First(), timber.Contains(g.Key)));
        var materials = package.Materials.GroupBy(m => m.Name).ToDictionary(g => g.Key, g => MaterialOf(g.First()));
        var points = new NodeFinder(model);
        var bars = new List<(RevitBar Bar, Section Section, Material Material, Node Start, Node End)>();
        var (noSection, noMaterial) = (new SortedSet<string>(StringComparer.Ordinal), new SortedSet<string>(StringComparer.Ordinal));
        foreach (var b in package.Bars.OrderBy(b => b.Id))
        {
            var section = sections.GetValueOrDefault(b.Section) ?? SectionOf(new RevitSection(b.Section), false);
            var material = materials.GetValueOrDefault(b.Material) ?? MaterialOf(new RevitMaterial(b.Material));
            if (section is null)
                noSection.Add(b.Section);
            if (material is null)
                noMaterial.Add(b.Material.Length > 0 ? b.Material : "sem nome");
            if (section is null || material is null)
                continue;
            if (b.Length <= 2 * Tolerance)
            {
                warnings.Add($"Barra {b.Id}: comprimento nulo, pulada.");
                continue;
            }

            bars.Add((b, section, material, points.At(OnAxis(b.Start, b)), points.At(OnAxis(b.End, b))));
        }

        // Ponta que quase encosta no meio de outra barra vai para o eixo dela, para a barra contínua não ficar quebrada.
        RevitPoint OnAxis(RevitPoint p, RevitBar own)
        {
            foreach (var o in package.Bars)
            {
                if (o.Id != own.Id && o.Length > 2 * Tolerance && Along(o.Start, o.End, p) is { } t)
                {
                    var k = t / o.Length;
                    return new RevitPoint(o.Start.X + k * (o.End.X - o.Start.X), o.Start.Y + k * (o.End.Y - o.Start.Y), o.Start.Z + k * (o.End.Z - o.Start.Z));
                }
            }

            return p;
        }

        if (noSection.Count > 0)
            warnings.Add($"Seções fora do catálogo e sem propriedades no Revit, barras puladas: {string.Join(", ", noSection)}.");
        if (noMaterial.Count > 0)
            warnings.Add($"Materiais sem módulo de elasticidade no Revit, barras puladas: {string.Join(", ", noMaterial)}.");

        var next = package.Bars.Select(b => b.Id).DefaultIfEmpty(0).Max() + 1;
        var pairs = new HashSet<(int, int)>();
        foreach (var (b, section, material, start, end) in bars)
        {
            // shortcut: cada barra varre todos os nós e cada ponta, todas as barras; passar para uma grade se modelos com dezenas de milhares de barras ficarem lentos.
            var chain = model.Nodes.Where(n => n != start && n != end)
                .Select(n => (Node: n, T: Along(PointOf(start), PointOf(end), PointOf(n)))).Where(x => x.T is not null).OrderBy(x => x.T).Select(x => x.Node)
                .Prepend(start).Append(end).ToList();
            var ids = new List<int>();
            for (var i = 0; i + 1 < chain.Count; i++)
            {
                if (!pairs.Add((Math.Min(chain[i].Id, chain[i + 1].Id), Math.Max(chain[i].Id, chain[i + 1].Id))))
                {
                    warnings.Add($"Barra {b.Id}: trecho sobre outra barra, pulado.");
                    continue;
                }

                var id = ids.Count == 0 ? b.Id : next++;
                model.AddMember(Segment(id, chain[i], chain[i + 1], section, material, b, i == 0, i + 2 == chain.Count));
                ids.Add(id);
            }

            if (ids.Count > 1 && MemberPieces.Chain(model, ids).Members is { } ordered)
                model.SetPiece(new MemberPiece($"Revit {b.Id}", ordered));
        }

        foreach (var s in package.Supports)
        {
            if (points.Find(s.Point) is not { } node || !model.Members.Any(m => m.Start == node || m.End == node))
                warnings.Add($"Apoio em ({s.Point.X:0.###}; {s.Point.Y:0.###}; {s.Point.Z:0.###}) sem barra, pulado.");
            else if (model.GetSupport(node.Id) is null)
                model.AddSupport(new Support(node, s.Fixed));
        }

        if (model.Members.Count > 0 && model.Supports.Count == 0)
            warnings.Add(NoSupports);
        return new RevitImportResult(model, warnings);
    }

    public static RevitExportResult Export(StructuralModel model)
    {
        ArgumentNullException.ThrowIfNull(model);
        var warnings = new List<string>();
        var bars = new List<RevitBar>();
        var used = new List<Member>();
        var done = new HashSet<int>();
        foreach (var m in model.Members.OrderBy(m => m.Id))
        {
            if (!done.Add(m.Id))
                continue;
            var (first, last) = (m, m);
            if (model.PieceOf(m.Id) is { } piece && MemberPieces.Chain(model, piece.Members).Members is { } ids)
            {
                var chain = ids.Select(model.GetMember).ToList();
                if (chain.All(x => SameBar(x, m)))
                {
                    done.UnionWith(ids);
                    (first, last) = (chain[0], chain[^1]);
                }
            }

            if (!m.IsPrismatic)
                warnings.Add($"Barra {m.Id}: seção variável, vai só com a seção inicial.");
            bars.Add(BarOf(model, m, first, last));
            used.Add(m);
        }

        var ignored = new (int Count, string Name)[]
        {
            (model.Plates.Count, "placas"), (model.Shells.Count, "cascas"), (model.Solids.Count, "sólidos"), (model.LoadCases.Count, "casos de carga"),
            (model.Connections.Count, "ligações"), (model.Foundations.Count, "fundações"),
        };
        if (ignored.Any(i => i.Count > 0))
            warnings.Add($"Não vão para o Revit: {string.Join(", ", ignored.Where(i => i.Count > 0).Select(i => $"{i.Count} {i.Name}"))}.");

        return new RevitExportResult(
            new RevitPackage
            {
                Project = model.Project.Work,
                Levels = model.Levels.Select(l => new RevitLevel(l.Name, l.Elevation)).ToList(),
                Grids = model.GridAxes.Select(g => new RevitGrid(g.Name, g.StartX, g.StartY, g.EndX, g.EndY)).ToList(),
                Sections = used.DistinctBy(m => NameOf(m.Section)).Select(m => SectionTo(m.Section)).ToList(),
                Materials = used.DistinctBy(m => m.Material.Name).Select(m => MaterialTo(m.Material)).ToList(),
                Bars = bars,
                Supports = model.Supports.Select(s => new RevitSupport(PointOf(s.Node), s.Fixes)).ToList(),
                LastNumber = model.Members.Select(m => m.Id).DefaultIfEmpty(0).Max(),
                Warnings = warnings,
            },
            warnings);
    }

    /// <summary>Níveis e eixos; nome repetido ou eixo sem comprimento fica de fora com aviso.</summary>
    private static void References(StructuralModel model, RevitPackage package, List<string> warnings)
    {
        void Try(Action add)
        {
            try
            {
                add();
            }
            catch (ArgumentException e)
            {
                warnings.Add(e.Message);
            }
        }

        foreach (var l in package.Levels)
            Try(() => model.AddLevel(new Level(l.Name, l.Elevation)));
        foreach (var g in package.Grids)
            Try(() => model.AddGridAxis(new GridAxis(g.Name, g.StartX, g.StartY, g.EndX, g.EndY)));
    }

    /// <summary>Giro que põe a altura da seção da barra na direção <paramref name="up"/>.</summary>
    public static double RollFor(Member member, RevitPoint up)
    {
        ArgumentNullException.ThrowIfNull(member);
        ArgumentNullException.ThrowIfNull(up);
        var axes = new Member(member.Id, member.Start, member.End, member.Section, member.Material)
        {
            OffsetAtStart = member.OffsetAtStart,
            OffsetAtEnd = member.OffsetAtEnd,
        }.LocalAxes();
        var (y, z) = (Dot(1), Dot(2));
        double Dot(int row) => axes[row, 0] * up.X + axes[row, 1] * up.Y + axes[row, 2] * up.Z;
        if (Math.Sqrt(y * y + z * z) <= 1e-6)
            return 0;

        // z local girado de θ é −sen θ·y + cos θ·z, e y é cos θ·y + sen θ·z (Member.LocalAxes); deitado, a altura fica no −y.
        var roll = member.Section.AxisOnLocalY == SectionAxis.Y ? Math.Atan2(-z, -y) : Math.Atan2(-y, z);
        return Math.Abs(roll) < 1e-9 ? 0 : roll;
    }

    private static Member Segment(int id, Node a, Node b, Section section, Material material, RevitBar bar, bool first, bool last)
    {
        var (start, end) = (first ? ConnectionOf(bar.ReleasesAtStart) : EndConnection.Rigid, last ? ConnectionOf(bar.ReleasesAtEnd) : EndConnection.Rigid);

        // Torção solta nas duas pontas deixa a barra girar no próprio eixo; o "Pinned" do Revit solta as duas.
        if (first && last && start.Mx == 0 && end.Mx == 0)
            start = start with { Mx = EndConnection.RigidStiffness };
        return new Member(id, a, b, section, material)
        {
            RollAngle = RollFor(new Member(id, a, b, section, material), bar.Up),
            ConnectionAtStart = start,
            ConnectionAtEnd = end,
            Design = new MemberDesign { Role = bar.Kind switch { RevitBarKind.Column => MemberRole.Column, RevitBarKind.Brace => MemberRole.Brace, _ => MemberRole.Beam } },
            Placement = section.Bounds is null || bar.Justification == RevitJustification.Centroid
                ? null
                : new SectionPlacement
                {
                    Point = bar.Justification switch
                    {
                        RevitJustification.Top => InsertionPoint.TopCenter,
                        RevitJustification.Bottom => InsertionPoint.BottomCenter,
                        _ => InsertionPoint.MiddleCenter,
                    },
                },
        };
    }

    private static RevitBar BarOf(StructuralModel model, Member m, Member first, Member last)
    {
        var axes = m.LocalAxes();
        var flat = m.Section.AxisOnLocalY == SectionAxis.Y;

        // Perfil deitado: a altura da seção fica no −y local (CoreAdapters.ToCoreSection).
        var up = flat ? new RevitPoint(-axes[1, 0], -axes[1, 1], -axes[1, 2]) : new RevitPoint(axes[2, 0], axes[2, 1], axes[2, 2]);
        var role = model.EffectiveDesign(m).Role;
        var kind = role == MemberRole.Column || (role == MemberRole.Generic && Math.Abs(axes[0, 2]) > 0.999) ? RevitBarKind.Column
            : role is MemberRole.Brace or MemberRole.Tie ? RevitBarKind.Brace
            : RevitBarKind.Beam;

        // Pontas da peça: o nó que o trecho vizinho não usa. A barra segue o sentido do trecho de menor número.
        var (a, b) = (m.Start, m.End);
        var (atStart, atEnd) = (m.ConnectionAtStart, m.ConnectionAtEnd);
        if (first != last)
        {
            (Node Node, EndConnection Connection) Tip(Member end)
            {
                var free = model.PieceOf(m.Id)!.Members.Count(id => id != end.Id && Uses(model.GetMember(id), end.Start)) == 0;
                return free ? (end.Start, end.ConnectionAtStart) : (end.End, end.ConnectionAtEnd);
            }

            var (p, q) = (Tip(first), Tip(last));
            var forward = (q.Node.X - p.Node.X) * axes[0, 0] + (q.Node.Y - p.Node.Y) * axes[0, 1] + (q.Node.Z - p.Node.Z) * axes[0, 2] > 0;
            ((a, atStart), (b, atEnd)) = forward ? (p, q) : (q, p);
        }

        return new RevitBar(m.Id, kind, PointOf(a), PointOf(b), up, NameOf(m.Section), m.Material.Name)
        {
            Justification = flat ? RevitJustification.Centroid : m.Placement?.Point switch
            {
                InsertionPoint.TopLeft or InsertionPoint.TopCenter or InsertionPoint.TopRight => RevitJustification.Top,
                InsertionPoint.MiddleLeft or InsertionPoint.MiddleCenter or InsertionPoint.MiddleRight => RevitJustification.Center,
                InsertionPoint.BottomLeft or InsertionPoint.BottomCenter or InsertionPoint.BottomRight => RevitJustification.Bottom,
                _ => RevitJustification.Centroid,
            },
            ReleasesAtStart = ReleasesOf(atStart, m.Behavior),
            ReleasesAtEnd = ReleasesOf(atEnd, m.Behavior),
        };
    }

    private static bool Uses(Member m, Node n) => m.Start.Id == n.Id || m.End.Id == n.Id;

    /// <summary>Trechos da mesma barra física: mesma seção, mesmo material e mesma direção da altura.</summary>
    private static bool SameBar(Member a, Member b)
    {
        var (p, q) = (a.LocalAxes(), b.LocalAxes());
        var cos = p[2, 0] * q[2, 0] + p[2, 1] * q[2, 1] + p[2, 2] * q[2, 2];
        return a.Section == b.Section && a.Material == b.Material && a.IsPrismatic && b.IsPrismatic && Math.Abs(cos) > 0.9999;
    }

    private static EndConnection ConnectionOf(IReadOnlyList<bool>? released)
    {
        if (released is null)
            return EndConnection.Rigid;
        double K(int i) => released[i] ? 0 : EndConnection.RigidStiffness;
        return new EndConnection(K(0), K(1), K(2), K(3), K(4), K(5));
    }

    private static bool[]? ReleasesOf(EndConnection c, MemberBehavior behavior)
    {
        var r = c.Stiffnesses.Select(k => k == 0).ToArray();
        if (behavior == MemberBehavior.Truss)
            (r[4], r[5]) = (true, true);
        return r.Any(x => x) ? r : null;
    }

    /// <summary>Seção pelo nome no catálogo; senão pelas cotas (retângulo e círculo) ou pelas propriedades do Revit.</summary>
    private static Section? SectionOf(RevitSection s, bool timber)
    {
        if (ProfileCatalogs.FindAll(s.Name).FirstOrDefault() is { } profile)
            return profile.ToCoreSection();
        if (s.Shape == RevitShape.Rectangle && s.Width > 0 && s.Height > 0)
            return ConcreteSections.Create(timber ? ProfileShape.TimberRectangle : ProfileShape.ConcreteRectangle, Millimeters(("b", s.Width), ("h", s.Height))).ToCoreSection();
        if (s.Shape == RevitShape.Round && s.Height > 0)
            return ConcreteSections.Create(timber ? ProfileShape.TimberCircle : ProfileShape.ConcreteCircle, Millimeters(("d", s.Height))).ToCoreSection();
        return s.Area > 0 && s.StrongInertia > 0 && s.WeakInertia > 0 && s.Torsion > 0
            ? new Section(s.Name, s.Area, s.StrongInertia, s.WeakInertia, s.Torsion, WarpingConstant: s.Warping) { AxisOnLocalY = SectionAxis.X }
            : null;
    }

    private static Dictionary<string, double> Millimeters(params (string Name, double Meters)[] dims) =>
        dims.ToDictionary(d => d.Name, d => Math.Round(d.Meters * 1000, 3));

    /// <summary>Aço e madeira pelo nome na biblioteca, concreto pelo fck; senão, as propriedades do Revit.</summary>
    private static Material? MaterialOf(RevitMaterial m)
    {
        var name = RevitNames.MaterialKey(m.Name);
        var steel = m.Kind is RevitMaterialKind.Steel or RevitMaterialKind.Other
            ? SteelGrades.All.OrderByDescending(g => g.Name.Length).FirstOrDefault(g => name.Contains(RevitNames.MaterialKey(g.Name)))
            : null;
        if (steel is not null)
            return steel.ToCoreMaterial();
        var concrete = m.Kind is RevitMaterialKind.Concrete or RevitMaterialKind.PrecastConcrete;
        if (concrete && m.Fck is >= 20 and <= 90)
            return Concrete.FromFck(Math.Round(m.Fck, 1)).ToCoreMaterial(m.Kind == RevitMaterialKind.PrecastConcrete);
        if (!(m.ElasticModulus > 0) || !(m.ShearModulus > 0))
            return null;
        return new Material(m.Name, m.ElasticModulus, m.UnitWeight, m.ShearModulus, m.ThermalExpansion, m.UnitWeight / 9.80665)
        {
            Kind = m.Kind switch
            {
                RevitMaterialKind.Steel => MaterialKind.Steel,
                RevitMaterialKind.Concrete => MaterialKind.CastInPlaceConcrete,
                RevitMaterialKind.PrecastConcrete => MaterialKind.PrecastConcrete,
                RevitMaterialKind.Timber => MaterialKind.Timber,
                RevitMaterialKind.Aluminum => MaterialKind.Aluminum,
                _ => MaterialKind.Unspecified,
            },
        };
    }

    private static string NameOf(Section s) => s.Profile is { Arrangement: null } p ? p.Designation : s.Name;

    private static RevitSection SectionTo(Section s)
    {
        var profile = ProfileCatalogs.FindAll(NameOf(s)).FirstOrDefault();
        var shape = profile?.Shape switch
        {
            ProfileShape.ConcreteRectangle or ProfileShape.TimberRectangle => RevitShape.Rectangle,
            ProfileShape.ConcreteCircle or ProfileShape.TimberCircle => RevitShape.Round,
            _ => RevitShape.Other,
        };
        var flat = s.AxisOnLocalY == SectionAxis.Y;
        var (y, z) = s.Bounds is { } b ? (b.YMax - b.YMin, b.ZMax - b.ZMin) : (0, 0);
        return new RevitSection(NameOf(s), "", shape, flat ? z : y, flat ? y : z, s.Area, flat ? s.InertiaZ : s.InertiaY, flat ? s.InertiaY : s.InertiaZ,
            s.TorsionConstant, s.WarpingConstant);
    }

    private static RevitMaterial MaterialTo(Material m) => new(
        m.Name,
        m.Kind switch
        {
            MaterialKind.Steel => RevitMaterialKind.Steel,
            MaterialKind.CastInPlaceConcrete => RevitMaterialKind.Concrete,
            MaterialKind.PrecastConcrete => RevitMaterialKind.PrecastConcrete,
            MaterialKind.Timber => RevitMaterialKind.Timber,
            MaterialKind.Aluminum => RevitMaterialKind.Aluminum,
            _ => RevitMaterialKind.Other,
        },
        m.ElasticModulus, m.ShearModulus, m.UnitWeight, m.ThermalExpansion,
        // O modelo não guarda o fck: vem do nome que Concrete dá ("C30").
        m.Kind is MaterialKind.CastInPlaceConcrete or MaterialKind.PrecastConcrete && m.Name.StartsWith('C')
            && double.TryParse(m.Name.AsSpan(1), System.Globalization.CultureInfo.CurrentCulture, out var fck) ? fck : 0);

    private static RevitPoint PointOf(Node n) => new(n.X, n.Y, n.Z);

    /// <summary>Posição do ponto ao longo da barra (m) se ele cai sobre o eixo, longe das pontas; senão, nulo.</summary>
    private static double? Along(RevitPoint a, RevitPoint b, RevitPoint n)
    {
        var (dx, dy, dz) = (b.X - a.X, b.Y - a.Y, b.Z - a.Z);
        var length = Math.Sqrt(dx * dx + dy * dy + dz * dz);
        var (px, py, pz) = (n.X - a.X, n.Y - a.Y, n.Z - a.Z);
        var t = (px * dx + py * dy + pz * dz) / length;
        if (t <= Tolerance || t >= length - Tolerance)
            return null;
        var off = Math.Sqrt(Math.Max(0, px * px + py * py + pz * pz - t * t));
        return off <= Tolerance ? t : null;
    }

    /// <summary>Junta pontas próximas num nó, procurando nas células vizinhas para não separar as que caem na divisa.</summary>
    private sealed class NodeFinder(StructuralModel model)
    {
        private readonly Dictionary<(long, long, long), List<Node>> _cells = [];

        public Node At(RevitPoint p)
        {
            if (Find(p) is { } found)
                return found;
            var node = model.AddNode(model.Nodes.Count + 1, p.X, p.Y, p.Z);
            var key = Cell(p);
            if (!_cells.TryGetValue(key, out var list))
                _cells[key] = list = [];
            list.Add(node);
            return node;
        }

        public Node? Find(RevitPoint p)
        {
            var (x, y, z) = Cell(p);
            return (from i in new[] { x - 1, x, x + 1 }
                    from j in new[] { y - 1, y, y + 1 }
                    from k in new[] { z - 1, z, z + 1 }
                    where _cells.ContainsKey((i, j, k))
                    from n in _cells[(i, j, k)]
                    let d = PointOf(n).DistanceTo(p)
                    where d <= Tolerance
                    orderby d
                    select n).FirstOrDefault();
        }

        private static (long, long, long) Cell(RevitPoint p) =>
            ((long)Math.Floor(p.X / Tolerance), (long)Math.Floor(p.Y / Tolerance), (long)Math.Floor(p.Z / Tolerance));
    }
}
