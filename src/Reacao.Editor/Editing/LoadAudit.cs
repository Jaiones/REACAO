using Reacao.Core.Model;
using Reacao.Editor.Document;

namespace Reacao.Editor.Editing;

public enum LoadAuditKind
{
    /// <summary>Por área, em laje ou pano.</summary>
    Area,

    /// <summary>Em linha: viga, ou parede sobre a laje.</summary>
    Line,

    Stair,

    /// <summary>Laje ou pano sem carga nenhuma da natureza escolhida.</summary>
    Missing,

    /// <summary>Nodal, concentrada, momento, temperatura, horizontal: só contada, para nada ficar de fora da conferência.</summary>
    Other,

    /// <summary>
    /// Pressão do vento no pano, normal a ele (positiva no sentido do eixo local z do pano): a média e, com faixas das
    /// zonas, a menor e a maior. <see cref="LoadAuditRow.Total"/> é a força normal (pressão × área).
    /// </summary>
    Pressure,
}

/// <summary>Uma das cargas somadas numa linha da conferência: de onde veio, o menor e o maior valor (positivos para baixo) e o caso.</summary>
public sealed record LoadAuditPart(LoadSource? Source, double Min, double Max, string Case);

/// <summary>
/// Linha da conferência: elementos com o mesmo conjunto de cargas. <paramref name="Amount"/> é a área (m²) ou o comprimento (m),
/// e <paramref name="Total"/> a resultante vertical (kN, para baixo).
/// </summary>
public sealed record LoadAuditRow(LoadAuditKind Kind, IReadOnlyList<LoadAuditPart> Parts, int Count, double Amount, double Total,
    SelectionSet Elements, IReadOnlyList<object> Loads, uint Color)
{
    /// <summary>Alguma carga foi digitada, sem item da biblioteca.</summary>
    public bool Untagged => Kind is LoadAuditKind.Area or LoadAuditKind.Line && Parts.Any(p => p.Source is null);

    /// <summary>Alguma carga tem valor diferente do que o item da biblioteca dá.</summary>
    public bool Changed { get; init; }
}

/// <summary>
/// Conferência das cargas lançadas (ADR 0297): cada laje, pano e viga cai numa linha só, pelo conjunto de cargas que recebe, com
/// uma cor por linha para pintar o modelo. O peso próprio, a temperatura e as imperfeições ficam de fora; o vento (pressão
/// normal em cada pano) e o sismo (forças nos nós) se conferem um caso por vez.
/// </summary>
public static class LoadAudit
{
    public const uint MissingColor = 0xFFE03131;

    // Sem vermelho, que é o da laje sem carga.
    private static readonly uint[] Palette =
    [
        0xFF1C7ED6, 0xFF37B24D, 0xFFF59F00, 0xFF9C36B5, 0xFF0CA678, 0xFFE8590C, 0xFF4263EB, 0xFF74B816,
        0xFFD6336C, 0xFF1098AD, 0xFF846358, 0xFF6741D9, 0xFFC2A500, 0xFF2B8A3E, 0xFFE599F7, 0xFF748FFC,
    ];

    /// <summary>Caso de vento, gerado ou digitado: os panos dele entram pela pressão normal (<see cref="LoadAuditKind.Pressure"/>).</summary>
    public static bool IsWind(LoadCaseEntry c) => c.Nature == LoadNature.Wind || c.WindOrigin is not null;

    /// <summary>Casos que se conferem um por vez: vento e sismo.</summary>
    public static IReadOnlyList<LoadCaseEntry> SingleCases(ModelDocument d) =>
        d.LoadCases.Where(c => (IsWind(c) || c.Nature == LoadNature.Seismic) && c.Loads.Count > 0).ToList();

    /// <summary>Casos que entram na conferência de uma natureza (permanente ou variável).</summary>
    public static IReadOnlyList<LoadCaseEntry> CasesOf(ModelDocument d, LoadNature nature) =>
        d.LoadCases.Where(c => c.Nature == nature && c.Imperfection is null && c.WindOrigin is null).ToList();

    private sealed record Placed(object Load, double Start, double End, double Amount, string Case, LoadSource? Source, double? Resultant = null)
    {
        public double Total => Resultant ?? (Start + End) / 2 * Amount;
    }

    /// <summary>Linhas da conferência dos casos dados; <paramref name="missing"/> acrescenta as lajes e os panos sem carga neles.</summary>
    public static IReadOnlyList<LoadAuditRow> Of(ModelDocument d, IReadOnlyCollection<int> caseKeys, bool missing)
    {
        var area = new SortedDictionary<(bool Panel, int Id), List<Placed>>();
        var members = new SortedDictionary<int, List<Placed>>();
        var lines = new List<(int Plate, Placed Load)>();
        var stairs = new List<(StairRun Stair, string Case, double Value, object Load)>();
        var others = new List<(object Load, string Case)>();
        var pressure = new SortedDictionary<int, List<Placed>>();
        foreach (var c in d.LoadCases.Where(c => caseKeys.Contains(c.Key)))
        {
            foreach (var load in c.Loads)
            {
                switch (load)
                {
                    case PanelLoad { Value: not 0 } l when IsWind(c) && d.LoadPanels.TryGetValue(l.Panel, out var p):
                        var (low, high) = l.Bands is { Steps.Count: > 0 } b && b.Reference != 0
                            ? (b.Steps.Min(x => x.Value) * l.Value / b.Reference, b.Steps.Max(x => x.Value) * l.Value / b.Reference) : (l.Value, l.Value);
                        var size = PlaneGeometry.Area(p.Outline);
                        Put(pressure, l.Panel, new Placed(l, Math.Min(low, high), Math.Max(low, high), size, c.Name, null, l.Value * size));
                        break;
                    case PlatePressure { Gradient: null } l when d.Plates.TryGetValue(l.Plate, out var p) && Down(l, p) is var q and not 0:
                        Put(area, (false, l.Plate), new Placed(l, q, q, AreaOf(p), c.Name, l.Source));
                        break;
                    case PanelLoad l when d.LoadPanels.TryGetValue(l.Panel, out var p) && Down(l, p) is var q and not 0:
                        Put(area, (true, l.Panel), new Placed(l, q, q, PlaneGeometry.Area(p.Outline), c.Name, l.Source));
                        break;
                    case MemberUniformLoad { Direction: LoadDirection.GlobalZ, Value: not 0 } l:
                        Put(members, l.Member.Id, new Placed(l, -l.Value, -l.Value, l.Projected ? LoadLibraryEdits.Run(l.Member) : l.Member.Length, c.Name, l.Source));
                        break;
                    case MemberDistributedLoad { Direction: LoadDirection.GlobalZ } l:
                        var part = (l.EndPosition ?? l.Member.Length) - l.StartPosition;
                        Put(members, l.Member.Id, new Placed(l, -l.StartValue, -l.EndValue,
                            l.Projected ? part * LoadLibraryEdits.Run(l.Member) / l.Member.Length : part, c.Name, l.Source));
                        break;
                    case PlateLineLoad l when d.Plates.ContainsKey(l.Plate):
                        lines.Add((l.Plate, new Placed(l, -l.Value, -l.Value, l.Length, c.Name, l.Source)));
                        break;
                    case StairLoad { Live: not 0 } l when d.Stairs.FirstOrDefault(s => s.Id == l.Stair) is { } s:
                        stairs.Add((s, c.Name, l.Live * s.Live, l));
                        break;
                    case StairLoad:
                        break; // o peso da escada sai da geometria dela, como o peso próprio
                    default:
                        others.Add((load, c.Name));
                        break;
                }
            }
        }

        var rows = new List<LoadAuditRow>();
        rows.AddRange(Group(area.Select(e => (Id: e.Key, Loads: e.Value)), LoadAuditKind.Area, byValue: true,
            ids => SelectionSet.Of(plates: ids.Where(i => !i.Panel).Select(i => i.Id), panels: ids.Where(i => i.Panel).Select(i => i.Id))));
        rows.AddRange(Group(members.Select(e => (Id: e.Key, Loads: e.Value)), LoadAuditKind.Line, byValue: false, ids => SelectionSet.Of(members: ids)));
        rows.AddRange(Group(lines.Select(e => (Id: e.Plate, Loads: new List<Placed> { e.Load })), LoadAuditKind.Line, byValue: false, _ => SelectionSet.Empty));
        // Sucção primeiro, a maior no alto: é o que mais se confere no vento.
        rows.AddRange(Group(pressure.Select(e => (Id: e.Key, Loads: e.Value)), LoadAuditKind.Pressure, byValue: true, ids => SelectionSet.Of(panels: ids))
            .OrderBy(r => r.Parts[0].Min));
        rows = rows.Select((r, i) => r with { Color = Palette[i % Palette.Length] }).ToList();
        rows.AddRange(stairs.GroupBy(s => (s.Case, Value: Math.Round(s.Value, 3))).Select(g => new LoadAuditRow(LoadAuditKind.Stair,
            [new LoadAuditPart(null, g.Key.Value, g.Key.Value, g.Key.Case)], g.Count(), 0, 0, SelectionSet.Of(stairs: g.Select(s => s.Stair.Id)), g.Select(s => s.Load).ToList(), 0)));
        if (missing)
        {
            // Há quem desenhe dois panos iguais, um por caso: o que tem gêmeo carregado não está esquecido.
            var loaded = area.Keys.Select(k => Contour(k.Panel ? d.LoadPanels[k.Id].Outline : d.Plates[k.Id].Outline)).ToHashSet();
            var plates = d.Plates.Values.Where(p => p.Kind == PlateKind.Slab && !loaded.Contains(Contour(p.Outline))).ToList();
            var panels = d.LoadPanels.Values.Where(p => !LoadLibraryEdits.Upright(p.Outline) && !loaded.Contains(Contour(p.Outline)) && !OnBeams(d, p, members.Keys)).ToList();
            if (plates.Count + panels.Count > 0)
                rows.Insert(0, new LoadAuditRow(LoadAuditKind.Missing, [], plates.Count + panels.Count, plates.Sum(AreaOf) + panels.Sum(p => PlaneGeometry.Area(p.Outline)), 0,
                    SelectionSet.Of(plates: plates.Select(p => p.Id), panels: panels.Select(p => p.Id)), [], MissingColor));
        }

        rows.AddRange(others.GroupBy(o => o.Case).Select(g => new LoadAuditRow(LoadAuditKind.Other, [new LoadAuditPart(null, 0, 0, g.Key)], g.Count(), 0, 0,
            SelectionSet.Of(nodes: g.Select(o => ModelEdits.NodeOf(o.Load)).OfType<int>(), members: g.Select(o => ModelEdits.MemberOf(o.Load)).OfType<int>(),
                plates: g.Select(o => (o.Load as PlatePressure)?.Plate).OfType<int>(), panels: g.Select(o => (o.Load as PanelLoad)?.Panel).OfType<int>()),
            g.Select(o => o.Load).ToList(), 0)));
        return rows;
    }

    // Telhado de galpão: o pano só leva o vento, e a telha foi direto para as terças ou vigas do meio dele. As vigas da borda
    // não contam, porque podem levar só platibanda.
    private static bool OnBeams(ModelDocument d, LoadPanel panel, IEnumerable<int> loadedMembers)
    {
        var cases = d.LoadCases.Where(c => c.Loads.OfType<PanelLoad>().Any(l => l.Panel == panel.Id)).ToList();
        if (cases.Count == 0 || cases.Any(c => c.Nature != LoadNature.Wind))
            return false;
        var (o, n) = (panel.Outline, PlaneGeometry.Normal(panel.Outline));
        return loadedMembers.Select(id => d.Members[id]).Any(m => OnPlane(m.Start) && OnPlane(m.End)
            && Inside((m.Start.X + m.End.X) / 2, o.Min(p => p.X), o.Max(p => p.X)) && Inside((m.Start.Y + m.End.Y) / 2, o.Min(p => p.Y), o.Max(p => p.Y)));

        bool OnPlane(Node a) => Math.Abs((a.X - o[0].X) * n.X + (a.Y - o[0].Y) * n.Y + (a.Z - o[0].Z) * n.Z) < 0.01;
        static bool Inside(double v, double min, double max) => v > min + 0.05 && v < max - 0.05;
    }

    // Os vértices ao milímetro, em qualquer ordem.
    private static string Contour(IEnumerable<Vector3> outline) =>
        string.Join("|", outline.Select(p => FormattableString.Invariant($"{Math.Round(p.X * 1000) + 0.0:0};{Math.Round(p.Y * 1000) + 0.0:0};{Math.Round(p.Z * 1000) + 0.0:0}")).Order(StringComparer.Ordinal));

    // Por área, a linha é item + valor + caso. Em linha, a carga com item junta as alturas (a faixa aparece no valor), e a digitada, cada valor.
    private static IEnumerable<LoadAuditRow> Group<T>(IEnumerable<(T Id, List<Placed> Loads)> elements, LoadAuditKind kind, bool byValue, Func<IReadOnlyList<T>, SelectionSet> select) =>
        elements.GroupBy(e => string.Join("|", e.Loads.Select(l => Key(l, byValue)).Order(StringComparer.Ordinal)))
            .Select(g =>
            {
                var loads = g.SelectMany(e => e.Loads).ToList();
                var parts = loads.GroupBy(l => Key(l, byValue)).Select(p => new LoadAuditPart(p.First().Source,
                    p.Min(l => Math.Min(l.Start, l.End)), p.Max(l => Math.Max(l.Start, l.End)), p.First().Case)).OrderByDescending(p => p.Max).ToList();
                // A mesma laje com duas cargas conta a área uma vez.
                var amount = g.Sum(e => e.Loads.Max(l => l.Amount));
                return new LoadAuditRow(kind, parts, g.Count(), amount, loads.Sum(l => l.Total), select(g.Select(e => e.Id).Distinct().ToList()), loads.Select(l => l.Load).ToList(), 0)
                {
                    Changed = loads.Any(l => l.Source is { } s && !(s.Matches(l.Start) && s.Matches(l.End) && l.Total > 0)),
                };
            })
            .OrderByDescending(r => r.Total);

    private static string Key(Placed l, bool byValue)
    {
        var value = byValue || l.Source is null ? $"{Math.Round(l.Start, 2)}/{Math.Round(l.End, 2)}" : "";
        return $"{l.Case}\u001f{l.Source?.Item}\u001f{value}";
    }

    private static void Put<TKey>(SortedDictionary<TKey, List<Placed>> to, TKey key, Placed load) where TKey : notnull
    {
        if (!to.TryGetValue(key, out var list))
            to[key] = list = [];
        list.Add(load);
    }

    private static double Down(PlatePressure l, Plate p) => l.Direction switch
    {
        ShellLoadDirection.GlobalZ => -l.Value,
        ShellLoadDirection.LocalZ => -l.Value * PlaneGeometry.Normal(p.Outline).Z,
        _ => 0,
    };

    private static double Down(PanelLoad l, LoadPanel p) => l.Direction switch
    {
        LoadDirection.GlobalZ => -l.Value,
        LoadDirection.LocalZ => -l.Value * PlaneGeometry.Normal(p.Outline).Z,
        _ => 0,
    };

    private static double AreaOf(Plate p) => PlaneGeometry.Area(p.Outline) - (p.Openings ?? []).Sum(o => PlaneGeometry.Area(o));
}
