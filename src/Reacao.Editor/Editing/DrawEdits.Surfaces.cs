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
        s.Plates.Any(d.Plates.ContainsKey) || s.Panels.Any(d.LoadPanels.ContainsKey);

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
        static double Length(ModelDocument d, Member m)
        {
            var (a, b) = (d.Nodes[m.Start.Id], d.Nodes[m.End.Id]);
            return new Vec3(b.X - a.X, b.Y - a.Y, b.Z - a.Z).Length;
        }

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
        return after with
        {
            LoadCases = after.LoadCases.Select(c => c with { Loads = c.Loads.Select(l => Stretched(l, K)).ToImmutableList() }).ToImmutableList(),
            Members = after.Members.SetItems(after.Members.Values.Where(m => m.WebOpenings.Count > 0 && K(m) != 1)
                .Select(m => KeyValuePair.Create(m.Id, Stretched(m, K(m))))),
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
        Vec3? DeltaOf(Vector3 v) => moved.TryGetValue(Key(v.X, v.Y, v.Z), out var dv) ? dv : null;
        Vector3 Shifted(Vector3 v) => DeltaOf(v) is { } dv ? new Vector3(Exact(v.X + dv.X), Exact(v.Y + dv.Y), Exact(v.Z + dv.Z)) : v;

        var panels = after.LoadPanels;
        foreach (var (id, p) in after.LoadPanels)
        {
            if (alreadyMoved?.Panels.Contains(id) == true || !p.Outline.Any(v => DeltaOf(v) is not null))
                continue;
            var next = p with { Outline = p.Outline.Select(Shifted).ToList() };
            if (next.Validate() is not { Count: > 0 })
                panels = panels.SetItem(id, next);
        }

        var plates = after.Plates;
        foreach (var (id, p) in after.Plates)
        {
            if (alreadyMoved?.Plates.Contains(id) == true)
                continue;
            var deltas = p.Outline.Select(DeltaOf).ToList();
            if (deltas.All(x => x is null))
                continue;
            var next = deltas.All(x => x is { } dv && deltas[0] is { } d0 && (dv - d0).Length < 1e-9)
                ? Transformed(p, v => v + deltas[0]!.Value, v => v, mirror: false)
                : p with { Outline = p.Outline.Select(Shifted).ToList() };
            if (next.Validate() is not { Count: > 0 })
                plates = plates.SetItem(id, next);
        }

        return panels == after.LoadPanels && plates == after.Plates ? after : after with { LoadPanels = panels, Plates = plates };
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
            PlatePressure l when plateMap.TryGetValue(l.Plate, out var p) => l with { Plate = p },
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
