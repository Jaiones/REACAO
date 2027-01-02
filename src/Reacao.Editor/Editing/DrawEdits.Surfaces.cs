using System.Collections.Immutable;
using Reacao.Core.Model;
using Reacao.Editor.Document;
using Reacao.Editor.Scene;

namespace Reacao.Editor.Editing;

// Mover e copiar lajes, panos e cascas com as cargas deles (roadmap 5.4b). As lajes e os panos são objetos de contorno
// (sem nós no documento); as cascas andam pelos nós delas.
public static partial class DrawEdits
{
    private static bool HasSurfaces(ModelDocument d, SelectionSet s) =>
        s.Plates.Any(d.Plates.ContainsKey) || s.Panels.Any(d.LoadPanels.ContainsKey) || d.Stairs.Any(x => s.Stairs.Contains(x.Id));

    private static Vector3 Point(Vector3 p, Func<Vec3, Vec3> f)
    {
        var r = f(new Vec3(p.X, p.Y, p.Z));
        return new Vector3(Exact(r.X), Exact(r.Y), Exact(r.Z));
    }

    private static Vector3 Direction(Vector3 v, Func<Vec3, Vec3> linear)
    {
        var r = linear(new Vec3(v.X, v.Y, v.Z));
        return new Vector3(r.X, r.Y, r.Z);
    }

    /// <summary>
    /// No espelho a ordem dos vértices se inverte (mantendo o primeiro), para a normal, o z local e as pressões
    /// continuarem do mesmo lado.
    /// </summary>
    private static IReadOnlyList<T> Ordered<T>(IReadOnlyList<T> list, bool mirror) =>
        mirror ? list.Select((_, j) => list[(list.Count - j) % list.Count]).ToList() : list;

    private static bool IsMirror(Func<Vec3, Vec3> linear) =>
        Vec3.Dot(Vec3.Cross(linear(Vec3.UnitX), linear(Vec3.UnitY)), linear(Vec3.UnitZ)) < 0;

    /// <summary>A laje levada pela transformação: contorno, aberturas, eixo local, regiões e cabos (todos em coordenadas do modelo).</summary>
    private static Plate Transformed(Plate p, Func<Vec3, Vec3> point, Func<Vec3, Vec3> linear, bool mirror)
    {
        IReadOnlyList<Vector3> Outline(IReadOnlyList<Vector3> o) => Ordered(o.Select(v => Point(v, point)).ToList(), mirror);
        return p with
        {
            Outline = Outline(p.Outline),
            Openings = p.Openings?.Select(Outline).ToList(),
            LocalAxisX = p.LocalAxisX is { } x ? Direction(x, linear) : null,
            Regions = p.Regions?.Select(r => r with { Outline = Outline(r.Outline) }).ToList(),
            Tendons = p.Tendons?.Select(t => t with { Path = t.Path.Select(v => Point(v, point)).ToList() }).ToList(),
        };
    }

    /// <summary>
    /// A barra que mudou de comprimento leva junto, na mesma proporção, a posição das cargas e dos furos dela. Sem isso, a
    /// carga passava da ponta da barra encurtada e o modelo não calculava nem gravava; na barra alongada, a carga de ponta a
    /// ponta deixava de cobrir o fim.
    /// </summary>
    internal static ModelDocument LoadsFollowMembers(ModelDocument before, ModelDocument after)
    {
        var ratio = new Dictionary<int, double>();
        foreach (var m in after.Members.Values)
        {
            if (!before.Members.TryGetValue(m.Id, out var old))
                continue;
            var (l0, l1) = (Length(before, old), Length(after, m));
            if (l0 > 0 && l1 > 0 && Math.Abs(l1 - l0) > 1e-9)
                ratio[m.Id] = l1 / l0;
        }

        if (ratio.Count == 0)
            return after;
        double K(Member m) => ratio.GetValueOrDefault(m.Id, 1);
        return BucklingFollowsMembers(before, ratio, after) with
        {
            LoadCases = after.LoadCases.Select(c => c with { Loads = c.Loads.Select(l => Stretched(l, K)).ToImmutableList() }).ToImmutableList(),
        };
    }

    private static double Length(ModelDocument d, Member m)
    {
        var (a, b) = (d.Nodes[m.Start.Id], d.Nodes[m.End.Id]);
        return new Vec3(b.X - a.X, b.Y - a.Y, b.Z - a.Z).Length;
    }

    /// <summary>
    /// Furos, comprimentos de flambagem e Lb digitados em metros e posições dos travamentos acompanham a barra (ou a peça)
    /// que mudou de comprimento: o pilar de 5 m levado a 7 m seguia verificado com K·L = 5 m, sem aviso.
    /// </summary>
    private static ModelDocument BucklingFollowsMembers(ModelDocument before, Dictionary<int, double> ratio, ModelDocument after)
    {
        var chains = new Dictionary<int, IReadOnlyList<int>>();
        foreach (var p in after.Pieces.Where(p => p.Members.Any(ratio.ContainsKey) && p.Members.All(before.Members.ContainsKey)))
            foreach (var id in p.Members)
                chains[id] = p.Members;
        var members = after.Members;
        foreach (var id in ratio.Keys.Union(chains.Keys))
        {
            var m = Stretched(after.Members[id], ratio.GetValueOrDefault(id, 1));
            var chain = chains.GetValueOrDefault(id) ?? [id];
            // Fronteiras dos trechos da peça antes e depois, medidas do início dela.
            List<double> from = [0], to = [0];
            foreach (var part in chain)
            {
                var length = Length(before, before.Members[part]);
                from.Add(from[^1] + length);
                to.Add(to[^1] + length * ratio.GetValueOrDefault(part, 1));
            }

            var old = CriterionEdits.Effective(after, m);
            var next = Stretched(old, from, to);
            if (next != old)
            {
                var fields = old.Differences(next);
                m = m.With(criterion: m.Criterion is { } link ? (link with { Own = (link.Own ?? []).Union(fields).ToList() }, next) : (null, next));
            }

            if (!ReferenceEquals(m, after.Members[id]))
                members = members.SetItem(id, m);
        }

        return after with { Members = members };
    }

    private static MemberDesign Stretched(MemberDesign d, List<double> from, List<double> to)
    {
        double At(double x)
        {
            if (x >= from[^1])
                return x * to[^1] / from[^1];
            var i = Math.Max(from.FindLastIndex(v => v <= x), 0);
            return to[i] + (x - from[i]) / (from[i + 1] - from[i]) * (to[i + 1] - to[i]);
        }

        // O comprimento digitado que é a distância entre dois nós da peça (folga de 1 %) vale pelo maior desses trechos depois
        // da edição; sem trecho igual, cresce como a peça..
        double Longest(double l)
        {
            var best = 0.0;
            for (var i = 0; i < from.Count; i++)
                for (var j = i + 1; j < from.Count && from[j] - from[i] <= 1.01 * l; j++)
                    if (from[j] - from[i] >= 0.99 * l)
                        best = Math.Max(best, l * (to[j] - to[i]) / (from[j] - from[i]));
            return best > 0 ? best : l * to[^1] / from[^1];
        }

        BucklingAxis? Axis(BucklingAxis? a) => a?.Length is { } l && Longest(l) is var n && Math.Abs(n - l) > 1e-9 ? a with { Length = n } : a;
        FlangeBracing? Flange(FlangeBracing? f)
        {
            if (f?.UnbracedLength is { } l && Longest(l) is var n && Math.Abs(n - l) > 1e-9)
                f = f with { UnbracedLength = n };
            return f?.BracePositions is { Count: > 0 } cuts && cuts.Any(x => Math.Abs(At(x) - x) > 1e-9) ? f with { BracePositions = cuts.Select(At).ToList() } : f;
        }

        return d with
        {
            BucklingY = Axis(d.BucklingY),
            BucklingZ = Axis(d.BucklingZ),
            LateralBuckling = d.LateralBuckling is { } lb ? lb with { Top = Flange(lb.Top), Bottom = Flange(lb.Bottom) } : null,
        };
    }

    /// <summary>Posições da carga na barra que mudou de comprimento, multiplicadas pela razão dos comprimentos.</summary>
    private static object Stretched(object load, Func<Member, double> ratio) => load switch
    {
        MemberDistributedLoad l when ratio(l.Member) is var k && k != 1 => l with { StartPosition = l.StartPosition * k, EndPosition = l.EndPosition * k },
        MemberDistributedMoment l when ratio(l.Member) is var k && k != 1 => l with { StartPosition = l.StartPosition * k, EndPosition = l.EndPosition * k },
        MemberPointLoad l when ratio(l.Member) is var k && k != 1 => l with { Position = l.Position * k },
        MemberPointMoment l when ratio(l.Member) is var k && k != 1 => l with { Position = l.Position * k },
        _ => load,
    };

    private static Member Stretched(Member m, double ratio) =>
        ratio == 1 || m.WebOpenings.Count == 0 ? m : m.WithWebOpenings(m.WebOpenings.Select(o => o with { Position = o.Position * ratio }).ToList());

    /// <summary>
    /// Lajes e panos acompanham os nós que andaram: o vértice que estava sobre um nó movido vai junto (o pano de parede
    /// estica quando o pórtico da ponta se afasta; a laje inteira anda se todos os cantos andaram). Sem isso, alongar um
    /// módulo ou subir o pé-direito deixava a carga de área e o vento no contorno antigo, sem aviso (revisão do galpão,
    /// 25/12). Laje ou pano que ficaria fora do plano (um nó só movido num canto) fica como estava.
    /// </summary>
    internal static ModelDocument SurfacesFollowNodes(ModelDocument before, ModelDocument after, SelectionSet? alreadyMoved = null)
    {
        after = LoadsFollowMembers(before, after);
        static (long, long, long) Key(double x, double y, double z) => ((long)Math.Round(x * 1000), (long)Math.Round(y * 1000), (long)Math.Round(z * 1000));
        var still = new HashSet<(long, long, long)>();
        var moved = new Dictionary<(long, long, long), Vec3>();
        foreach (var (id, n) in before.Nodes)
        {
            var key = Key(n.X, n.Y, n.Z);
            if (after.Nodes.TryGetValue(id, out var m) && (m.X != n.X || m.Y != n.Y || m.Z != n.Z))
                moved[key] = new Vec3(m.X - n.X, m.Y - n.Y, m.Z - n.Z);
            else
                still.Add(key);
        }

        foreach (var key in still)
            moved.Remove(key); // um nó parado no mesmo ponto: o vértice fica
        if (moved.Count == 0)
            return after;

        // Vértice no meio de uma barra (pano de fechamento que começa à meia altura do pilar): anda com aquele ponto dela.
        var bars = before.Members.Values.Where(m => after.Nodes.ContainsKey(m.Start.Id) && after.Nodes.ContainsKey(m.End.Id))
            .Select(m => (A: At(before.Nodes[m.Start.Id]), B: At(before.Nodes[m.End.Id]), A1: At(after.Nodes[m.Start.Id]), B1: At(after.Nodes[m.End.Id]))).ToList();
        static Vec3 At(Node n) => new(n.X, n.Y, n.Z);
        Vec3? DeltaOf(Vector3 v) // nulo: o vértice não está em nó nem em barra
        {
            var key = Key(v.X, v.Y, v.Z);
            if (moved.TryGetValue(key, out var dv))
                return dv;
            if (still.Contains(key))
                return Vec3.Zero;
            var p = new Vec3(v.X, v.Y, v.Z);
            foreach (var m in bars)
            {
                var axis = m.B - m.A;
                var t = axis.Length > 0 ? Vec3.Dot(p - m.A, axis) / Vec3.Dot(axis, axis) : -1;
                if (t is >= 0 and <= 1 && (m.A + axis * t - p).Length < 1e-3)
                    return (m.A1 - m.A) * (1 - t) + (m.B1 - m.B) * t;
            }

            return null;
        }

        // Quanto anda cada vértice; nulo quando o contorno fica parado. O vértice solto (ponta da sacada em balanço, beiral)
        // anda com o vértice preso mais próximo; em parede, sem subir: o pé dela que não chega a um nó fica no chão.
        IReadOnlyList<Vec3>? Deltas(IReadOnlyList<Vector3> outline)
        {
            var own = outline.Select(DeltaOf).ToList();
            if (!own.Any(x => x is { Length: > 0 }))
                return null;
            var wall = Math.Abs(PlaneGeometry.Normal(outline).Z) < 0.5;
            var held = outline.Zip(own).Where(p => p.Second is not null).Select(p => (At: p.First, By: p.Second!.Value)).ToList();
            return outline.Zip(own, (v, x) =>
            {
                if (x is { } known)
                    return known;
                if (held.Count < 2)
                    return Vec3.Zero;
                var by = held.MinBy(h => new Vec3(h.At.X - v.X, h.At.Y - v.Y, h.At.Z - v.Z).Length).By;
                return wall ? new Vec3(by.X, by.Y, 0) : by;
            }).ToList();
        }

        static List<Vector3> Shifted(IReadOnlyList<Vector3> outline, IReadOnlyList<Vec3> by) =>
            outline.Zip(by, (v, dv) => new Vector3(Exact(v.X + dv.X), Exact(v.Y + dv.Y), Exact(v.Z + dv.Z))).ToList();

        var panels = after.LoadPanels;
        foreach (var (id, p) in after.LoadPanels)
        {
            if (alreadyMoved?.Panels.Contains(id) == true || Deltas(p.Outline) is not { } by)
                continue;
            var next = p with { Outline = Shifted(p.Outline, by) };
            if (next.Validate() is not { Count: > 0 })
                panels = panels.SetItem(id, next);
        }

        var plates = after.Plates;
        var shifts = new Dictionary<int, Vec3>();
        foreach (var (id, p) in after.Plates)
        {
            if (alreadyMoved?.Plates.Contains(id) == true)
                continue;
            if (Deltas(p.Outline) is not { } by)
                continue;
            var whole = by.All(x => (x - by[0]).Length < 1e-9);
            var next = whole
                ? Transformed(p, v => v + by[0], v => v, mirror: false)
                : p with { Outline = Shifted(p.Outline, by) };
            if (next.Validate() is not { Count: > 0 })
            {
                plates = plates.SetItem(id, next);
                if (whole)
                    shifts[id] = by[0];
            }
        }

        // A escada acompanha a viga ou o nó onde cada ponta apoia: subir o pé-direito deixava o lance chegando na cota antiga, sem aviso
        // (passeio de revisão da casa, 02/01). Em planta ela só anda inteira. O número de espelhos fica; o inspetor avisa se o degrau sair da NBR 9050.
        var stairs = after.Stairs;
        foreach (var st in after.Stairs)
        {
            var (a, b) = (DeltaOf(st.Start) ?? Vec3.Zero, DeltaOf(st.End) ?? Vec3.Zero);
            if (alreadyMoved?.Stairs.Contains(st.Id) == true || a.Length == 0 && b.Length == 0)
                continue;
            if ((a - b).Length > 1e-9) // só uma ponta andou em planta (pilar movido ao longo da viga): a escada não entorta, só sobe ou desce
                (a, b) = (new Vec3(0, 0, a.Z), new Vec3(0, 0, b.Z));
            var next = st with { Start = new Vector3(Exact(st.Start.X + a.X), Exact(st.Start.Y + a.Y), Exact(st.Start.Z + a.Z)),
                End = new Vector3(Exact(st.End.X + b.X), Exact(st.End.Y + b.Y), Exact(st.End.Z + b.Z)) };
            if (next.Validate() is not { Count: > 0 })
                stairs = stairs.Replace(st, next);
        }

        return panels == after.LoadPanels && plates == after.Plates && stairs == after.Stairs ? after
            : ShiftLines(after with { LoadPanels = panels, Plates = plates, Stairs = stairs }, shifts.ContainsKey, id => shifts[id]);
    }

    /// <summary>As cargas em linha das lajes que andaram inteiras vão junto, e o nível do empuxo também.</summary>
    private static ModelDocument ShiftLines(ModelDocument d, Func<int, bool> moved, Func<int, Vec3> by)
    {
        bool Moves(object l) => l is PlateLineLoad p && moved(p.Plate) || l is PlatePressure { Surface: not null } e && moved(e.Plate);
        return !d.LoadCases.Any(c => c.Loads.Any(Moves)) ? d : d with
        {
            LoadCases = d.LoadCases.Select(c => c with
            {
                Loads = c.Loads.Select(l => !Moves(l) ? l : l switch
                {
                    PlateLineLoad p => p with { Start = Point(p.Start, v => v + by(p.Plate)), End = Point(p.End, v => v + by(p.Plate)) },
                    PlatePressure e => e with { Surface = e.Surface + by(e.Plate).Z },
                    _ => l,
                }).ToImmutableList(),
            }).ToImmutableList(),
        };
    }

    /// <summary>Move as lajes e os panos selecionados pela translação e o ponto das cargas pontuais das cascas que andaram.</summary>
    private static ModelDocument MoveSurfaces(ModelDocument d, SelectionSet selection, Vec3 delta)
    {
        Vec3 T(Vec3 p) => p + delta;
        var plates = d.Plates;
        foreach (var id in selection.Plates.Where(d.Plates.ContainsKey))
        {
            plates = plates.SetItem(id, Transformed(d.Plates[id], T, v => v, mirror: false));
        }

        var panels = d.LoadPanels;
        foreach (var id in selection.Panels.Where(d.LoadPanels.ContainsKey))
            panels = panels.SetItem(id, d.LoadPanels[id] with { Outline = d.LoadPanels[id].Outline.Select(v => Point(v, T)).ToList() });

        var shells = selection.Shells.Where(d.Shells.ContainsKey).ToHashSet();
        object Shift(object l) => l is ShellPointLoad s && shells.Contains(s.Shell.Id) ? s with { Point = Point(s.Point, T) } : l;
        d = ShiftLines(d, selection.Plates.Contains, _ => delta);
        return d with
        {
            Plates = plates,
            LoadPanels = panels,
            LoadCases = shells.Count == 0 ? d.LoadCases : d.LoadCases.Select(c => c with { Loads = c.Loads.Select(Shift).ToImmutableList() }).ToImmutableList(),
        };
    }

    /// <summary>
    /// Copia as lajes, os panos e as cascas selecionados (cópia <paramref name="k"/>) e as cargas deles do mesmo caso.
    /// Os nós das cascas já foram copiados (<paramref name="nodes"/>); as barras que recebem um pano vão para as cópias.
    /// </summary>
    private static ModelDocument CopySurfaces(ModelDocument original, ModelDocument d, SelectionSet selection, int k,
        Func<Vec3, int, Vec3> transform, IReadOnlyDictionary<int, Node> nodes, IReadOnlyDictionary<int, Member> members)
    {
        Vec3 T(Vec3 p) => transform(p, k);
        Vec3 L(Vec3 v) => transform(v, k) - transform(Vec3.Zero, k);
        var mirror = IsMirror(L);
        IReadOnlyList<Vector3> Outline(IReadOnlyList<Vector3> o) => Ordered(o.Select(v => Point(v, T)).ToList(), mirror);

        var plateMap = new Dictionary<int, int>();
        foreach (var id in selection.Plates.Where(original.Plates.ContainsKey))
        {
            var nid = d.Plates.IsEmpty ? 1 : d.Plates.Keys.Max() + 1;
            d = d with { Plates = d.Plates.Add(nid, Transformed(original.Plates[id], T, L, mirror) with { Id = nid }) };
            plateMap[id] = nid;
        }

        var panelMap = new Dictionary<int, int>();
        foreach (var id in selection.Panels.Where(original.LoadPanels.ContainsKey))
        {
            var p = original.LoadPanels[id];
            var nid = d.LoadPanels.IsEmpty ? 1 : d.LoadPanels.Keys.Max() + 1;
            var receivers = p.Members?.Where(members.ContainsKey).Select(m => members[m].Id).ToList();
            d = d with
            {
                LoadPanels = d.LoadPanels.Add(nid, p with
                {
                    Id = nid,
                    Outline = Outline(p.Outline),
                    SpanDirection = p.SpanDirection is { } s ? Direction(s, L) : null,
                    Members = receivers is { Count: > 0 } ? receivers : null,
                }),
            };
            panelMap[id] = nid;
        }

        var shellMap = new Dictionary<int, ShellElement>();
        foreach (var id in selection.Shells.Where(original.Shells.ContainsKey))
        {
            var s = original.Shells[id];
            var nid = d.Shells.IsEmpty ? 1 : d.Shells.Keys.Max() + 1;
            var copy = s.With(Ordered(s.Nodes.Select(n => nodes[n.Id]).ToList(), mirror), nid);
            if (s.MaterialDirection is { } md)
                copy = copy.With(copy.Nodes, nid, Direction(md, L));
            d = d with { Shells = d.Shells.Add(nid, copy) };
            shellMap[id] = copy;
        }

        if (plateMap.Count == 0 && panelMap.Count == 0 && shellMap.Count == 0)
            return d;

        // A cópia leva a camada e a armadura da laje, como a barra copiada.
        var layers = d.LayerAssignments.ToBuilder();
        void Layer(LayerTarget target, int from, int to)
        {
            if (original.LayerAssignments.TryGetValue((target, from), out var name))
                layers[(target, to)] = name;
        }

        foreach (var (from, to) in plateMap)
            Layer(LayerTarget.Plate, from, to);
        foreach (var (from, to) in panelMap)
            Layer(LayerTarget.LoadPanel, from, to);
        foreach (var (from, to) in shellMap)
            Layer(LayerTarget.Shell, from, to.Id);
        d = d with
        {
            LayerAssignments = layers.ToImmutable(),
            SlabReinforcements = d.SlabReinforcements.AddRange(original.SlabReinforcements
                .Where(r => plateMap.ContainsKey(r.Plate)).Select(r => r with { Plate = plateMap[r.Plate] })),
        };

        object? Copy(object load) => load switch
        {
            PlatePressure l when plateMap.TryGetValue(l.Plate, out var p) => l with { Plate = p, Surface = l.Surface is { } s ? T(new Vec3(0, 0, s)).Z : null },
            PlateLineLoad l when plateMap.TryGetValue(l.Plate, out var p) => l with { Plate = p, Start = Point(l.Start, T), End = Point(l.End, T) },
            PanelLoad l when panelMap.TryGetValue(l.Panel, out var p) => l with { Panel = p },
            ShellPressure l when shellMap.TryGetValue(l.Shell.Id, out var s) =>
                l with { Shell = s, NodeValues = l.NodeValues is { } v ? Ordered(v, mirror) : null },
            ShellPointLoad l when shellMap.TryGetValue(l.Shell.Id, out var s) =>
                l with { Shell = s, Point = Point(l.Point, T), Force = Direction(l.Force, L) },
            // No espelho o lado i vira o lado n − 1 − i, percorrido ao contrário: as forças do começo e do fim trocam.
            ShellEdgeLoad l when shellMap.TryGetValue(l.Shell.Id, out var s) => mirror
                ? new ShellEdgeLoad(s, (s.Nodes.Count - 1 - l.Edge + s.Nodes.Count) % s.Nodes.Count, Direction(l.ForceAtEnd ?? l.Force, L))
                    { ForceAtEnd = l.ForceAtEnd is null ? null : Direction(l.Force, L) }
                : l with { Shell = s, Force = Direction(l.Force, L), ForceAtEnd = l.ForceAtEnd is { } e ? Direction(e, L) : null },
            ShellTemperature l when shellMap.TryGetValue(l.Shell.Id, out var s) => l with { Shell = s },
            _ => null,
        };

        return d with
        {
            LoadCases = d.LoadCases.Select(c =>
            {
                var source = original.LoadCases.FirstOrDefault(o => o.Key == c.Key);
                var extra = source?.Loads.Select(Copy).OfType<object>().ToList() ?? [];
                return extra.Count == 0 ? c : c with { Loads = c.Loads.AddRange(extra) };
            }).ToImmutableList(),
        };
    }
}
