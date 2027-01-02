using Reacao.Codes.Wind;
using Reacao.Core.Model;

namespace Reacao.Codes.Concrete;

/// <summary>Um arranjo parcial da sobrecarga: o que diz a descrição do caso e quais cargas ficam nele.</summary>
/// <param name="Description">Onde a sobrecarga fica, para a tela e o memorial.</param>
/// <param name="Keep">A carga (ou os trechos dela) que fica neste arranjo; vazio quando sai inteira.</param>
public sealed record LiveLoadArrangement(string Description, Func<object, IEnumerable<object>> Keep);

/// <summary>
/// Alternância da sobrecarga entre vãos (NBR 6118:2023, 14.6.6.3), dispensada só com carga variável até 5 kN/m² e no máximo
/// metade da total. Em cada direção do piso: vãos alternados (o maior momento positivo e o negativo do vão descarregado) e dois
/// vãos vizinhos a cada três (o maior negativo no apoio entre eles), os arranjos da EN 1992-1-1, 5.1.3; e o xadrez nas lajes.
/// Dois em cada três dão 97 % do negativo do arranjo exato (vizinhos carregados e os outros alternados) em vãos iguais.
/// <para>
/// Os vãos saem da geometria: panos, lajes e trechos de viga ganham um número em cada direção, que sobe de um ao cruzar um
/// apoio. Primeiro o apoio é qualquer viga (vão da laje e da viga secundária) e depois só pilar e parede (vão da viga principal,
/// que pode ter mais de um pano). Quando os dois dão o mesmo arranjo, ele entra uma vez.
/// </para>
/// </summary>
public static class LiveLoadArrangements
{
    private const double Tolerance = 0.25; // laje lançada na face da viga em vez de no eixo
    private const double Minimum = 0.3;    // encosto menor que isto não conta como borda comum

    private enum Prop { None, Beam, Column }

    /// <summary>Pano, laje ou trecho de viga entre apoios.</summary>
    private sealed class Region
    {
        public Plate? Plate { get; init; }
        public LoadPanel? Panel { get; init; }
        public Member? Member { get; init; }
        public double From { get; init; }
        public double To { get; init; }
        public IReadOnlyList<Vector3> Outline { get; init; } = [];
        public double Live { get; set; }
        public double Dead { get; set; }
        public bool Loaded { get; set; }
        public Vector3 Center => Outline.Aggregate(Vector3.Zero, (a, b) => a + b) * (1.0 / Outline.Count);
        public double Length => To - From;
        public bool IsArea => Member is null;
    }

    /// <summary>Vizinhança entre duas regiões: o passo em X e em Y vale quando o apoio entre elas é pelo menos o pedido.</summary>
    private readonly record struct Link(int A, int B, int StepX, int StepY, Prop Prop, double Weight, bool Weak = false);

    /// <summary>A sobrecarga que pode ser alternada: ação variável de uso normal, sozinha ou já com os arranjos dela.</summary>
    public static bool CanArrange(StructuralModel model, LoadCase c) =>
        c is { Nature: LoadNature.Variable, Occurrence: LoadOccurrence.Normal, Imperfection: null }
        && model.GroupOf(c) is var g && (g is null || (g.IsArrangement && ReferenceEquals(g.Cases[0], c)));

    /// <summary>
    /// Arranjos parciais do modelo, os mesmos para todos os casos de <see cref="CanArrange"/>; vazio quando a norma dispensa, quando
    /// não há vãos vizinhos carregados ou quando o piso não é de concreto. Com <paramref name="always"/>, não olha a dispensa.
    /// </summary>
    public static IReadOnlyList<LiveLoadArrangement> Of(StructuralModel model, bool always = false)
    {
        var cases = model.LoadCases.Where(c => CanArrange(model, c)).ToList();
        if (cases.Count == 0)
            return [];
        var beams = model.Members.Where(m => Math.Abs(m.EndPoint.Z - m.StartPoint.Z) < 0.5 * m.Length && m.Length > 0.05).ToList();
        var columns = model.Members.Where(m => Math.Abs(m.EndPoint.Z - m.StartPoint.Z) > 0.8 * m.Length).SelectMany(m => new[] { m.StartPoint, m.EndPoint })
            .Concat(model.Supports.Select(s => At(s.Node))).Distinct().ToList();
        var (regions, links) = Regions(model, beams, columns);
        Load(model, cases, regions);
        links.AddRange(Edges(model, regions, columns));
        Spread(regions, links);

        var unloaded = new Dictionary<string, (HashSet<int> Out, string Text)>(StringComparer.Ordinal);
        foreach (var least in new[] { Prop.Beam, Prop.Column })
        {
            var (x, y, floor) = Number(regions.Count, links, least);
            // O piso inteiro entra quando alguma região dele passa do limite; os outros seguem dispensados.
            var floors = Enumerable.Range(0, regions.Count).GroupBy(i => floor[i])
                .Where(g => IsConcrete(g.Select(i => regions[i])) && (always || g.Any(i => Exceeds(regions[i]))))
                .Select(g => g.ToList()).ToList();
            foreach (var (label, axis) in new[] { (x, "X"), (y, "Y") })
            {
                for (var k = 0; k < 2; k++)
                    Add(i => label[i] % 2 == k, [label], $"vãos alternados na direção {axis}");
                for (var k = 0; k < 3; k++)
                    Add(i => label[i] % 3 != k, [label], $"dois vãos vizinhos a cada três na direção {axis}");
            }

            if (least == Prop.Beam)
                for (var k = 0; k < 2; k++)
                    Add(i => (x[i] + y[i]) % 2 == k, [x, y], "vãos em xadrez");

            void Add(Func<int, bool> loaded, int[][] labels, string text)
            {
                // Piso de um vão só na direção não alterna: fica carregado.
                var out_ = floors.Where(f => labels.All(l => f.Any(i => l[i] != l[f[0]]))).SelectMany(f => f).Where(i => regions[i].Loaded && !loaded(i)).ToHashSet();
                if (out_.Count > 0 && floors.SelectMany(f => f).Any(i => regions[i].Loaded && !out_.Contains(i)))
                    unloaded.TryAdd(string.Join(",", out_.Order()), (out_, text));
            }
        }

        return [.. unloaded.Values.Select(u => new LiveLoadArrangement(u.Text, Filter(regions, u.Out)))];
    }

    /// <summary>
    /// Lajes de concreto contínuas que passam do limite da dispensa e têm a sobrecarga em todos os vãos ao mesmo tempo. <c>Inside</c>:
    /// os vãos são da mesma placa, que os arranjos não dividem; senão, faltam os casos que <see cref="Of"/> daria.
    /// </summary>
    public static IReadOnlyList<(Plate Plate, bool Inside)> SlabsAtOnce(StructuralModel model)
    {
        var cases = model.LoadCases.Where(c => CanArrange(model, c)).ToList();
        if (cases.Count == 0 || model.Plates.Count == 0)
            return [];
        // Sem laje que possa entrar na lista, as regiões não precisam ser montadas (prédio de aço com steel deck: 13 s).
        if (!model.Plates.Any(Candidate))
            return [];
        var beams = model.Members.Where(m => Math.Abs(m.EndPoint.Z - m.StartPoint.Z) < 0.5 * m.Length && m.Length > 0.05).ToList();
        var columns = model.Members.Where(m => Math.Abs(m.EndPoint.Z - m.StartPoint.Z) > 0.8 * m.Length).Select(m => m.StartPoint.Z > m.EndPoint.Z ? m.StartPoint : m.EndPoint)
            .Concat(model.Supports.Where(s => s.Fixes[2]).Select(s => At(s.Node))).Distinct().ToList();
        var (regions, _) = Regions(model, beams, columns);
        Load(model, cases, regions);
        var links = Edges(model, regions, columns);
        var ungrouped = cases.Any(c => model.GroupOf(c) is null) && Of(model).Count > 0;
        var found = new List<(Plate, bool)>();
        for (var i = 0; i < regions.Count; i++)
        {
            if (regions[i].Plate is not { } plate || !Exceeds(regions[i]) || !Candidate(plate))
                continue;
            // Apoio dentro da placa, a mais de 30 cm das bordas: viga pelo meio dela, pilar pelo topo. Mola (radier) não conta.
            bool Within(Vector3 p) => plate.Outline.Any(v => Math.Abs(v.Z - p.Z) < 0.5) && WindIsopleths.Inside((p.X, p.Y), [.. plate.Outline.Select(v => (v.X, v.Y))])
                && Sides(plate.Outline).All(s => Distance(new(p.X, p.Y, s.A.Z), s.A, (s.B - s.A).Normalized(), (s.B - s.A).Length, Minimum) is null);
            if (beams.Any(m => Within((m.StartPoint + m.EndPoint) * 0.5)) || columns.Any(Within))
                found.Add((plate, true));
            else if (ungrouped && !plate.Hinged && links.Any(l => l.Prop >= Prop.Beam && (l.A == i || l.B == i) && regions[l.A == i ? l.B : l.A] is { Plate: not null, Loaded: true }))
                found.Add((plate, false));
        }

        return found;
    }

    private static bool Candidate(Plate plate) => plate.Kind == PlateKind.Slab && ConcreteMemberDesigner.IsConcrete(plate.Material)
        && plate.System is not ({ PinnedRibs: true } or { Type: SlabType.PrestressedJoist or SlabType.HollowCore or SlabType.SteelDeck });

    // A norma não dispensa a alternância com mais de 5 kN/m² ou mais da metade da carga total. O pano só reparte carga: a metade se
    // confere nas vigas que o recebem, que têm o peso próprio delas.
    private static bool Exceeds(Region r) => r.Live > 1e-9 && ((r.IsArea && r.Live > 5 + 1e-9) || (r.Panel is null && r.Live > r.Dead * (1 + 1e-6)));

    private static Vector3 At(Node n) => new(n.X, n.Y, n.Z);

    private static bool IsConcrete(IEnumerable<Region> floor)
    {
        var all = floor.ToList();
        var beams = all.Where(r => r.Member is not null).ToList();
        return beams.Count > 0 ? beams.Any(r => ConcreteMemberDesigner.IsConcrete(r.Member!.Material)) : all.Any(r => r.Plate is { } p && ConcreteMemberDesigner.IsConcrete(p.Material));
    }

    private static (List<Region> Regions, List<Link> Links) Regions(StructuralModel model, List<Member> beams, List<Vector3> columns)
    {
        var regions = new List<Region>();
        var links = new List<Link>();
        foreach (var p in model.Plates.Where(p => p.Kind == PlateKind.Slab && Math.Abs(PlaneGeometry.Normal(p.Outline).Z) > 0.7))
            regions.Add(new Region { Plate = p, Outline = p.Outline });
        foreach (var p in model.LoadPanels.Where(p => Math.Abs(PlaneGeometry.Normal(p.Outline).Z) > 0.7))
            regions.Add(new Region { Panel = p, Outline = p.Outline });

        var ends = new Dictionary<int, List<(int Region, Member Member, Vector3 Out)>>();
        foreach (var m in beams)
        {
            var (a, axis) = (m.StartPoint, (m.EndPoint - m.StartPoint).Normalized());
            var stops = new List<(double At, Prop Prop)>();
            foreach (var c in columns)
                if (Distance(c, a, axis, m.Length) is { } t && t > 0.05 && t < m.Length - 0.05)
                    stops.Add((t, Prop.Column));
            foreach (var o in beams)
                if (o != m && Height(o) >= Height(m) - 1e-6 && Cross(m, o) is var (t, s) && t > 0.05 && t < m.Length - 0.05 && s > 0.05 && s < o.Length - 0.05)
                    stops.Add((t, Prop.Beam));
            var from = 0.0;
            var first = regions.Count;
            foreach (var g in stops.OrderBy(s => s.At).Append((m.Length, Prop.None)))
            {
                if (g.Item1 - from < 0.05)
                {
                    // Pilar no mesmo ponto da viga que cruza: vale o pilar.
                    if (g.Item2 == Prop.Column && links.Count > 0 && links[^1].B == regions.Count)
                        links[^1] = links[^1] with { Prop = Prop.Column };
                    continue;
                }

                regions.Add(new Region { Member = m, From = from, To = g.Item1, Outline = [a + axis * from, a + axis * g.Item1] });
                if (g.Item2 != Prop.None)
                    links.Add(Along(regions.Count - 1, regions.Count, axis, g.Item2, m.Length));
                from = g.Item1;
            }

            Ends(m.Start.Id).Add((first, m, axis));
            Ends(m.End.Id).Add((regions.Count - 1, m, axis * -1));
            List<(int, Member, Vector3)> Ends(int node) => ends.TryGetValue(node, out var l) ? l : ends[node] = [];
        }

        // Barras seguidas no nó: o mesmo vão quando nada as apoia ali.
        foreach (var (node, list) in ends)
        {
            var at = At(model.GetNode(node));
            var column = columns.Any(c => (c - at).Length < 0.05);
            for (var i = 0; i < list.Count; i++)
                for (var j = i + 1; j < list.Count; j++)
                {
                    var (p, q) = (list[i], list[j]);
                    if (Vector3.Dot(p.Out, q.Out) > -0.9)
                    {
                        links.Add(new(p.Region, q.Region, 0, 0, Prop.None, 0, true));
                        continue;
                    }

                    var across = list.Where(o => Math.Abs(Vector3.Dot(o.Out, p.Out)) < 0.95 && Height(o.Member) >= Math.Min(Height(p.Member), Height(q.Member)) - 1e-6).ToList();
                    var beam = across.Any(o => across.Any(r => Vector3.Dot(o.Out, r.Out) < -0.7))
                        || beams.Any(o => Height(o) >= Height(p.Member) - 1e-6 && Math.Abs(Vector3.Dot((o.EndPoint - o.StartPoint).Normalized(), p.Out)) < 0.95
                            && Distance(at, o.StartPoint, (o.EndPoint - o.StartPoint).Normalized(), o.Length) is { } s && s > 0.05 && s < o.Length - 0.05);
                    links.Add(Along(p.Region, q.Region, q.Out, column ? Prop.Column : beam ? Prop.Beam : Prop.None, p.Member.Length + q.Member.Length));
                }
        }

        // Pórticos paralelos: as vigas que saem para o mesmo lado das duas pontas de uma viga transversal são o mesmo vão.
        foreach (var m in beams)
        {
            var axis = (m.EndPoint - m.StartPoint).Normalized();
            foreach (var p in ends[m.Start.Id].Where(e => Math.Abs(Vector3.Dot(e.Out, axis)) < 0.5))
                foreach (var q in ends[m.End.Id].Where(e => Vector3.Dot(e.Out, p.Out) > 0.9))
                    links.Add(new(p.Region, q.Region, 0, 0, Prop.None, Math.Min(p.Member.Length, q.Member.Length)));
        }

        return (regions, links);
    }

    // Vizinhança no sentido de "axis", de A para B: um passo na direção do eixo, nenhum na outra.
    private static Link Along(int a, int b, Vector3 axis, Prop prop, double weight) => Math.Abs(axis.X) >= Math.Abs(axis.Y)
        ? new(a, b, Math.Sign(axis.X), 0, prop, weight) : new(a, b, 0, Math.Sign(axis.Y), prop, weight);

    /// <summary>Bordas comuns entre panos e lajes, e as vigas que correm nas bordas deles.</summary>
    private static List<Link> Edges(StructuralModel model, List<Region> regions, List<Vector3> columns)
    {
        var links = new List<Link>();
        var beams = regions.Where(r => !r.IsArea).ToList();
        var walls = model.Plates.Where(p => p.Kind == PlateKind.Wall).SelectMany(p => Sides(p.Outline)).Where(s => Math.Abs(s.B.Z - s.A.Z) < 0.1 * (s.B - s.A).Length).ToList();
        for (var i = 0; i < regions.Count; i++)
        {
            if (!regions[i].IsArea)
                continue;
            foreach (var side in Sides(regions[i].Outline))
            {
                for (var j = 0; j < regions.Count; j++)
                {
                    if (j == i || (regions[j].IsArea && j < i))
                        continue;
                    if (!regions[j].IsArea)
                    {
                        if (Overlap(side.A, side.B, regions[j].Outline[0], regions[j].Outline[1]) is var (f, t) && t - f > 0.5 * Math.Min(regions[j].Length, (side.B - side.A).Length))
                            links.Add(new(i, j, 0, 0, Prop.None, t - f, true));
                        continue;
                    }

                    foreach (var other in Sides(regions[j].Outline))
                    {
                        if (Overlap(side.A, side.B, other.A, other.B) is not var (from, to))
                            continue;
                        var axis = (side.B - side.A).Normalized();
                        var (a, b) = (side.A + axis * from, side.A + axis * to);
                        bool Under(Vector3 p, Vector3 q) => Overlap(a, b, p, q) is var (f, t) && t - f > 0.5 * (to - from);
                        var prop = columns.Any(c => Distance(c, a, axis, to - from, Tolerance) is not null) || walls.Any(w => Under(w.A, w.B)) ? Prop.Column
                            : beams.Any(r => Under(r.Outline[0], r.Outline[1])) ? Prop.Beam : Prop.None;
                        var step = regions[j].Center - regions[i].Center;
                        links.Add(Math.Abs(axis.X) >= Math.Abs(axis.Y) ? new(i, j, 0, Math.Sign(step.Y), prop, to - from) : new(i, j, Math.Sign(step.X), 0, prop, to - from));
                    }
                }
            }
        }

        return links;
    }

    /// <summary>
    /// Número do vão de cada região em X e em Y, a partir de zero em cada piso. Num piso irregular as vizinhanças podem se
    /// contradizer: valem primeiro as de pilar (na passada dos pilares) e as de borda maior.
    /// </summary>
    private static (int[] X, int[] Y, int[] Floor) Number(int count, List<Link> links, Prop least)
    {
        var parent = Enumerable.Range(0, count).ToArray();
        var offset = new (int X, int Y)[count];
        (int Root, int X, int Y) Find(int i)
        {
            var (x, y) = (0, 0);
            for (; parent[i] != i; i = parent[i])
                (x, y) = (x + offset[i].X, y + offset[i].Y);
            return (i, x, y);
        }

        foreach (var l in links.OrderBy(l => l.Weak ? 2 : least == Prop.Column && l.Prop == Prop.Column ? 0 : 1).ThenByDescending(l => l.Weight))
        {
            var (a, b) = (Find(l.A), Find(l.B));
            if (a.Root == b.Root)
                continue;
            var on = l.Prop >= least;
            parent[b.Root] = a.Root;
            offset[b.Root] = (a.X + (on ? l.StepX : 0) - b.X, a.Y + (on ? l.StepY : 0) - b.Y);
        }

        var found = Enumerable.Range(0, count).Select(Find).ToList();
        var low = found.GroupBy(f => f.Root).ToDictionary(g => g.Key, g => (X: g.Min(f => f.X), Y: g.Min(f => f.Y)));
        return ([.. found.Select(f => f.X - low[f.Root].X)], [.. found.Select(f => f.Y - low[f.Root].Y)], [.. found.Select(f => f.Root)]);
    }

    /// <summary>Carga para baixo em cada região, por m² nas áreas e por metro nas vigas.</summary>
    private static void Load(StructuralModel model, List<LoadCase> live, List<Region> regions)
    {
        var plates = regions.Where(r => r.Plate is not null).ToDictionary(r => r.Plate!.Id);
        var panels = regions.Where(r => r.Panel is not null).ToDictionary(r => r.Panel!.Id);
        var pieces = regions.Where(r => r.Member is not null).ToLookup(r => r.Member!.Id);
        foreach (var c in model.LoadCases)
        {
            var isLive = live.Contains(c);
            if (!isLive && c is not { Nature: LoadNature.Permanent, Imperfection: null })
                continue;
            void Put(Region r, double down)
            {
                if (isLive)
                {
                    r.Live += Math.Max(down, 0);
                    r.Loaded |= down > 0;
                }
                else
                {
                    r.Dead += down;
                }
            }

            foreach (var p in c.PlatePressures)
                if (plates.TryGetValue(p.Plate, out var r))
                    Put(r, Down(p, r.Plate!));
            foreach (var p in c.PanelLoads.Where(p => p.Direction == LoadDirection.GlobalZ))
                if (panels.TryGetValue(p.Panel, out var r))
                    Put(r, -p.Value);
            foreach (var load in c.UniformLoads.Cast<object>().Concat(c.DistributedLoads).Concat(c.PointLoads))
                if (OnMember(load) is var (id, _, _))
                    foreach (var r in pieces[id])
                        if (Clip(load, r) is { } part)
                            Put(r, Total(part) / r.Length);
            if (c.IncludeSelfWeight)
                foreach (var r in regions)
                    r.Dead += c.SelfWeightFactor * (r.Plate is { } s ? s.System?.SelfWeight ?? s.Material.UnitWeight * s.Thickness
                        : r.Member is { } m ? m.Material.UnitWeight * m.Section.Area : 0);
        }
    }

    // A viga leva também a carga das lajes e panos em que encosta: sem isso, uma viga com pouca carga direta passaria do limite sozinha.
    private static void Spread(List<Region> regions, List<Link> links)
    {
        foreach (var l in links.Where(l => regions[l.A].IsArea && !regions[l.B].IsArea))
        {
            var (area, beam) = (regions[l.A], regions[l.B]);
            var strip = PlaneGeometry.Area(area.Outline) / Sides(area.Outline).Sum(s => (s.B - s.A).Length);
            beam.Live += area.Live * strip;
            beam.Dead += area.Dead * strip;
        }
    }

    private static double Down(PlatePressure p, Plate plate) => p.Direction switch
    {
        ShellLoadDirection.GlobalZ => -p.Value,
        ShellLoadDirection.LocalZ => -p.Value * PlaneGeometry.Normal(plate.Outline).Z,
        _ => 0,
    };

    private static (int Member, double From, double To)? OnMember(object load) => load switch
    {
        MemberUniformLoad { Direction: LoadDirection.GlobalZ, Value: < 0 } u => (u.Member.Id, 0, u.Member.Length),
        MemberDistributedLoad { Direction: LoadDirection.GlobalZ } d when d.StartValue + d.EndValue < 0 => (d.Member.Id, d.StartPosition, d.EndPosition ?? d.Member.Length),
        MemberPointLoad { Direction: LoadDirection.GlobalZ, Value: < 0 } p => (p.Member.Id, p.Position, p.Position),
        _ => null,
    };

    private static double Total(object load) => load switch
    {
        MemberUniformLoad u => -u.Value * u.Member.Length,
        MemberDistributedLoad d => -(d.StartValue + d.EndValue) / 2 * ((d.EndPosition ?? d.Member.Length) - d.StartPosition),
        MemberPointLoad p => -p.Value,
        _ => 0,
    };

    // A parte da carga da barra que cai no trecho; a própria carga quando cai inteira.
    private static object? Clip(object load, Region r)
    {
        var (_, from, to) = OnMember(load)!.Value;
        if (load is MemberPointLoad)
            return from >= r.From - 1e-9 && (from < r.To - 1e-9 || r.To >= r.Member!.Length - 1e-6) ? load : null;
        if (from >= r.From - 1e-6 && to <= r.To + 1e-6)
            return load;
        var (a, b) = (Math.Max(from, r.From), Math.Min(to, r.To));
        if (b - a < 1e-6)
            return null;
        return load switch
        {
            MemberUniformLoad u => new MemberDistributedLoad(u.Member, u.Direction, u.Value, u.Value, a, b, u.Projected),
            MemberDistributedLoad d => d with { StartPosition = a, EndPosition = b, StartValue = Value(d, a), EndValue = Value(d, b) },
            _ => null,
        };
        double Value(MemberDistributedLoad d, double x) => d.StartValue + (d.EndValue - d.StartValue) * (x - from) / (to - from);
    }

    private static Func<object, IEnumerable<object>> Filter(List<Region> regions, HashSet<int> out_)
    {
        var plates = out_.Where(i => regions[i].Plate is not null).ToDictionary(i => regions[i].Plate!.Id, i => regions[i].Plate!);
        var panels = out_.Where(i => regions[i].Panel is not null).Select(i => regions[i].Panel!.Id).ToHashSet();
        var pieces = regions.Select((r, i) => (Region: r, Out: out_.Contains(i))).Where(r => r.Region.Member is not null).ToLookup(r => r.Region.Member!.Id);
        return load => load switch
        {
            PlatePressure p => plates.TryGetValue(p.Plate, out var plate) && Down(p, plate) > 0 ? [] : [load],
            PanelLoad p => p is { Direction: LoadDirection.GlobalZ, Value: < 0 } && panels.Contains(p.Panel) ? [] : [load],
            _ when OnMember(load) is var (id, _, _) && pieces[id].Any(r => r.Out) => pieces[id].Where(r => !r.Out).Select(r => Clip(load, r.Region)).OfType<object>(),
            _ => [load],
        };
    }

    // Geometria

    private static double Height(Member m) => m.Section.Bounds is { } b ? b.ZMax - b.ZMin : 0;

    private static IEnumerable<(Vector3 A, Vector3 B)> Sides(IReadOnlyList<Vector3> outline) => outline.Select((p, i) => (p, outline[(i + 1) % outline.Count])).Where(s => (s.Item2 - s.p).Length > 1e-6);

    // Posição do ponto na linha quando ele está sobre ela (com a folga também nas pontas).
    private static double? Distance(Vector3 p, Vector3 a, Vector3 axis, double length, double tolerance = 0.05)
    {
        var t = Vector3.Dot(p - a, axis);
        return t > -tolerance && t < length + tolerance && (p - a - axis * t).Length < tolerance ? t : null;
    }

    // Trecho comum de dois segmentos na mesma linha, medido no primeiro.
    private static (double From, double To)? Overlap(Vector3 a, Vector3 b, Vector3 c, Vector3 d)
    {
        var length = (b - a).Length;
        var axis = (b - a).Normalized();
        var (s, t) = (Vector3.Dot(c - a, axis), Vector3.Dot(d - a, axis));
        var (from, to) = (Math.Max(0, Math.Min(s, t)), Math.Min(length, Math.Max(s, t)));
        return to - from > Minimum && (c - a - axis * s).Length < Tolerance && (d - a - axis * t).Length < Tolerance ? (from, to) : null;
    }

    // Cruzamento de duas vigas em planta, na mesma cota: posição em cada uma.
    private static (double T, double S)? Cross(Member m, Member o)
    {
        var (a, u) = (m.StartPoint, (m.EndPoint - m.StartPoint).Normalized());
        var (b, v) = (o.StartPoint, (o.EndPoint - o.StartPoint).Normalized());
        var det = u.X * v.Y - u.Y * v.X;
        if (Math.Abs(det) < 0.3)
            return null;
        var (dx, dy) = (b.X - a.X, b.Y - a.Y);
        var (t, s) = ((dx * v.Y - dy * v.X) / det, (dx * u.Y - dy * u.X) / det);
        return t > -0.05 && t < m.Length + 0.05 && s > -0.05 && s < o.Length + 0.05 && Math.Abs(a.Z + u.Z * t - b.Z - v.Z * s) < 0.05 ? (t, s) : null;
    }
}
