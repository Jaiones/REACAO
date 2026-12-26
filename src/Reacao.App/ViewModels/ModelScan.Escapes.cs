using Reacao.App.Localization;
using Reacao.Core.Diagnostics;
using Reacao.Core.Model;
using Reacao.Editor.Document;
using Reacao.Editor.Results;

namespace Reacao.App.ViewModels;

public static partial class ModelScan
{
    /// <summary>Distância abaixo da qual dois nós distintos parecem o mesmo ponto lançado duas vezes (10 mm).</summary>
    public const double NearNodes = 0.010;

    /// <summary>
    /// Conferência rápida antes de calcular (pedido de 25/12): o que costuma escapar e o núcleo não acusa, porque não
    /// impede o cálculo. O núcleo já acusa nós na mesma posição, nós soltos, modelo sem apoio e parte que não chega a apoio;
    /// aqui entram nós a menos de 10 mm, ponta de barra que não encosta em nada, pé de pilar sem apoio no nível da base,
    /// laje e pano sem carga e caso vazio. Cada linha leva aos elementos (clique na mensagem). Varre só o documento: é
    /// instantânea mesmo no galpão de 1.455 barras.
    /// </summary>
    public static IReadOnlyList<ResultMessage> Escapes(ModelDocument d, Localizer l)
    {
        var result = new List<ResultMessage>();
        static Vector3 P(Node n) => new(n.X, n.Y, n.Z);

        // Nós ligados entre si por vínculo não contam como "quase coincidentes" nem como ponta solta.
        var tied = new HashSet<int>();
        foreach (var list in d.RigidBodies.Select(r => r.Nodes).Concat(d.EqualConstraints.Select(e => e.Nodes)).Concat(d.Diaphragms.Select(x => x.Nodes)))
            tied.UnionWith(list.Select(n => n.Id));

        // 1) Nós quase coincidentes: grade de 10 mm, cada nó olha as 27 células em volta.
        Key Cell(Node n) => new((long)Math.Floor(n.X / NearNodes), (long)Math.Floor(n.Y / NearNodes), (long)Math.Floor(n.Z / NearNodes));
        var grid = d.Nodes.Values.GroupBy(Cell).ToDictionary(g => g.Key, g => g.ToList());
        var pairs = new List<(int A, int B, double Gap)>();
        foreach (var n in d.Nodes.Values)
        {
            var c = Cell(n);
            for (var i = -1; i <= 1; i++)
            for (var j = -1; j <= 1; j++)
            for (var k = -1; k <= 1; k++)
            {
                foreach (var o in grid.GetValueOrDefault(new Key(c.X + i, c.Y + j, c.Z + k)) ?? [])
                {
                    if (o.Id <= n.Id || (tied.Contains(n.Id) && tied.Contains(o.Id)))
                        continue;
                    var gap = Math.Sqrt(Math.Pow(n.X - o.X, 2) + Math.Pow(n.Y - o.Y, 2) + Math.Pow(n.Z - o.Z, 2));
                    if (gap > Reacao.Core.Validation.ModelValidator.GeometricTolerance && gap < NearNodes)
                        pairs.Add((n.Id, o.Id, gap));
                }
            }
        }

        if (pairs.Count > 0)
            result.Add(new ResultMessage(MessageSeverity.Warning, "scan.nearNodes",
                l.Format("scan.nearNodes", pairs.Count, string.Join(", ", pairs.Take(6).Select(p => $"{p.A}–{p.B} ({(p.Gap * 1000).ToString("0.#", l.Culture)} mm)"))),
                pairs.SelectMany(p => new[] { EntityRef.Node(p.A), EntityRef.Node(p.B) }).Distinct().ToList()));

        // 2) Ponta solta: nó de uma barra só, sem apoio, casca, sólido, vínculo nem laje passando por ele.
        var ends = new Dictionary<int, int>();
        foreach (var m in d.Members.Values)
        {
            ends[m.Start.Id] = ends.GetValueOrDefault(m.Start.Id) + 1;
            ends[m.End.Id] = ends.GetValueOrDefault(m.End.Id) + 1;
        }

        var held = new HashSet<int>(tied);
        held.UnionWith(d.Supports.Keys);
        held.UnionWith(d.Shells.Values.SelectMany(s => s.Nodes.Select(n => n.Id)));
        held.UnionWith(d.Solids.Values.SelectMany(s => s.Nodes.Select(n => n.Id)));
        var plates = d.Plates.Values.Select(PlatePlane).ToList();
        bool Loose(Node n) => ends.GetValueOrDefault(n.Id) == 1 && !held.Contains(n.Id) && !plates.Any(p => p.Holds(P(d.Nodes.GetValueOrDefault(n.Id) ?? n)));
        var loose = d.Members.Values.Where(m => Loose(m.Start) || Loose(m.End)).Select(m => m.Id).ToList();
        if (loose.Count > 0)
            result.Add(new ResultMessage(MessageSeverity.Note, "scan.looseEnds",
                l.Format("scan.looseEnds", loose.Count, string.Join(", ", loose.Take(8))), loose.Select(EntityRef.Member).ToList()));

        // 3) Pé sem apoio: no nível mais baixo das barras, se algum nó tem apoio, os outros nós de barra ali também deviam ter.
        var used = ends.Keys.Where(d.Nodes.ContainsKey).Select(id => d.Nodes[id]).ToList();
        if (used.Count > 0 && d.Supports.Count > 0)
        {
            var z0 = used.Min(n => n.Z);
            var floor = used.Where(n => Math.Abs(n.Z - z0) < 1e-3).ToList();
            var bare = floor.Where(n => !held.Contains(n.Id) && !plates.Any(p => p.Holds(P(n)))).Select(n => n.Id).ToList();
            if (bare.Count > 0 && floor.Any(n => d.Supports.ContainsKey(n.Id)))
                result.Add(new ResultMessage(MessageSeverity.Warning, "scan.baseWithoutSupport",
                    l.Format("scan.baseWithoutSupport", bare.Count, string.Join(", ", bare.Take(8))), bare.Select(EntityRef.Node).ToList()));
        }

        // 4) Laje e pano sem carga em nenhum caso (o peso próprio da laje não conta: sobrecarga e revestimento costumam faltar).
        var loads = d.LoadCases.SelectMany(c => c.Loads).ToList();
        var loadedPlates = loads.OfType<PlatePressure>().Select(p => p.Plate).ToHashSet();
        var loadedPanels = loads.OfType<PanelLoad>().Select(p => p.Panel).ToHashSet();
        var bareSlabs = d.Plates.Keys.Where(id => !loadedPlates.Contains(id)).ToList();
        if (bareSlabs.Count > 0)
            result.Add(new ResultMessage(MessageSeverity.Note, "scan.unloadedSlabs",
                l.Format("scan.unloadedSlabs", bareSlabs.Count, string.Join(", ", bareSlabs.Take(8))), bareSlabs.Select(id => new EntityRef(EntityKind.Plate, id)).ToList()));
        // Pano sobre uma laje (sobra do gerador de prédio, que carrega a laje) não precisa de carga própria.
        var barePanels = d.LoadPanels.Values.Where(p => !loadedPanels.Contains(p.Id) && !plates.Any(s => p.Outline.All(s.Holds))).Select(p => p.Id).ToList();
        if (barePanels.Count > 0)
            result.Add(new ResultMessage(MessageSeverity.Note, "scan.unloadedPanels",
                l.Format("scan.unloadedPanels", barePanels.Count, string.Join(", ", barePanels.Take(8))), barePanels.Select(id => new EntityRef(EntityKind.Panel, id)).ToList()));

        // 6) Mola numa direção travada: o travamento vale e a mola some sem aviso (só vem assim de arquivo ou importação).
        var springs = d.Supports.Values.Where(s => Enumerable.Range(0, 6).Any(i => s.Fixes[i] && s.Springs[i] > 0)).Select(s => s.Node.Id).ToList();
        if (springs.Count > 0)
            result.Add(new ResultMessage(MessageSeverity.Warning, "scan.springOnFixed",
                l.Format("scan.springOnFixed", springs.Count, string.Join(", ", springs.Take(8))), springs.Select(EntityRef.Node).ToList()));

        // 7) Cp do túnel virtual guardado antes de mudar os panos.
        var (fresh, moved) = Reacao.Editor.Editing.WindEdits.TunnelStale(d);
        if (fresh.Count > 0 || moved)
            result.Add(new ResultMessage(MessageSeverity.Warning, "scan.tunnelStale",
                fresh.Count > 0 ? l.Format("scan.tunnelStale.new", fresh.Count, string.Join(", ", fresh.Take(8))) : l["scan.tunnelStale.moved"],
                fresh.Select(id => new EntityRef(EntityKind.Panel, id)).ToList()));

        // 5) Caso vazio (sem carga e sem peso próprio); o caso que recebe os cabos da laje protendida não é vazio.
        var tendonCases = d.Plates.Values.SelectMany(p => p.Tendons ?? []).Select(t => t.LoadCase).ToHashSet(StringComparer.Ordinal);
        foreach (var lc in d.LoadCases.Where(x => x.Loads.Count == 0 && !x.IncludeSelfWeight && !tendonCases.Contains(x.Name)))
            result.Add(new ResultMessage(MessageSeverity.Note, "scan.emptyCase", l.Format("scan.emptyCase", lc.Name), []));
        return result;
    }

    private readonly record struct Key(long X, long Y, long Z);

    /// <summary>Plano e caixa da laje: um nó no plano (1 mm) e dentro da caixa do contorno é ligado a ela no cálculo.</summary>
    private static (Func<Vector3, bool> Holds, int _) PlatePlane(Plate p)
    {
        var o = p.Outline[0];
        var normal = Vector3.Zero;
        for (var i = 1; i + 1 < p.Outline.Count && normal.Length < 1e-9; i++)
            normal = Vector3.Cross(p.Outline[i] - o, p.Outline[i + 1] - o);
        normal = normal.Length > 0 ? normal * (1 / normal.Length) : new Vector3(0, 0, 1);
        const double t = 1e-3;
        var (x0, x1) = (p.Outline.Min(v => v.X) - t, p.Outline.Max(v => v.X) + t);
        var (y0, y1) = (p.Outline.Min(v => v.Y) - t, p.Outline.Max(v => v.Y) + t);
        var (z0, z1) = (p.Outline.Min(v => v.Z) - t, p.Outline.Max(v => v.Z) + t);
        return (x => Math.Abs(Vector3.Dot(x - o, normal)) < t && x.X >= x0 && x.X <= x1 && x.Y >= y0 && x.Y <= y1 && x.Z >= z0 && x.Z <= z1, 0);
    }
}
