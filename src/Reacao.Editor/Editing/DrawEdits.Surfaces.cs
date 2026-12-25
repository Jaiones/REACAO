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
        return new Vector3(Round(r.X), Round(r.Y), Round(r.Z));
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
