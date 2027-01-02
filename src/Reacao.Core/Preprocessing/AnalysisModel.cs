using Reacao.Core.IO;
using Reacao.Core.Loading;
using Reacao.Core.Meshing;
using Reacao.Core.Model;
using Reacao.Core.Validation;

namespace Reacao.Core.Preprocessing;

/// <summary>Trecho de uma barra do modelo no modelo de análise: a fração [Start, End] da barra original.</summary>
public sealed record MemberPiece(int MemberId, double Start, double End);

/// <summary>
/// Modelo de análise (ADR 0050): cópia do modelo em que as entidades de projeto viram entrada do solver. O modelo do
/// usuário não muda. Em ordem:
/// <list type="number">
/// <item>o apoio da sapata isolada fora do centro do pilar passa para o centro da sapata (<c>MoveNodes</c>);</item>
/// <item>as cargas dos panos viram cargas distribuídas nas barras (<see cref="PanelLoadDistribution"/>);</item>
/// <item>a disposição da seção com "considerar no cálculo" vira trecho rígido, somado ao da barra;</item>
/// <item>cada placa é malhada (<see cref="PanelMesher.Polygon"/>), as cargas da placa viram pressões nas cascas e as
/// barras de pórtico que recebem nós da malha são divididas nesses nós, com as cargas repartidas;</item>
/// <item>com <see cref="AnalysisSettings.MemberDivisions"/> maior que 1, cada barra de pórtico prismática é dividida
/// em partes iguais (<see cref="PanelMesher.SubdivideMembers"/>), para o P-Delta, a flambagem e a modal pegarem a
/// curvatura dentro da barra (o trecho que a malha da placa já deixou desse tamanho fica como está); os trechos ficam em <see cref="MemberPieces"/>.</item>
/// </list>
/// Sem placas, panos, disposição considerada nem divisões, a cópia é igual ao modelo. Os casos e as combinações estão na mesma
/// ordem do modelo do usuário.
/// </summary>
/// <summary>Largura efetiva (m) de uma carga concentrada no steel deck: capa, distância ao apoio mais próximo, vão e largura da laje.</summary>
public delegate double DeckLoadWidth(double topping, double position, double span, double slabWidth);

public sealed class AnalysisModel
{
    private AnalysisModel(
        StructuralModel model,
        IReadOnlyDictionary<int, IReadOnlyList<int>> plateShells,
        IReadOnlyDictionary<int, IReadOnlyList<MemberPiece>> memberPieces,
        IReadOnlyDictionary<int, IReadOnlyList<int>> plateRibs,
        IReadOnlyDictionary<int, IReadOnlyList<int>> plateSolidShells,
        IReadOnlyList<string> notes,
        IReadOnlyList<string> lostLoads)
    {
        Model = model;
        PlateShells = plateShells;
        PlateRibs = plateRibs;
        PlateSolidShells = plateSolidShells;
        MemberPieces = memberPieces;
        Notes = notes;
        LostLoads = lostLoads;
    }

    /// <summary>Modelo pronto para o solver.</summary>
    public StructuralModel Model { get; }

    /// <summary>Elementos de casca gerados para cada placa, pelo número da placa.</summary>
    public IReadOnlyDictionary<int, IReadOnlyList<int>> PlateShells { get; }

    /// <summary>
    /// Nervuras e vigotas geradas para cada laje unidirecional (ADR 0132), pelo número da placa: números das barras antes
    /// da divisão nos nós da malha (os trechos estão em <see cref="MemberPieces"/>).
    /// </summary>
    public IReadOnlyDictionary<int, IReadOnlyList<int>> PlateRibs { get; }

    /// <summary>
    /// Elementos de casca de cada placa que caem numa região maciça ou num capitel (com a espessura da região e a torção de
    /// placa maciça), pelo número da placa; só as placas que têm algum. A laje nervurada verifica esses como maciça.
    /// </summary>
    public IReadOnlyDictionary<int, IReadOnlyList<int>> PlateSolidShells { get; }

    /// <summary>
    /// Barras do modelo de análise que vieram de cada barra dividida: número da barra original → trechos, do início
    /// para o fim. O primeiro trecho mantém o número da barra. Barras não divididas não aparecem.
    /// </summary>
    public IReadOnlyDictionary<int, IReadOnlyList<MemberPiece>> MemberPieces { get; }

    /// <summary>Observações para o usuário (carga de pano sem barra, barra que não pôde ser dividida…).</summary>
    public IReadOnlyList<string> Notes { get; }

    /// <summary>Carga de pano que não entrou no cálculo: a estrutura foi verificada com menos carga do que o modelo diz.</summary>
    public IReadOnlyList<string> LostLoads { get; }

    /// <summary>Verdadeiro quando o modelo tem algo que só o modelo de análise leva ao solver.</summary>
    public static bool IsNeeded(StructuralModel model) =>
        model.Plates.Count > 0 || model.LoadPanels.Count > 0 || model.Foundations.Any(IsOffCenter)
        || model.Members.Any(m => m.Placement is { AffectsAnalysis: true, IsNeutral: false })
        || model.LoadCases.Any(c => c.PlatePressures.Count > 0 || c.PlateLineLoads.Count > 0 || c.PanelLoads.Count > 0 || c.StairLoads.Count > 0)
        || model.Analysis.MemberDivisions > 1 || model.Analysis.RigidJoints || model.Analysis.FlexibleWideColumns
        || ModelValidator.CoarseCompositePieces(model).Count > 0
        || model.Members.Any(m => m.Behavior == MemberBehavior.Frame && m.Length is > 0 and <= ShortPiece);

    /// <summary>Monta o modelo de análise.</summary>
    /// <param name="model">Modelo do usuário (não é alterado).</param>
    /// <param name="panelResolution">Divisões da grade dos panos de carga.</param>
    /// <param name="tolerance">Distância para nós coincidentes e barras no plano (m).</param>
    /// <param name="deckLoadWidth">
    /// Largura efetiva da carga concentrada no steel deck com capa (quem calcula é a norma): sem ela, a carga do nó fica na
    /// capa e chega às faixas vizinhas por acaso.
    /// </param>
    public static AnalysisModel Build(StructuralModel model, int panelResolution = PanelLoadDistribution.DefaultResolution, double tolerance = 1e-6,
        DeckLoadWidth? deckLoadWidth = null)
    {
        ArgumentNullException.ThrowIfNull(model);
        var copy = ModelFile.FromJson(MoveNodes(model, tolerance), out _);
        // o arquivo ainda não grava a redução da NBR 6120; o resto fica da cópia (casos da modal/flambagem apontam para ela)
        copy.Analysis = copy.Analysis with { LoadReduction = model.Analysis.LoadReduction };
        copy.Connections = model.Connections; // imutáveis: as mesmas, para a tela saber se a ligação mudou depois do cálculo
        foreach (var p in model.LoadPanels)
        {
            copy.SetLoadPanel(p); // os mesmos panos: a repartição de cada um fica guardada pelo objeto
        }

        var notes = new List<string>();
        var lost = new List<string>();

        var orphans = DistributePanels(copy, panelResolution, tolerance, lost);
        StairReactions(copy, lost);
        ApplyPlacements(copy, notes);
        SharedWeight(copy, notes);
        JoistEdgeShare.Apply(copy, notes);
        var plateShells = new Dictionary<int, IReadOnlyList<int>>();
        var plateRibs = new Dictionary<int, IReadOnlyList<int>>();
        var plateSolid = new Dictionary<int, IReadOnlyList<int>>();
        var pieces = new Dictionary<int, IReadOnlyList<MemberPiece>>();
        TieTinyMembers(copy, pieces, notes);
        // Pela geometria antes da malha; os nós do trecho rígido entram depois dela, para não mexer na malha da laje.
        var joints = copy.Analysis.RigidJoints || copy.Analysis.FlexibleWideColumns ? BeamColumnJoints.Ends(copy) : [];
        if (copy.Plates.Count > 0)
        {
            MeshPlates(copy, plateShells, plateRibs, plateSolid, tolerance, notes, lost);
            if (deckLoadWidth is not null)
            {
                SpreadDeckPointLoads(copy, plateRibs, deckLoadWidth, tolerance, notes);
            }

            SplitMembers(copy, pieces, tolerance, notes, joints, true, Surfaces(copy, plateShells), plateRibs.Values.SelectMany(x => x).ToHashSet());
            HingeSlabs(copy, plateShells, plateRibs, notes);
        }
        else if (joints.Count > 0)
        {
            SplitMembers(copy, pieces, tolerance, notes, joints, false);
        }

        PanelsOnPlates(copy, orphans, plateShells, Math.Max(tolerance, PanelLoadDistribution.PlaneTolerance), lost);

        SubdivideComposite(copy, pieces, notes, tolerance);
        Subdivide(copy, copy.Analysis.MemberDivisions, pieces, tolerance);

        foreach (var c in copy.LoadCases)
        {
            c.ClearAreaLoads();
        }

        return new AnalysisModel(copy, plateShells, pieces, plateRibs, plateSolid, notes, lost);
    }

    /// <summary>Sapata isolada com o centro fora do eixo do pilar (sapata de divisa sem viga alavanca).</summary>
    public static bool IsOffCenter(Foundation f)
    {
        ArgumentNullException.ThrowIfNull(f);
        return f.Kind == FoundationKind.Footing && f.Columns.Count == 1 && Math.Abs(f.OffsetX) + Math.Abs(f.OffsetY) > 1e-6;
    }

    /// <summary>
    /// O arquivo do modelo com os nós que o cálculo muda de lugar: o do pilar fora do eixo da viga vai para o eixo
    /// (<see cref="ColumnsToBeamAxis"/>), e o apoio de cada sapata isolada deslocada fica no centro dela, onde está a reação do solo: o nó, com o
    /// mesmo número, vai para o centro, e as barras chegam nele por um trecho rígido, no lugar de antes. Com o apoio rotulado, o
    /// momento N·e volta todo para o pilar; engastado, fica no solo. As reações e os deslocamentos do nó são os do centro.
    /// </summary>
    private static string MoveNodes(StructuralModel model, double tolerance)
    {
        var json = ModelFile.ToJson(model);
        var moves = model.Foundations.Where(IsOffCenter).Where(f => model.Supports.Any(s => s.Node.Id == f.Columns[0].Node))
            .GroupBy(f => f.Columns[0].Node).ToDictionary(g => g.Key, g => (X: g.First().OffsetX, Y: g.First().OffsetY));
        var centred = moves.Count > 0;
        foreach (var (id, move, _) in ColumnsToBeamAxis(model, tolerance).Where(x => !moves.ContainsKey(x.Node)))
            moves[id] = (move.X, move.Y);
        if (moves.Count == 0)
            return json;
        foreach (var id in moves.Keys.Where(id => model.Supports.Any(s => s.Node.Id == id)))
        {
            // shortcut: casca, sólido e laje não têm trecho rígido; ligar por corpo rígido quando um projeto pedir.
            var n = model.GetNode(id);
            var p = new Vector3(n.X, n.Y, n.Z);
            if (model.Shells.Any(s => s.Nodes.Any(k => k.Id == id)) || model.Solids.Any(s => s.Nodes.Any(k => k.Id == id))
                || model.Plates.Any(plate => PlaneGeometry.Normal(plate.Outline) is var normal && Math.Abs(Vector3.Dot(p - plate.Outline[0], normal)) <= Math.Max(tolerance, PanelLoadDistribution.PlaneTolerance)
                    && OnOutline(plate, p, normal)))
                throw new InvalidOperationException($"A sapata do nó {id} está fora do centro do pilar, e o nó dela recebe laje, casca ou sólido: baixe o nó da sapata com um trecho de pilar ou centre a sapata.");
        }

        var root = System.Text.Json.Nodes.JsonNode.Parse(json)!;
        foreach (var item in root["nodes"]!.AsArray())
        {
            if (moves.TryGetValue(item!["id"]!.GetValue<int>(), out var e))
                (item["x"], item["y"]) = (item["x"]!.GetValue<double>() + e.X, item["y"]!.GetValue<double>() + e.Y);
        }

        foreach (var item in root["members"]!.AsArray())
        {
            var m = model.GetMember(item!["id"]!.GetValue<int>());
            foreach (var (node, offset, key) in new[] { (m.Start.Id, m.OffsetAtStart, "offsetAtStart"), (m.End.Id, m.OffsetAtEnd, "offsetAtEnd") })
            {
                if (moves.TryGetValue(node, out var e))
                    item[key] = new System.Text.Json.Nodes.JsonArray(offset.X - e.X, offset.Y - e.Y, offset.Z);
            }
        }

        // A carga no nó continua no eixo do pilar: leva ao centro o momento r × F, com r = −e.
        foreach (var load in root["loadCases"]!.AsArray().SelectMany(c => c!["nodalLoads"]?.AsArray() ?? []))
        {
            if (!moves.TryGetValue(load!["node"]!.GetValue<int>(), out var e))
                continue;
            var v = load["values"]!.AsArray().Select(x => x!.GetValue<double>()).ToArray();
            load["values"] = new System.Text.Json.Nodes.JsonArray(v[0], v[1], v[2], v[3] - e.Y * v[2], v[4] + e.X * v[2], v[5] - e.X * v[1] + e.Y * v[0]);
        }

        // Na cópia o nó já está no centro: montar o modelo de análise dela de novo não desloca outra vez.
        foreach (var f in (centred ? root["foundations"]!.AsArray() : []).Where(f => f!["kind"]!.ToString() == nameof(FoundationKind.Footing)))
        {
            (f!["offsetX"], f["offsetY"]) = (0.0, 0.0);
        }

        return root.ToJsonString();
    }

    /// <summary>
    /// Nós de pilar dentro da laje e fora do eixo da viga que chega neles por trecho rígido, com o corpo do pilar e o da viga ainda
    /// encostados: o passo do nó até o eixo (no cruzamento de duas vigas, até o encontro dos eixos). <c>Beside</c> diz que o nó está
    /// além da largura da viga, e só o corpo do pilar alcança ela. A laje presa ao nó do pilar e, a centímetros
    /// dali, à viga, formava um binário que não existe na obra. O pilar fica no lugar: quem recebe o trecho rígido é ele.
    /// </summary>
    public static IEnumerable<(int Node, Vector3 Move, bool Beside)> ColumnsToBeamAxis(StructuralModel model, double tolerance = 1e-6)
    {
        ArgumentNullException.ThrowIfNull(model);
        static bool Touches(Plate p, Vector3 at) => PlaneGeometry.Normal(p.Outline) is var normal
            && Math.Abs(Vector3.Dot(at - p.Outline[0], normal)) <= PanelLoadDistribution.PlaneTolerance && OnOutline(p, at, normal);
        var plates = model.Plates.Where(p => p.Outline.Count >= 3).ToLookup(p => p.Kind == PlateKind.Wall);
        var slabs = plates[false].Where(p => Math.Abs(PlaneGeometry.Normal(p.Outline).Z) > 1 - 1e-9).ToList();
        if (slabs.Count == 0)
            yield break;
        // Nó com outra ligação própria fica onde está.
        var held = model.Supports.Select(s => s.Node).Concat(model.Shells.SelectMany(s => s.Nodes)).Concat(model.Solids.SelectMany(s => s.Nodes))
            .Concat(model.RigidBodies.SelectMany(b => b.Nodes)).Concat(model.EqualConstraints.SelectMany(b => b.Nodes)).Select(n => n.Id).ToHashSet();
        foreach (var ends in model.Members.SelectMany(m => new[] { (Node: m.Start, Member: m, Offset: m.OffsetAtStart), (Node: m.End, Member: m, Offset: m.OffsetAtEnd) }).GroupBy(x => x.Node.Id))
        {
            var n = ends.First().Node;
            if (held.Contains(n.Id) || ends.All(x => x.Offset.Length <= tolerance) || !ends.Any(x => Math.Abs(x.Member.End.Z - x.Member.Start.Z) > 0.9 * x.Member.Length))
                continue;
            var at = new Vector3(n.X, n.Y, n.Z);
            var on = slabs.Where(p => Touches(p, at)).ToList();
            if (on.Count == 0 || plates[true].Any(w => Touches(w, at)))
                continue;
            var columns = ends.Where(x => Math.Abs(x.Member.End.Z - x.Member.Start.Z) > 0.9 * x.Member.Length).ToList();
            // De cada viga, a normal ao eixo no plano da laje e a distância do nó até ele; a mais larga manda.
            var beams = ends.Where(x => Carries(x.Member) && x.Member.Section.Bounds is not null
                && Math.Abs(x.Member.EndPoint.Z - x.Member.StartPoint.Z) <= PanelLoadDistribution.PlaneTolerance).Select(x =>
            {
                var axis = (x.Member.EndPoint - x.Member.StartPoint).Normalized();
                var side = new Vector3(-axis.Y, axis.X, 0);
                return (Side: side, Off: Vector3.Dot(x.Offset, side), Half: HalfWidth(x.Member, side), Column: columns.Max(c => HalfWidth(c.Member, side)));
            }).Where(b => Math.Abs(b.Off) <= b.Half + Math.Max(b.Column, EdgeSnap)).OrderByDescending(b => b.Half).ToList();
            if (beams.Count == 0)
                continue;
            var first = beams[0];
            var move = first.Side * first.Off;
            foreach (var (side, off, _, _) in beams.Where(b => Math.Abs(Vector3.Cross(first.Side, b.Side).Z) > 0.5).Take(1))
            {
                var sine = Vector3.Cross(first.Side, side).Z;
                move = new Vector3((first.Off * side.Y - off * first.Side.Y) / sine, (off * first.Side.X - first.Off * side.X) / sine, 0);
            }

            // Fora da laje (borda na linha dos pilares, viga por fora dela), o nó segue segurando a borda.
            if (move.Length > tolerance && on.All(p => OnOutline(p, at + move, PlaneGeometry.Normal(p.Outline))))
                yield return (n.Id, move, beams.Any(b => Math.Abs(b.Off) > b.Half + EdgeSnap));
        }
    }

    private static double HalfWidth(Member m, Vector3 side)
    {
        var axes = m.LocalAxes();
        double Across(int i) => Math.Abs(axes[i, 0] * side.X + axes[i, 1] * side.Y + axes[i, 2] * side.Z);
        return m.Section.Bounds is { } box ? (Across(1) * (box.YMax - box.YMin) + Across(2) * (box.ZMax - box.ZMin)) / 2 : 0;
    }

    private static bool OnOutline(Plate plate, Vector3 p, Vector3 normal)
    {
        var u = (plate.Outline[1] - plate.Outline[0]).Normalized();
        var v = Vector3.Cross(normal, u);
        (double, double) To2D(Vector3 q) => (Vector3.Dot(q - plate.Outline[0], u), Vector3.Dot(q - plate.Outline[0], v));
        var polygon = plate.Outline.Select(To2D).ToArray();
        // Na borda ou no canto o teste de dentro é incerto: vale também a distância a cada lado.
        return PanelLoadDistribution.Inside(polygon, To2D(p)) || Enumerable.Range(0, plate.Outline.Count).Any(i =>
        {
            var (a, b) = (plate.Outline[i], plate.Outline[(i + 1) % plate.Outline.Count]);
            var t = Math.Clamp(Vector3.Dot(p - a, b - a) / Vector3.Dot(b - a, b - a), 0, 1);
            return (p - (a + (b - a) * t)).Length <= PanelLoadDistribution.PlaneTolerance;
        });
    }

    /// <summary>
    /// Reparte as cargas dos panos pelas barras; devolve as que não acharam barra nenhuma, para irem à laje do mesmo
    /// plano (<see cref="PanelsOnPlates"/>).
    /// </summary>
    private static List<(LoadCase Case, LoadPanel Panel, PanelLoad Load)> DistributePanels(StructuralModel model, int resolution, double tolerance, List<string> lost)
    {
        var orphans = new List<(LoadCase, LoadPanel, PanelLoad)>();
        // Um núcleo por pano (as cargas dele em todos os casos usam a mesma grade); as cargas entram na ordem dos casos.
        Dictionary<object, PanelDistributionResult> results;
        try
        {
            results = Compute();
        }
        catch (AggregateException e) when (e.InnerException is { } inner)
        {
            // Quem chama trata o erro do pano (contorno, direção do vão), não o do paralelo.
            System.Runtime.ExceptionServices.ExceptionDispatchInfo.Throw(inner);
            throw;
        }

        Dictionary<object, PanelDistributionResult> Compute() => model.LoadCases.SelectMany(c => c.PanelLoads).GroupBy(l => l.Panel)
            .Where(g => model.FindLoadPanel(g.Key) is not null)
            .AsParallel()
            .SelectMany(g => g.Select(l => (Load: l, Result: PanelLoadDistribution.Distribute(model, model.FindLoadPanel(g.Key)!, l, resolution, tolerance))).ToList())
            .ToDictionary(x => (object)x.Load, x => x.Result, ReferenceEqualityComparer.Instance);
        foreach (var c in model.LoadCases)
        {
            foreach (var load in c.PanelLoads)
            {
                if (model.FindLoadPanel(load.Panel) is not { } panel)
                {
                    lost.Add($"Caso \"{c.Name}\": o pano {load.Panel} não existe; a carga foi ignorada.");
                    continue;
                }

                var result = results[load];
                foreach (var l in result.Loads)
                {
                    c.Add(l);
                }

                var total = Math.Abs(load.Value) * PlaneGeometry.Area(panel.Outline);
                if (result.Loads.Count == 0 && total > 0)
                {
                    orphans.Add((c, panel, load));
                }
                else if (Math.Abs(result.Unassigned) > 1e-9 * Math.Max(1, total))
                {
                    lost.Add($"Caso \"{c.Name}\", pano {panel.Id}: {Math.Abs(result.Unassigned):0.###} kN não acharam barra e ficaram fora da análise.");
                }
            }
        }

        return orphans;
    }

    /// <summary>
    /// Reações das escadas (vão biapoiado) nas vigas e lajes embaixo de cada ponta, uniformes na largura do lance. O apoio no
    /// terreno não carrega a estrutura. A ponta sem viga nem laje embaixo sai em <paramref name="lost"/>.
    /// </summary>
    private static void StairReactions(StructuralModel model, List<string> lost)
    {
        var loads = model.LoadCases.SelectMany(c => c.StairLoads.Select(l => (Case: c, Load: l))).ToList();
        if (loads.Count == 0)
            return;
        var ends = new Dictionary<int, IReadOnlyList<LineSupport>[]>();
        foreach (var (c, load) in loads)
        {
            if (model.Stairs.FirstOrDefault(s => s.Id == load.Stair) is not { } stair)
            {
                lost.Add($"Caso \"{c.Name}\": a escada {load.Stair} não existe; a carga foi ignorada.");
                continue;
            }

            if (!ends.TryGetValue(stair.Id, out var supports))
                ends[stair.Id] = supports = [LineSupports.Of(model.Members, model.Plates, stair, false), LineSupports.Of(model.Members, model.Plates, stair, true)];
            var (start, end) = stair.Reactions(load.Dead, load.Live);
            foreach (var (q, spots, where) in new[] { (start, supports[0], "de baixo"), (end, supports[1], "de cima") })
            {
                if (q == 0 || stair.OnGround && where == "de baixo")
                    continue;
                foreach (var s in spots)
                {
                    if (s.Member is { } m)
                        c.Add(new MemberDistributedLoad(m, LoadDirection.GlobalZ, -q, -q, s.MemberFrom, s.MemberTo));
                    else
                        c.Add(new PlateLineLoad(s.Plate!.Id, s.Start, s.End, -q));
                }

                if (stair.Width - spots.Sum(s => s.To - s.From) is > 0.025 and var missing)
                    lost.Add($"Caso \"{c.Name}\", escada {stair.Id}: o apoio {where} tem {missing:0.##} m sem viga nem laje embaixo; {Math.Abs(q) * missing:0.##} kN ficaram fora da análise.");
            }
        }
    }

    /// <summary>
    /// Pano sem barra nenhuma (telhado liso, laje sem vigas internas): a carga vai como pressão para os elementos das
    /// lajes do mesmo plano cujo centro cai dentro do pano. O que não acha laje continua avisado como carga fora do cálculo.
    /// </summary>
    private static void PanelsOnPlates(
        StructuralModel model, List<(LoadCase Case, LoadPanel Panel, PanelLoad Load)> orphans, Dictionary<int, IReadOnlyList<int>> plateShells,
        double tolerance, List<string> lost)
    {
        var shells = model.Shells.ToDictionary(sh => sh.Id);
        var cache = new Dictionary<LoadPanel, List<(ShellElement Shell, double Sign)>>(ReferenceEqualityComparer.Instance);
        foreach (var (c, panel, load) in orphans)
        {
            if (!cache.TryGetValue(panel, out var under))
            {
                var normal = PlaneGeometry.Normal(panel.Outline);
                var origin = panel.Outline[0];
                var u = (panel.Outline[1] - origin).Normalized();
                var v = Vector3.Cross(normal, u);
                (double, double) To2D(Vector3 q) => (Vector3.Dot(q - origin, u), Vector3.Dot(q - origin, v));
                var polygon = panel.Outline.Select(To2D).ToArray();
                under = [];
                foreach (var id in plateShells.Values.SelectMany(ids => ids))
                {
                    var shell = shells[id];
                    var points = shell.Nodes.Select(n => new Vector3(n.X, n.Y, n.Z)).ToList();
                    var center = points.Aggregate((a, b) => a + b) * (1.0 / points.Count);
                    var own = PlaneGeometry.Normal(points);
                    if (Math.Abs(Vector3.Dot(own, normal)) > 1 - 1e-6 && points.All(p => Math.Abs(Vector3.Dot(p - origin, normal)) <= tolerance)
                        && PanelLoadDistribution.Inside(polygon, To2D(center)))
                    {
                        under.Add((shell, Math.Sign(Vector3.Dot(own, normal))));
                    }
                }

                cache[panel] = under;
            }

            var area = PlaneGeometry.Area(panel.Outline);
            var covered = under.Sum(x => x.Shell.Area);
            // Faixas do vento (formato 65): cada elemento leva a pressão da faixa do seu centro, reescalada para a força do pano
            // não mudar com a malha.
            double At(ShellElement sh) => load.Bands is not { } b ? load.Value
                : load.At(Vector3.Dot(sh.Nodes.Select(n => new Vector3(n.X, n.Y, n.Z)).Aggregate((x, y) => x + y) * (1.0 / sh.Nodes.Count), b.Axis));
            var banded = under.Sum(x => At(x.Shell) * x.Shell.Area);
            var fix = load.Bands is not null && Math.Abs(banded) > 1e-12 ? load.Value * covered / banded : 1;
            // Pano inteiro sobre uma laje (base de caixa d'água, equipamento): os elementos com centro dentro somam outra área
            // que a do pano, conforme a malha, e a força ia até 40 % abaixo ou acima de q·A. Com o pano todo na laje, vale q·A.
            var onSlab = covered > 0 && model.Plates.Any(pl => pl.Outline.Count >= 3
                && Math.Abs(Vector3.Dot(PlaneGeometry.Normal(pl.Outline), PlaneGeometry.Normal(panel.Outline))) > 1 - 1e-6
                && panel.Outline.All(p => Math.Abs(Vector3.Dot(p - pl.Outline[0], PlaneGeometry.Normal(pl.Outline))) <= tolerance
                    && OnOutline(pl, p, PlaneGeometry.Normal(pl.Outline))));
            if (onSlab)
            {
                fix *= area / covered;
                covered = area;
            }

            foreach (var (shell, sign) in under)
            {
                var value = At(shell) * fix;
                // Normal do pano → normal do elemento (pode ser a oposta); direção global passa como está.
                c.Add(load.Direction switch
                {
                    LoadDirection.GlobalX => new ShellPressure(shell, value, ShellLoadDirection.GlobalX),
                    LoadDirection.GlobalY => new ShellPressure(shell, value, ShellLoadDirection.GlobalY),
                    LoadDirection.GlobalZ => new ShellPressure(shell, value, ShellLoadDirection.GlobalZ),
                    _ => new ShellPressure(shell, sign * value),
                });
            }

            var missing = Math.Abs(load.Value) * Math.Max(0, area - covered);
            if (missing > 1e-6 * Math.Abs(load.Value) * area)
            {
                lost.Add($"Caso \"{c.Name}\", pano {panel.Id}: {missing:0.###} kN não acharam barra nem laje e ficaram fora da análise.");
            }
        }
    }

    private static void ApplyPlacements(StructuralModel model, List<string> notes)
    {
        var leveled = new List<int>();
        foreach (var m in model.Members.Where(m => m.Placement is { AffectsAnalysis: true, IsNeutral: false }).ToList())
        {
            var (start, end) = m.Placement!.AxisOffsets(m, m.Section.Bounds);
            if (SlabAlong(model, m) is { } slab)
            {
                // A laje está no plano dos nós, não na cota da obra: afastar só a viga soldaria a laje a ela como mesa de viga T,
                // com o momento virando força normal na viga e tração na capa, que ninguém arma (ADR 0284).
                Vector3 InPlane(Vector3 v) => v - slab * Vector3.Dot(v, slab);
                if ((InPlane(start) - start).Length + (InPlane(end) - end).Length > 1e-6)
                    leveled.Add(m.Id);
                (start, end) = (InPlane(start), InPlane(end));
            }

            Member Placed(double? roll) =>
                Copy(m, m.Id, m.Start, m.End, m.ConnectionAtStart, m.ConnectionAtEnd, m.OffsetAtStart + start, m.OffsetAtEnd + end, m.Foundation, roll: roll);
            var placed = Placed(null);
            if (start != end)
            {
                // O pilar deixa de ser vertical e a convenção dos eixos muda: o giro mantém a seção virada como foi desenhada.
                var (wanted, plain) = (m.LocalAxes(), Placed(0).LocalAxes());
                double Dot(int row) => wanted[2, 0] * plain[row, 0] + wanted[2, 1] * plain[row, 1] + wanted[2, 2] * plain[row, 2];
                placed = Placed(Math.Atan2(-Dot(1), Dot(2)));
            }

            Replace(model, m, new[] { (placed, 0.0, 1.0) });
        }

        if (leveled.Count > 0)
        {
            notes.Add($"Barras {string.Join(", ", leveled.Order())}: a altura da disposição da seção (\"Considerar no cálculo\") não entrou no cálculo, porque a laje está no mesmo plano dos nós e viraria mesa da viga; o deslocamento no plano da laje entrou. Para calcular como viga T, digite o trecho rígido na barra.");
        }
    }

    /// <summary>Normal da laje que passa pela barra (no plano dos nós, encostada em parte do comprimento); nula se não houver.</summary>
    private static Vector3? SlabAlong(StructuralModel model, Member m)
    {
        var (a, b) = (new Vector3(m.Start.X, m.Start.Y, m.Start.Z), new Vector3(m.End.X, m.End.Y, m.End.Z));
        foreach (var plate in model.Plates.Where(p => p.Kind != PlateKind.Wall))
        {
            var normal = PlaneGeometry.Normal(plate.Outline);
            if (new[] { a, b }.Any(p => Math.Abs(Vector3.Dot(p - plate.Outline[0], normal)) > PanelLoadDistribution.PlaneTolerance))
                continue;
            // Um ponto de cada lado do eixo: na viga de borda, o do eixo cai sobre o contorno.
            var side = Vector3.Cross(normal, (b - a).Normalized()) * (10 * PanelLoadDistribution.PlaneTolerance);
            if (Enumerable.Range(0, 20).Select(i => a + (b - a) * ((i + 0.5) / 20)).Any(p => InsidePlate(plate, p + side, 0) || InsidePlate(plate, p - side, 0)))
                return normal;
        }

        return null;
    }

    /// <summary>
    /// Concreto que a laje e a viga moldadas no local têm em comum: o peso próprio de cada uma sai das medidas inteiras dela, e a
    /// laje vai até o eixo da viga. A parte dentro da viga sai do peso como carga para cima na própria viga, nos casos com peso próprio.
    /// shortcut: vigas que se cruzam e viga dentro do pilar seguem contando o trecho comum duas vezes, a favor da segurança.
    /// </summary>
    private static void SharedWeight(StructuralModel model, List<string> notes)
    {
        var cases = model.LoadCases.Where(c => c.IncludeSelfWeight).ToList();
        var slabs = model.Plates.Where(p => p.Kind == PlateKind.Slab && p.Material.Kind == MaterialKind.CastInPlaceConcrete && p.Outline.Count >= 3)
            .Select(p => (Plate: p, Normal: PlaneGeometry.Normal(p.Outline))).ToList();
        if (cases.Count == 0 || slabs.Count == 0)
            return;
        var total = 0.0;
        const int strips = 8;
        foreach (var m in model.Members.Where(m => m.Material.Kind == MaterialKind.CastInPlaceConcrete && Carries(m) && m.IsPrismatic && m.Section.Bounds is not null).ToList())
        {
            var (a, b, box, axes) = (m.StartPoint, m.EndPoint, m.Section.Bounds!, m.LocalAxes());
            var (dir, length) = ((b - a).Normalized(), (b - a).Length);
            // Laje no plano da viga ou cortada por ela em altura, com a viga deitada nesse plano.
            var near = slabs.Where(x => Math.Abs(Vector3.Dot(dir, x.Normal)) < 1e-3 && Math.Abs(Vector3.Dot(a - x.Plate.Outline[0], x.Normal)) < box.ZMax - box.ZMin + box.YMax - box.YMin).ToList();
            if (near.Count == 0 || length < 1e-3)
                continue;
            var steps = Math.Max(1, (int)Math.Ceiling(length / 0.25));
            var weights = Enumerable.Range(0, steps).Select(k => Enumerable.Range(0, strips).Sum(j => near.Max(x =>
            {
                var side = Vector3.Cross(x.Normal, dir);
                double Along(int i, Vector3 v) => Math.Abs(axes[i, 0] * v.X + axes[i, 1] * v.Y + axes[i, 2] * v.Z);
                var depth = Along(1, x.Normal) * (box.YMax - box.YMin) + Along(2, x.Normal) * (box.ZMax - box.ZMin);
                // Largura média, para a seção T ou L não descontar a mesa como se fosse alma.
                var width = Math.Min(m.Section.Area / depth, Along(1, side) * (box.YMax - box.YMin) + Along(2, side) * (box.ZMax - box.ZMin));
                var off = Vector3.Dot(a - x.Plate.Outline[0], x.Normal);
                var q = a + dir * (length * (k + 0.5) / steps) + side * (width * ((j + 0.5) / strips - 0.5)) - x.Normal * off;
                if (!InsidePlate(x.Plate, q, 0))
                    return 0;
                var (concrete, height) = CastThickness(x.Plate, q);
                var shared = Math.Min(height / 2, off + depth / 2) - Math.Max(-height / 2, off - depth / 2);
                return shared <= 0 ? 0 : x.Plate.Material.UnitWeight * width / strips * concrete * Math.Min(1, shared / height);
            }))).ToList();
            for (var k = 0; k < steps;)
            {
                var end = k + 1;
                while (end < steps && Math.Abs(weights[end] - weights[k]) < 1e-9)
                    end++;
                if (weights[k] > 0)
                {
                    var (from, to) = (m.Length * k / steps, m.Length * end / steps);
                    total += weights[k] * (to - from);
                    foreach (var c in cases)
                        c.Add(new MemberDistributedLoad(m, LoadDirection.GlobalZ, c.SelfWeightFactor * weights[k], c.SelfWeightFactor * weights[k], from, to));
                }

                k = end;
            }
        }

        if (total > 0)
            notes.Add(string.Create(System.Globalization.CultureInfo.GetCultureInfo("pt-BR"),
                $"Peso próprio: {total:N1} kN de concreto comum a lajes e vigas contam uma vez só (descontados nas vigas)."));
    }

    // Espessura de concreto por área, a do peso da casca, e altura da laje no ponto. A nervurada em barras só desconta a capa: não se
    // sabe se alguma nervura entra na viga.
    private static (double Concrete, double Height) CastThickness(Plate plate, Vector3 p)
    {
        var region = (plate.Regions ?? []).FirstOrDefault(r => r.Kind != SlabRegionKind.Recess && r.Thickness is not null && InsidePlate(plate with { Outline = r.Outline, Openings = null }, p, 0));
        return region?.Thickness is { } solid ? (solid, solid) : plate.System switch
        {
            null or { IsSolid: true } or { Type: SlabType.PostTensioned } => (plate.Thickness, plate.Thickness),
            { Type: SlabType.Ribbed, TwoWay: true, TotalHeight: { } h } => (SlabThickness(plate, []).Membrane, h),
            { Type: SlabType.Ribbed or SlabType.Lattice or SlabType.PrecastJoist, Topping: { } hf, TotalHeight: { } h } => (hf, h),
            _ => (0, plate.Thickness),
        };
    }

    /// <summary>Distância até a qual a borda da laje passa para o eixo da viga paralela a ela (a mesma das conferências de apoio).</summary>
    private const double EdgeSnap = 0.01;

    /// <summary>
    /// Borda da laje a até 1 cm do eixo de uma viga paralela a ela: passa para o eixo, na largura toda, e o retângulo segue
    /// retângulo. Laje vinda de outro programa fica a milímetros do eixo e, sem nó sobre ele, a borda ficava solta da viga sem aviso.
    /// </summary>
    private static Plate SnapEdges(StructuralModel model, Plate plate, double tolerance)
    {
        var o = plate.Outline;
        if (plate.Kind == PlateKind.Wall || o.Count < 3)
            return plate;
        var normal = PlaneGeometry.Normal(o);
        var beams = model.Members.Where(m => Carries(m)).Select(m => (A: m.StartPoint, B: m.EndPoint))
            .Where(b => Math.Abs(Vector3.Dot(b.A - o[0], normal)) <= tolerance && Math.Abs(Vector3.Dot(b.B - o[0], normal)) <= tolerance).ToList();
        var shift = new double[o.Count];
        for (var i = 0; i < o.Count; i++)
        {
            var side = o[(i + 1) % o.Count] - o[i];
            var (length, dir) = (side.Length, side.Normalized());
            var across = Vector3.Cross(normal, dir);
            (double Overlap, double Off) best = (0, 0);
            foreach (var (a, b) in beams)
            {
                var (off, end) = (Vector3.Dot(a - o[i], across), Vector3.Dot(b - o[i], across));
                var (t0, t1) = (Vector3.Dot(a - o[i], dir), Vector3.Dot(b - o[i], dir));
                var overlap = Math.Min(length, Math.Max(t0, t1)) - Math.Max(0, Math.Min(t0, t1));
                if (Math.Abs(off) <= EdgeSnap && Math.Abs(end - off) <= tolerance && overlap > EdgeSnap && overlap > best.Overlap)
                    best = (overlap, off);
            }

            shift[i] = Math.Abs(best.Off) > tolerance ? best.Off : 0;
        }

        if (shift.All(x => x == 0))
            return plate;
        // Cada canto fica no encontro das duas bordas deslocadas; bordas em linha andam juntas ou o canto fica como está.
        var outline = o.Select((p, i) =>
        {
            var before = (i + o.Count - 1) % o.Count;
            var (u, v) = ((p - o[before]).Normalized(), (o[(i + 1) % o.Count] - p).Normalized());
            var sine = Vector3.Dot(Vector3.Cross(u, v), normal);
            var (d0, d1) = (shift[before], shift[i]);
            return Math.Abs(sine) > 0.05 ? p + v * (d0 / sine) - u * (d1 / sine)
                : Math.Abs(d0 - d1) <= tolerance ? p + Vector3.Cross(normal, u) * d0 : p;
        }).ToList();
        return plate with { Outline = outline };
    }

    /// <summary>Barra que pode apoiar a laje no plano dela: de pórtico, sem ser tirante, escora ou contraventamento.</summary>
    private static bool Carries(Member m) => m.Behavior == MemberBehavior.Frame && m.AxialLimit == AxialLimit.None && m.Design?.Role != MemberRole.Brace;

    /// <summary>
    /// Canto da placa a menos de 1 mm de um nó do modelo, no plano da placa, passa para o nó. Contorno vindo de IFC ou
    /// DXF costuma ficar a décimos de milímetro dos nós das vigas; sem isso, a malha cria um nó ao lado do da viga, a
    /// viga é dividida nele e o trecho de 0,05 mm dá mecanismo falso pela diferença de rigidez.
    /// </summary>
    private static Plate SnapCorners(StructuralModel model, Plate plate, double tolerance)
    {
        var normal = PlaneGeometry.Normal(plate.Outline);
        var origin = plate.Outline[0];
        var snap = Math.Max(tolerance, PanelLoadDistribution.PlaneTolerance);
        var moved = false;
        var outline = plate.Outline.ToList();
        for (var i = 0; i < outline.Count; i++)
        {
            Vector3? best = null;
            var distance = snap;
            foreach (var n in model.Nodes)
            {
                var q = new Vector3(n.X, n.Y, n.Z);
                var d = (q - outline[i]).Length;
                if (d <= distance && Math.Abs(Vector3.Dot(q - origin, normal)) <= tolerance)
                    (best, distance) = (q, d);
            }

            if (best is { } point && distance > Validation.ModelValidator.GeometricTolerance)
                (outline[i], moved) = (point, true);
        }

        return moved && outline.Distinct().Count() == outline.Count ? plate with { Outline = outline } : plate;
    }

    /// <summary>Elementos reservados a cada placa: a placa n fica com os números n·<see cref="PlateShellBlock"/> + 1 em diante.</summary>
    public const int PlateShellBlock = 100_000;

    private static void MeshPlates(
        StructuralModel model, Dictionary<int, IReadOnlyList<int>> plateShells, Dictionary<int, IReadOnlyList<int>> plateRibs,
        Dictionary<int, IReadOnlyList<int>> plateSolid, double tolerance, List<string> notes, List<string> lost)
    {
        // Numeração estável: cada placa tem a sua faixa, que não depende das outras placas nem da ordem de malha.
        var stable = model.Shells.All(s => s.Id < PlateShellBlock) && model.Nodes.All(n => n.Id < PlateShellBlock)
            && model.Plates.All(p => p.Id > 0 && p.Id < int.MaxValue / PlateShellBlock - 1);
        if (!stable)
        {
            notes.Add($"Os nós e os elementos das placas ficam com a numeração da malha, que pode mudar entre cálculos: há nó ou casca do usuário com número a partir de {PlateShellBlock} ou placa com número fora da faixa.");
        }

        foreach (var drawn in model.Plates.OrderBy(p => p.Id))
        {
            // Canto repetido no contorno: o lado de comprimento nulo não tem direção para a malha.
            var corners = drawn.Outline.Where((p, i) => (p - drawn.Outline[(i + 1) % drawn.Outline.Count]).Length > tolerance).ToList();
            var plate = corners.Count == drawn.Outline.Count ? drawn : drawn with { Outline = corners };
            plate = SnapCorners(model, SnapEdges(model, plate, tolerance), tolerance);
            var ribs = Ribs(model, plate, tolerance, notes);
            if (ribs is not null)
            {
                plateRibs[plate.Id] = ribs;
                // Sem capa, faixas soltas; com capa, a capa vira casca e segue o caminho das nervuras.
                if (plate.System!.Type is SlabType.HollowCore or SlabType.SteelDeck && !(plate.System.Topping > 0))
                {
                    StripLoads(model, plate, ribs, notes);
                    LineLoadsOnStrips(model, plate, ribs, lost);
                    plateShells[plate.Id] = Array.Empty<int>();
                    if (plate.Tendons is { Count: > 0 })
                    {
                        notes.Add($"Placa {plate.Id}: a laje por faixas sem capa não leva os cabos de protensão; as cargas deles ficaram fora do cálculo.");
                    }

                    continue;
                }
            }

            var normal = PlaneGeometry.Normal(plate.Outline);
            var origin = plate.Outline[0];
            var polygon = plate.Outline;
            var through = model.Nodes
                .Select(n => new Vector3(n.X, n.Y, n.Z))
                .Concat(MeetingPoints(model, plate, tolerance, triangles: true))
                .Where(p => Math.Abs(Vector3.Dot(p - origin, normal)) <= tolerance && InsidePlate(plate, p, tolerance))
                .Concat(RegionCorners(plate, tolerance))
                .ToList();
            var lastNode = model.Nodes.Count == 0 ? 0 : model.Nodes.Max(n => n.Id);
            var (membrane, bending) = ribs is not null ? (plate.System!.Topping!.Value, (double?)null) : SlabThickness(plate, notes);
            bending = Reduced(plate, bending ?? membrane) ?? bending;
            if (ribs is not null && plate.StiffnessFactor < 1 && plate.System!.Type is SlabType.HollowCore or SlabType.SteelDeck)
            {
                notes.Add($"Placa {plate.Id}: o fator de rigidez {plate.StiffnessFactor:0.##} não vale nas faixas pré-fabricadas, que ficam com a rigidez inteira.");
            }
            // Alveolar e steel deck: a capa fica com 1/1000 da flexão e da cortante, só para não soltar os nós; a cortante
            // inteira prendia o giro da viga ao lado da viga-mestra e tirava dela 1/4 da carga (ADR 00199). A vigota
            // biapoiada também (ADR 00200): a capa contínua levava momento negativo sobre a viga e carga às vigas paralelas.
            var properties = new PanelProperties(membrane, plate.Material)
            {
                BendingThickness = bending, MaterialDirection = plate.LocalAxisX,
                FoundationModulus = plate.FoundationModulus ?? 0,
                FoundationContact = normal.Z > 0 ? FoundationContact.BelowOnly : FoundationContact.AboveOnly,
                Modifiers = ribs is not null && (plate.System!.Type is SlabType.HollowCore or SlabType.SteelDeck || plate.System.PinnedRibs) ? new ShellModifiers(Bending: 0.001, Shear: 0.001) { Topping = true }
                    : ribs is null && RibbedTwist(plate) is { } twist ? new ShellModifiers { Twist = twist, Ribbed = true, Direction = plate.System!.Direction ?? plate.LocalAxisX ?? polygon[1] - polygon[0] }
                    : ribs is null && plate.TwistFactor < 1 ? new ShellModifiers { Twist = plate.TwistFactor, Direction = plate.DesignAxes().X } : null,
            };
            var shells = QuadMesh(model, plate, properties, tolerance)
                ?? OrthogonalMesh(model, plate, properties, tolerance)
                ?? PanelMesher.Polygon(model, polygon, plate.MeshSize, properties, plate.Openings, [.. through, .. BeamLinePoints(model, plate, tolerance)],
                    tolerance, ColumnRefinement(model, plate, tolerance, rings: true)).Shells;
            if (ribs is null && plate.TwistFactor < 1 && RibbedTwist(plate) is null && shells.Any(s => s.IsTriangle))
            {
                notes.Add($"Placa {plate.Id}: a malha tem triângulos, em que o fator de torção {plate.TwistFactor:0.##} quase não vale (o elemento prende a torção).");
            }

            // Nós novos desta placa (na ordem da malha), com a mesma faixa dos elementos: os de outras placas e os do
            // usuário que a malha reaproveita ficam como estão.
            var fresh = model.Nodes.Where(n => n.Id > lastNode).OrderBy(n => n.Id).ToList();
            if (stable && shells.Count < PlateShellBlock && fresh.Count < RibBlock)
            {
                foreach (var s in shells)
                {
                    model.RemoveShell(s.Id);
                }

                var renamed = new Dictionary<Node, Node>(ReferenceEqualityComparer.Instance);
                foreach (var n in fresh)
                {
                    model.RemoveNode(n.Id);
                }

                for (var k = 0; k < fresh.Count; k++)
                {
                    renamed[fresh[k]] = model.AddNode(plate.Id * PlateShellBlock + k + 1, fresh[k].X, fresh[k].Y, fresh[k].Z);
                }

                shells = shells.Select((s, k) => model.AddShell(s.WithId(plate.Id * PlateShellBlock + k + 1,
                    s.Nodes.Select(n => renamed.GetValueOrDefault(n, n)).ToList()))).ToList();
            }
            else if (stable)
            {
                notes.Add($"Placa {plate.Id}: a malha passa de {RibBlock - 1} nós ou de {PlateShellBlock - 1} elementos e fica com a numeração da malha.");
            }

            var solidShells = new List<int>();
            shells = SlabRegions(model, plate, shells, solidShells, notes);
            plateShells[plate.Id] = shells.Select(s => s.Id).ToList();
            if (solidShells.Count > 0)
            {
                plateSolid[plate.Id] = solidShells;
            }
            if (plate.Kind == PlateKind.Wall)
            {
                SupportWallBase(model, plate, tolerance, notes);
            }

            if (plate.FoundationModulus is { } soil)
            {
                HoldRaft(model, plate, shells, soil / 2, notes);
            }

            TendonLoads(model, plate, normal, tolerance, notes);

            foreach (var c in model.LoadCases)
            {
                foreach (var load in c.PlatePressures.Where(l => l.Plate == plate.Id))
                {
                    foreach (var shell in shells)
                    {
                        c.Add(new ShellPressure(shell, load.Value, load.Direction)
                        {
                            NodeValues = load.Gradient is null ? null : shell.Nodes.Select(n => load.At(n.Z)).ToArray(),
                        });
                    }
                }
            }

            LineLoadsOnShells(model, plate, shells, normal, lost);
        }
    }

    /// <summary>
    /// Carga em linha da placa em pontos iguais, no meio de trechos de até 1/4 do lado da malha: cada ponto leva a força do
    /// seu trecho, então a resultante e o momento da linha se mantêm, passe ou não a malha por ela. O ponto desce pela normal
    /// até o plano da placa (a parede pode estar na cota do piso acabado).
    /// </summary>
    private static IEnumerable<(LoadCase Case, Vector3 Point, double Force)> LinePoints(StructuralModel model, Plate plate, Vector3 normal)
    {
        foreach (var c in model.LoadCases)
        {
            foreach (var load in c.PlateLineLoads.Where(l => l.Plate == plate.Id && l.Value != 0).ToList())
            {
                var n = (int)Math.Clamp(Math.Ceiling(load.Length / (plate.MeshSize / 4)), 4, 400);
                for (var i = 0; i < n; i++)
                {
                    var p = load.Start + (load.End - load.Start) * ((i + 0.5) / n);
                    yield return (c, p - normal * Vector3.Dot(p - plate.Outline[0], normal), load.Value * load.Length / n);
                }
            }
        }
    }

    private static void LineLoadsOnShells(StructuralModel model, Plate plate, IReadOnlyList<ShellElement> shells, Vector3 normal, List<string> lost)
    {
        var left = new Dictionary<LoadCase, double>(ReferenceEqualityComparer.Instance);
        foreach (var (c, p, force) in LinePoints(model, plate, normal).ToList())
        {
            var shell = shells.FirstOrDefault(s => Contains(s, p, normal));
            if (shell is null)
            {
                left[c] = left.GetValueOrDefault(c) + Math.Abs(force);
            }
            else
            {
                c.Add(new ShellPointLoad(shell, p, new Vector3(0, 0, force)));
            }
        }

        LostLines(plate, left, lost);

        // Dentro do polígono convexo dos cantos (a tolerância pega o ponto sobre o lado comum).
        static bool Contains(ShellElement s, Vector3 p, Vector3 normal)
        {
            var corners = s.Nodes.Count > 4 ? s.Nodes.Take(s.Nodes.Count == 6 ? 3 : 4).ToList() : s.Nodes;
            var (positive, negative) = (false, false);
            for (var i = 0; i < corners.Count; i++)
            {
                var (a, b) = (corners[i], corners[(i + 1) % corners.Count]);
                var side = new Vector3(b.X - a.X, b.Y - a.Y, b.Z - a.Z);
                var d = Vector3.Dot(Vector3.Cross(side, p - new Vector3(a.X, a.Y, a.Z)), normal) / side.Length;
                positive |= d > 1e-6;
                negative |= d < -1e-6;
            }

            return !(positive && negative);
        }
    }

    /// <summary>
    /// Laje por faixas sem capa: cada ponto da linha vai para a faixa mais próxima. A favor da segurança: sem a capa, as
    /// juntas não repartem a carga com as faixas vizinhas.
    /// </summary>
    private static void LineLoadsOnStrips(StructuralModel model, Plate plate, IReadOnlyList<int> strips, List<string> lost)
    {
        var left = new Dictionary<LoadCase, double>(ReferenceEqualityComparer.Instance);
        foreach (var (c, p, force) in LinePoints(model, plate, PlaneGeometry.Normal(plate.Outline)).ToList())
        {
            var best = strips.Select(id =>
            {
                var m = model.GetMember(id);
                var a = new Vector3(m.Start.X, m.Start.Y, m.Start.Z);
                var axis = new Vector3(m.End.X, m.End.Y, m.End.Z) - a;
                var length = axis.Length;
                var x = Math.Clamp(Vector3.Dot(p - a, axis) / length, 0, length);
                return (Member: m, X: x, Distance: (a + axis * (x / length) - p).Length);
            }).OrderBy(s => s.Distance).FirstOrDefault();
            if (best.Member is not null && InsidePlate(plate, p, 1e-6))
            {
                c.Add(new MemberPointLoad(best.Member, LoadDirection.GlobalZ, force, best.X));
            }
            else
            {
                left[c] = left.GetValueOrDefault(c) + Math.Abs(force);
            }
        }

        LostLines(plate, left, lost);
    }

    private static void LostLines(Plate plate, Dictionary<LoadCase, double> left, List<string> lost) =>
        lost.AddRange(left.Select(x =>
            $"Caso \"{x.Key.Name}\", placa {plate.Id}: {x.Value:0.###} kN de carga em linha caem fora da laje ou numa abertura e ficaram fora da análise."));

    /// <summary>
    /// Laje apoiada sem continuidade (<see cref="Plate.Hinged"/>, ADR 0279): os nós dela sobre viga do plano ou sobre parede
    /// viram outros na mesma posição, ligados aos do apoio só pelas translações. O pilar sem viga continua engastado na laje
    /// (é a laje lisa). A laje presa numa linha só (balanço) fica contínua com a viga, e a vizinha também, no trecho dela.
    /// Roda depois do corte das barras, que não aceita dois nós no mesmo ponto.
    /// </summary>
    private static void HingeSlabs(StructuralModel model, Dictionary<int, IReadOnlyList<int>> plateShells,
        Dictionary<int, IReadOnlyList<int>> plateRibs, List<string> notes)
    {
        if (!model.Plates.Any(p => p.Hinged))
        {
            return;
        }

        var ribs = plateRibs.Values.SelectMany(x => x).ToHashSet();
        var members = model.Members.Where(m => !ribs.Contains(m.Id)).SelectMany(m => new[] { (m.Start.Id, Member: m), (m.End.Id, Member: m) }).ToLookup(x => x.Id, x => x.Member);
        var walls = model.Plates.Where(p => p.Kind == PlateKind.Wall).SelectMany(p => plateShells[p.Id]).SelectMany(id => model.GetShell(id).Nodes).Select(n => n.Id).ToHashSet();
        var supported = model.Supports.Select(s => s.Node.Id).ToHashSet();
        var slabs = model.Plates.Where(p => p.Kind == PlateKind.Slab).Select(p =>
        {
            var normal = PlaneGeometry.Normal(p.Outline);
            var shells = plateShells[p.Id].Select(model.GetShell).ToList();
            var nodes = shells.SelectMany(s => s.Nodes).DistinctBy(n => n.Id).ToList();
            var edge = nodes.Where(n => walls.Contains(n.Id) || members[n.Id].Any(m =>
                Math.Abs(Vector3.Dot(new Vector3(m.End.X - m.Start.X, m.End.Y - m.Start.Y, m.End.Z - m.Start.Z).Normalized(), normal)) < 0.1)).ToList();
            var held = edge.Concat(nodes.Where(n => supported.Contains(n.Id) || members[n.Id].Any())).Select(n => new Vector3(n.X, n.Y, n.Z)).ToList();
            var line = held.Count == 0 ? default : held.MaxBy(q => (q - held[0]).Length) - held[0];
            return (Plate: p, Shells: shells, Edge: edge, Cantilever: held.All(q => Vector3.Cross(q - held[0], line).Length <= 1e-3 * line.Length));
        }).ToList();

        // O momento do balanço precisa de quem o equilibre: a laje do outro lado da viga continua ligada ali.
        var fixedNodes = slabs.Where(s => s.Cantilever).SelectMany(s => s.Edge).Select(n => n.Id)
            .Concat(model.RigidBodies.SelectMany(b => b.Nodes.Skip(1)).Concat(model.EqualConstraints.SelectMany(e => e.Nodes.Skip(1))).Select(n => n.Id)).ToHashSet();
        var nextId = model.Nodes.Max(n => n.Id);
        // Uma igualdade por nó do apoio, com as cópias de todas as lajes que chegam nele.
        var ties = new Dictionary<Node, List<Node>>(ReferenceEqualityComparer.Instance);
        foreach (var (plate, shells, edge, cantilever) in slabs.Where(s => s.Plate.Hinged))
        {
            if (plateRibs.ContainsKey(plate.Id) || cantilever)
            {
                notes.Add(cantilever
                    ? $"Placa {plate.Id}: apoiada numa linha só (balanço), fica contínua com a viga, e a laje vizinha também nesse trecho."
                    : $"Placa {plate.Id}: a borda apoiada sem continuidade não vale na laje de nervuras em barras, que fica como estava.");
                continue;
            }

            var copies = new Dictionary<int, Node>();
            foreach (var n in edge.Where(n => !fixedNodes.Contains(n.Id)))
            {
                var copy = copies[n.Id] = model.AddNode(++nextId, n.X, n.Y, n.Z);
                if (!ties.TryGetValue(n, out var tied))
                {
                    ties[n] = tied = new List<Node> { n };
                }

                tied.Add(copy);
            }

            foreach (var s in shells)
            {
                s.Reconnect(copies);
            }
        }

        foreach (var (n, tied) in ties)
        {
            // Nó de diafragma: as cópias entram nele (a restrição encadeada não é aceita) e só o Uz vem do apoio.
            var floor = model.ExtendDiaphragm(n, tied.Skip(1));
            model.AddEqualConstraint($"laje apoiada no nó {n.Id}", new[] { !floor, !floor, true, false, false, false }, tied.ToArray());
        }
    }

    /// <summary>
    /// Malha de quadriláteros da placa de quatro cantos sem aberturas (issue #98), ou nulo quando ela não cabe:
    /// <list type="bullet">
    /// <item>retângulo: grade com linhas por todos os nós do modelo que estão dentro da placa ou sobre o contorno
    /// (pilares, nós das vigas de borda), que assim entram na malha;</item>
    /// <item>quadrilátero convexo qualquer: malha mapeada, só se não houver outro nó do modelo dentro dele ou sobre
    /// os lados além dos cantos (a malha mapeada não passa por pontos dados); senão fica a de triângulos.</item>
    /// </list>
    /// </summary>
    private static IReadOnlyList<ShellElement>? QuadMesh(StructuralModel model, Plate plate, PanelProperties properties, double tolerance)
    {
        var o = plate.Outline;
        if (o.Count != 4 || plate.Openings is { Count: > 0 })
        {
            return null;
        }

        var normal = PlaneGeometry.Normal(o);
        var u = (o[1] - o[0]).Normalized();
        var v = Vector3.Cross(normal, u);
        (double U, double V) To2D(Vector3 q) => (Vector3.Dot(q - o[0], u), Vector3.Dot(q - o[0], v));
        var corners = o.Select(To2D).ToArray();

        // Sentido de giro e distância com sinal de cada ponto a cada lado (positiva para dentro).
        double Cross(int i, (double U, double V) p)
        {
            var (a, b) = (corners[i], corners[(i + 1) % 4]);
            return (b.U - a.U) * (p.V - a.V) - (b.V - a.V) * (p.U - a.U);
        }

        var turn = Math.Sign(Cross(0, corners[2]));
        double Inward(int i, (double U, double V) p) => turn * Cross(i, p) / (o[(i + 1) % 4] - o[i]).Length;
        if (turn == 0 || Enumerable.Range(0, 4).Any(i => Inward(i, corners[(i + 2) % 4]) <= tolerance || Inward(i, corners[(i + 3) % 4]) <= tolerance))
        {
            return null; // não convexo ou degenerado
        }

        var inPlate = model.Nodes
            .Select(n => new Vector3(n.X, n.Y, n.Z))
            .Concat(MeetingPoints(model, plate, tolerance))
            .Where(p => Math.Abs(Vector3.Dot(p - o[0], normal)) <= tolerance && Enumerable.Range(0, 4).All(i => Inward(i, To2D(p)) >= -tolerance))
            .Concat(RegionCorners(plate, tolerance))
            .ToList();
        var rectangle = Enumerable.Range(0, 4).All(i =>
            Math.Abs(Vector3.Dot(o[(i + 1) % 4] - o[i], o[(i + 2) % 4] - o[(i + 1) % 4])) <= tolerance * (o[(i + 1) % 4] - o[i]).Length);
        if (rectangle)
        {
            return PanelMesher.Rectilinear(model, o, plate.MeshSize, properties, through: inPlate, tolerance: tolerance, refine: ColumnRefinement(model, plate, tolerance)).Shells;
        }

        return inPlate.All(p => o.Any(c => (c - p).Length <= tolerance))
            ? PanelMesher.QuadrilateralBySize(model, o[0], o[1], o[2], o[3], plate.MeshSize, properties, tolerance: tolerance).Shells
            : null;
    }

    /// <summary>
    /// Malha de quadriláteros da placa de contorno ortogonal (em L, T, U, com reentrâncias) e aberturas retangulares,
    /// todos os lados paralelos ou perpendiculares ao primeiro (<see cref="PanelMesher.Rectilinear"/>, ADR 00195). A
    /// grade passa pelos vértices e pelos nós do modelo dentro da placa ou sobre os lados. Nulo quando há lado
    /// inclinado: fica a malha de triângulos.
    /// </summary>
    private static IReadOnlyList<ShellElement>? OrthogonalMesh(StructuralModel model, Plate plate, PanelProperties properties, double tolerance)
    {
        var o = plate.Outline;
        var openings = plate.Openings ?? Array.Empty<IReadOnlyList<Vector3>>();
        var u = (o[1] - o[0]).Normalized();
        var normal = PlaneGeometry.Normal(o);
        var v = Vector3.Cross(normal, u);
        bool Orthogonal(IReadOnlyList<Vector3> polygon) => Enumerable.Range(0, polygon.Count).All(i =>
        {
            var side = polygon[(i + 1) % polygon.Count] - polygon[i];
            return Math.Abs(Vector3.Dot(side, u)) <= tolerance || Math.Abs(Vector3.Dot(side, v)) <= tolerance;
        });

        if (o.Count < 4 || !Orthogonal(o) || !openings.All(Orthogonal))
        {
            return null;
        }

        static bool OnSides(IReadOnlyList<Vector3> polygon, Vector3 p, double tolerance) => Enumerable.Range(0, polygon.Count).Any(i =>
        {
            var (a, b) = (polygon[i], polygon[(i + 1) % polygon.Count]);
            var ab = b - a;
            var t = Math.Clamp(Vector3.Dot(p - a, ab) / Vector3.Dot(ab, ab), 0, 1);
            return (a + ab * t - p).Length <= tolerance;
        });

        var through = model.Nodes
            .Select(n => new Vector3(n.X, n.Y, n.Z))
            .Concat(MeetingPoints(model, plate, tolerance))
            .Where(p => Math.Abs(Vector3.Dot(p - o[0], normal)) <= tolerance
                && (InsidePlate(plate, p, tolerance) || OnSides(o, p, tolerance) || openings.Any(h => OnSides(h, p, tolerance))))
            .Concat(RegionCorners(plate, tolerance))
            .ToList();
        return PanelMesher.Rectilinear(model, o, plate.MeshSize, properties, openings, through, tolerance, ColumnRefinement(model, plate, tolerance)).Shells;
    }

    /// <summary>
    /// Atrito do solo sob o radier: mola horizontal em cada nó livre da malha, pela área dele. A base de Winkler só tem a
    /// direção normal, e sem isto o prédio sobre o radier era um mecanismo.
    /// </summary>
    private static void HoldRaft(StructuralModel model, Plate plate, IReadOnlyList<ShellElement> shells, double modulus, List<string> notes)
    {
        var held = model.Supports.Select(s => s.Node.Id).ToHashSet();
        foreach (var g in shells.SelectMany(s => s.Nodes.Select(n => (Node: n, Area: s.Area / s.Nodes.Count))).GroupBy(x => x.Node.Id).Where(g => !held.Contains(g.Key)))
        {
            var k = modulus * g.Sum(x => x.Area);
            model.AddSupport(new Support(g.First().Node, new bool[6], [k, k, 0, 0, 0, 0]));
        }

        notes.Add(string.Create(System.Globalization.CultureInfo.GetCultureInfo("pt-BR"),
            $"Placa {plate.Id}: radier sobre o solo, {2 * modulus:0.##} kN/m³ na vertical (só empurra) e metade na horizontal."));
    }

    /// <summary>
    /// Parede apoiada na base (formato 17, ADR 0241): nos lados horizontais mais baixos do contorno, os nós da malha
    /// entre dois nós apoiados vizinhos com as mesmas restrições (sem molas nem eixos inclinados) recebem essas
    /// restrições, como a parede sobre a fundação entre os apoios lançados. Sem dois apoios assim, nada muda.
    /// </summary>
    private static void SupportWallBase(StructuralModel model, Plate plate, double tolerance, List<string> notes)
    {
        var o = plate.Outline;
        var bottom = o.Min(p => p.Z);
        var supports = model.Supports.ToDictionary(s => s.Node.Id);
        static bool Simple(Support s) => s.Axes is null && s.Springs.All(k => k == 0);
        var added = 0;
        for (var i = 0; i < o.Count; i++)
        {
            var (a, b) = (o[i], o[(i + 1) % o.Count]);
            if (Math.Abs(a.Z - bottom) > tolerance || Math.Abs(b.Z - bottom) > tolerance)
            {
                continue;
            }

            var ab = b - a;
            var length = ab.Length;
            var line = model.Nodes
                .Select(n => (Node: n, T: Vector3.Dot(new Vector3(n.X, n.Y, n.Z) - a, ab) / (length * length)))
                .Where(x => x.T >= -tolerance / length && x.T <= 1 + tolerance / length
                    && (a + ab * x.T - new Vector3(x.Node.X, x.Node.Y, x.Node.Z)).Length <= tolerance)
                .OrderBy(x => x.T)
                .ToList();
            var held = line.Select((x, k) => (k, Support: supports.GetValueOrDefault(x.Node.Id))).Where(x => x.Support is not null).ToList();
            for (var j = 0; j + 1 < held.Count; j++)
            {
                var (left, right) = (held[j].Support!, held[j + 1].Support!);
                if (!Simple(left) || !Simple(right) || !left.Fixes.SequenceEqual(right.Fixes))
                {
                    continue;
                }

                for (var k = held[j].k + 1; k < held[j + 1].k; k++)
                {
                    var support = model.AddSupport(new Support(line[k].Node, left.Fixes));
                    supports[support.Node.Id] = support;
                    added++;
                }
            }
        }

        if (added > 0)
        {
            notes.Add($"Parede {plate.Id}: {added} nós da malha na base apoiados como os apoios lançados nas pontas.");
        }
    }

    /// <summary>
    /// Espessuras de membrana e de flexão da casca pelo tipo de laje (ADR 0132, item 3). Nervurada bidirecional: a de
    /// membrana (e de peso) é o volume de concreto por área, mesa mais as nervuras das duas direções sem contar o
    /// cruzamento duas vezes; a de flexão é a da maciça com a inércia da seção T por metro, h_eq = ∛(12·I/s), como
    /// <c>SlabGeometry.EquivalentBendingThickness</c> no Reacao.Codes. Sem sistema, ou maciça: a espessura da placa.
    /// </summary>
    private static (double Membrane, double? Bending) SlabThickness(Plate plate, List<string> notes)
    {
        switch (plate.System)
        {
            case null or { IsSolid: true }:
                return (plate.Thickness, null);
            case { Type: SlabType.Ribbed, TwoWay: true, RibSpacing: { } s, RibWidth: { } bw, TotalHeight: { } h, Topping: { } hf }:
                var web = h - hf;
                var membrane = hf + web * (2 * bw * s - bw * bw) / (s * s);
                var (aFlange, aWeb) = (s * hf, bw * web);
                var y = (aFlange * hf / 2 + aWeb * (hf + web / 2)) / (aFlange + aWeb);
                var inertia = s * hf * hf * hf / 12 + aFlange * (y - hf / 2) * (y - hf / 2) + bw * web * web * web / 12 + aWeb * Math.Pow(hf + web / 2 - y, 2);
                return (membrane, Math.Cbrt(12 * inertia / s));
            default:
                return (plate.Thickness, null); // a nota sai em Ribs

        }
    }

    /// <summary>
    /// Fator da rigidez à torção da casca equivalente da nervurada bidirecional (<see cref="ShellModifiers.Twist"/>): a casca
    /// de espessura h_eq torceria como placa maciça, D_xy = G·h_eq³/12, mas a nervurada só tem a mesa e a torção das almas,
    /// D_xy = G·(h_f³/12 + J/(2·s)), com J da alma retangular abaixo da mesa (Timoshenko e Woinowsky-Krieger, Theory of
    /// Plates and Shells, 2ª ed., art. 86, 2H = C₁/b₁ + C₂/a₁; J pela tabela 10.7, caso 4, de Young e Budynas, Roark's
    /// Formulas for Stress and Strain, 7ª ed.). Nulo fora da nervurada bidirecional com os dados completos.
    /// </summary>
    internal static double? RibbedTwist(Plate plate)
    {
        if (plate.System is not { Type: SlabType.Ribbed, TwoWay: true, RibSpacing: { } s, RibWidth: { } bw, TotalHeight: { } h, Topping: { } hf }
            || !(bw < s && hf < h) || SlabThickness(plate, []).Bending is not { } heq)
        {
            return null;
        }

        var (a, b) = (Math.Max(h - hf, bw), Math.Min(h - hf, bw));
        var j = a * b * b * b * (1.0 / 3 - 0.21 * b / a * (1 - Math.Pow(b / a, 4) / 12));
        return Math.Min(1, (hf * hf * hf + 6 * j / s) / (heq * heq * heq));
    }

    /// <summary>
    /// Espessura de flexão com o fator de rigidez da placa (formato 33, NBR 6118 15.7.3): D ∝ t³, então t·∛f; nulo
    /// (a própria espessura) quando o fator é 1.
    /// </summary>
    private static double? Reduced(Plate plate, double bending) =>
        plate.StiffnessFactor < 1 ? bending * Math.Cbrt(plate.StiffnessFactor) : null;

    /// <summary>Primeiro número das barras e nós das nervuras de cada placa, dentro da faixa dela.</summary>
    private const int RibBlock = PlateShellBlock / 2;

    /// <summary>
    /// Nervuras e vigotas da laje unidirecional (ADR 0132, item 3): uma barra T no eixo de cada nervura, na direção
    /// principal (e na transversal, na treliçada 2D), a cada entre-eixo, com a primeira a meio entre-eixo do contorno.
    /// A capa vira casca fina de espessura igual à mesa. A barra fica no plano da casca com a inércia da seção T menos a
    /// da mesa, que a casca já tem (a flexão soma I_T), e com a área só da alma (a casca leva a mesa no esforço normal).
    /// As nervuras param nas aberturas, nas regiões maciças e nos capitéis. Os nós das pontas ficam no contorno, e a
    /// malha passa por eles; a divisão das barras nos nós da malha liga a grelha à casca. Nulo quando a placa não é
    /// unidirecional ou falta dado, com nota.
    /// </summary>
    private static IReadOnlyList<int>? Ribs(StructuralModel model, Plate plate, double tolerance, List<string> notes)
    {
        if (plate.System is not { } sys || !(sys.IsOneWay || (sys.Type == SlabType.Lattice && sys.TwoWay)))
        {
            return null;
        }

        var name = sys.Type + (sys.TwoWay ? " 2D" : "");
        var strips = sys.Type is SlabType.HollowCore or SlabType.SteelDeck;
        var missing = (strips
                ? new[] { ("a inércia por metro", sys.InertiaPerMeter), ("o peso", sys.SelfWeight) }
                : new[] { ("o entre-eixo", sys.RibSpacing), ("a largura da nervura", sys.RibWidth), ("a altura total", sys.TotalHeight), ("a capa", sys.Topping) })
            .Where(f => !(f.Item2 > 0)).Select(f => f.Item1).ToList();
        if (missing.Count > 0)
        {
            notes.Add($"Placa {plate.Id}: a laje {name} é calculada como maciça de {plate.Thickness:0.###} m; falta {string.Join(", ", missing)}.");
            return null;
        }

        double spacing;
        Section section;
        var ends = EndConnection.Rigid;
        if (strips)
        {
            // Faixa (40 cm no CYPECAD): retângulo com a inércia da faixa e a área que dá o peso do catálogo.
            spacing = sys.StripWidthIn(plate.Outline);
            // A faixa leva a inércia inteira: a capa em casca fica só com a membrana (ADR 00199).
            var inertia = sys.InertiaPerMeter!.Value * spacing;

            var height = Math.Cbrt(12 * inertia / spacing);
            var area = plate.Material.UnitWeight > 0 ? sys.SelfWeight!.Value * spacing / plate.Material.UnitWeight : spacing * height;
            var (ra, rb) = (Math.Max(spacing, height), Math.Min(spacing, height));
            var j = ra * rb * rb * rb * (1.0 / 3 - 0.21 * rb / ra * (1 - Math.Pow(rb / ra, 4) / 12));
            section = new Section($"faixa {spacing:0.##} m", area, inertia, height * spacing * spacing * spacing / 12, j, spacing * height * 5 / 6, spacing * height * 5 / 6);
            // Biapoiada (ADR 0132). Com capa, também sem torção nas pontas: o GJ da faixa prendia o giro da viga em que
            // se apoia e, com a cortante da capa, passava carga de uma faixa às vizinhas (ADR 00199). Sem capa, a torção
            // fica, senão nada segura o giro da faixa em torno do próprio eixo.
            ends = sys.Topping > 0 ? new EndConnection(Mx: 0, My: 0, Mz: 0) : EndConnection.Pinned;
        }
        else
        {
            var (s, bw, h, hf) = (sys.RibSpacing!.Value, sys.RibWidth!.Value, sys.TotalHeight!.Value, sys.Topping!.Value);
            if (!(bw < s && hf < h))
            {
                notes.Add($"Placa {plate.Id}: a laje {name} é calculada como maciça de {plate.Thickness:0.###} m; a nervura precisa ser mais estreita que o entre-eixo e a capa mais fina que a altura total.");
                return null;
            }

            var web = h - hf;
            var (aF, aW) = (s * hf, bw * web);
            var y = (aF * hf / 2 + aW * (hf + web / 2)) / (aF + aW);
            var inertiaT = s * hf * hf * hf / 12 + aF * (y - hf / 2) * (y - hf / 2) + bw * web * web * web / 12 + aW * Math.Pow(hf + web / 2 - y, 2);
            var (a, b) = (Math.Max(web, bw), Math.Min(web, bw));
            var torsion = a * b * b * b * (1.0 / 3 - 0.21 * b / a * (1 - Math.Pow(b / a, 4) / 12)); // retângulo da alma (Roark, tabela 10.7, caso 4)
            // Vigota biapoiada (ADR 00200): a capa fica só com a membrana, então a nervura leva a inércia T inteira; articulada
            // nas pontas, também sem torção, como a faixa da alveolar com capa.
            section = new Section($"nervura {bw:0.###}×{h:0.###}", aW, sys.PinnedRibs ? inertiaT : inertiaT - s * hf * hf * hf / 12, web * bw * bw * bw / 12, torsion, aW * 5 / 6, aW * 5 / 6);
            spacing = s;
            if (sys.PinnedRibs)
                ends = new EndConnection(Mx: 0, My: 0, Mz: 0);
        }

        var normal = PlaneGeometry.Normal(plate.Outline);
        var direction = sys.Direction ?? (plate.Outline[1] - plate.Outline[0]);
        var d = (direction - normal * Vector3.Dot(direction, normal)).Normalized();
        var holes = (plate.Openings ?? Array.Empty<IReadOnlyList<Vector3>>())
            .Concat((plate.Regions ?? Array.Empty<SlabRegion>()).Where(r => r.Kind != SlabRegionKind.Recess).Select(r => r.Outline)).ToList();
        var polygons = new[] { plate.Outline }.Concat(holes).ToList();
        bool Aligned(Vector3 a, Vector3 b, Vector3 axis) => Math.Abs(Vector3.Dot((b - a).Normalized(), axis)) is var c && (c < 1e-9 || c > 1 - 1e-9);
        if (!polygons.All(p => Enumerable.Range(0, p.Count).All(i => Aligned(p[i], p[(i + 1) % p.Count], d))))
        {
            notes.Add($"Placa {plate.Id}: a laje {name} é calculada como maciça de {plate.Thickness:0.###} m; a grelha pede contorno, aberturas e regiões com lados paralelos ou perpendiculares à direção das nervuras.");
            return null;
        }


        var origin = plate.Outline[0];
        var beams = strips
            ? model.Members.Where(m => m.Behavior == MemberBehavior.Frame)
                .Select(m => (A: new Vector3(m.Start.X, m.Start.Y, m.Start.Z), B: new Vector3(m.End.X, m.End.Y, m.End.Z)))
                .Where(b => Math.Abs(Vector3.Dot(b.A - origin, normal)) <= tolerance && Math.Abs(Vector3.Dot(b.B - origin, normal)) <= tolerance)
                .ToList()
            : [];
        var ids = new List<int>();
        var nextNode = plate.Id * PlateShellBlock + RibBlock;
        var nextMember = model.Members.Any(m => m.Id >= nextNode) ? model.Members.Max(m => m.Id) + 1 : nextNode;
        foreach (var along in sys.TwoWay ? new[] { d, Vector3.Cross(normal, d) } : new[] { d })
        {
            var across = Vector3.Cross(normal, along);
            double U(Vector3 p) => Vector3.Dot(p - origin, along);
            double V(Vector3 p) => Vector3.Dot(p - origin, across);
            var vs = plate.Outline.Select(V).ToList();
            for (var c = vs.Min() + spacing / 2; c < vs.Max() - tolerance; c += spacing)
            {
                // Cruzamentos da linha da nervura com os lados (regra semiaberta, para o vértice contar uma vez).
                var cuts = new List<double>();
                foreach (var p in polygons)
                {
                    for (var i = 0; i < p.Count; i++)
                    {
                        var (pa, pb) = (p[i], p[(i + 1) % p.Count]);
                        var (va, vb) = (V(pa), V(pb));
                        if ((va <= c && c < vb) || (vb <= c && c < va))
                        {
                            cuts.Add(U(pa) + (U(pb) - U(pa)) * (c - va) / (vb - va));
                        }
                    }
                }

                cuts.Sort();
                for (var k = 0; k + 1 < cuts.Count; k++)
                {
                    var (u0, u1) = (cuts[k], cuts[k + 1]);
                    var mid = origin + along * ((u0 + u1) / 2) + across * c;
                    if (u1 - u0 <= tolerance || !InsidePlate(plate, mid, tolerance) || holes.Any(r => InsidePlate(plate with { Outline = r, Openings = null }, mid, tolerance)))
                    {
                        continue;
                    }

                    Node At(double u)
                    {
                        var p = origin + along * u + across * c;
                        return model.Nodes.FirstOrDefault(n => (new Vector3(n.X, n.Y, n.Z) - p).Length <= tolerance) ?? model.AddNode(nextNode++, p.X, p.Y, p.Z);
                    }

                    // Faixas biapoiadas de viga a viga (ADR 00199): cortadas onde cruzam uma barra no plano da laje.
                    var stops = new List<double> { u0 };
                    if (strips)
                    {
                        stops.AddRange(beams.Select(b => (Ua: U(b.A), Va: V(b.A), Ub: U(b.B), Vb: V(b.B)))
                            .Where(b => Math.Abs(b.Va - b.Vb) > tolerance && Math.Min(b.Va, b.Vb) - tolerance <= c && c <= Math.Max(b.Va, b.Vb) + tolerance)
                            .Select(b => b.Ua + (b.Ub - b.Ua) * (c - b.Va) / (b.Vb - b.Va))
                            .Where(u => u > u0 + tolerance && u < u1 - tolerance)
                            .Order());
                    }

                    stops.Add(u1);
                    for (var q = 0; q + 1 < stops.Count; q++)
                    {
                        if (stops[q + 1] - stops[q] > tolerance)
                        {
                            // Fator de rigidez da laje (NBR 6118, 15.7.3) também nas nervuras da grelha; as faixas pré-fabricadas ficam inteiras.
                            var rib = model.AddMember(new Member(nextMember++, At(stops[q]), At(stops[q + 1]), section, plate.Material)
                            {
                                ConnectionAtStart = ends, ConnectionAtEnd = ends,
                                Modifiers = !strips && plate.StiffnessFactor < 1 ? StiffnessModifiers.Bending(plate.StiffnessFactor) : null,
                            });
                            ids.Add(rib.Id);
                        }
                    }
                }
            }
        }

        notes.Add(strips
            ? sys.Topping > 0
                ? $"Placa {plate.Id}: laje {name} como {ids.Count} faixas biapoiadas de {spacing:0.##} m, de viga a viga, e capa de {sys.Topping:0.###} m em casca só para o plano (diafragma); a flexão fica toda nas faixas."
                : $"Placa {plate.Id}: laje {name} como {ids.Count} faixas biapoiadas de {spacing:0.##} m, de viga a viga, sem capa."
            : $"Placa {plate.Id}: laje {name} como grelha de {ids.Count} nervuras T (entre-eixo {spacing:0.###} m) e capa de {sys.Topping:0.###} m em casca.");
        return ids;
    }

    /// <summary>
    /// Steel deck horizontal com capa: a força vertical de um nó dentro da laje vai para as faixas que cruzam a largura
    /// efetiva b_em centrada no nó, cada uma pela parte da largura que leva, como carga concentrada no ponto do nó. O vão e
    /// a distância ao apoio são os da faixa que passa sob o nó (biapoiada de viga a viga, ADR 00199). O alveolar fica
    /// com a carga onde está (sem regra de largura combinada). Nó sobre barra do plano ou com apoio fica como está.
    /// </summary>
    private static void SpreadDeckPointLoads(
        StructuralModel model, Dictionary<int, IReadOnlyList<int>> plateRibs, DeckLoadWidth width, double tolerance, List<string> notes)
    {
        foreach (var plate in model.Plates.Where(p => IsDeck(p) && plateRibs.ContainsKey(p.Id)))
        {
            var sys = plate.System!;
            var normal = PlaneGeometry.Normal(plate.Outline);
            if (Math.Abs(normal.Z) < 1 - 1e-9)
            {
                continue;
            }

            var origin = plate.Outline[0];
            var direction = sys.Direction ?? (plate.Outline[1] - plate.Outline[0]);
            var along = (direction - normal * Vector3.Dot(direction, normal)).Normalized();
            var across = Vector3.Cross(normal, along);
            static Vector3 P(Node n) => new(n.X, n.Y, n.Z);
            double U(Vector3 p) => Vector3.Dot(p - origin, along);
            double V(Vector3 p) => Vector3.Dot(p - origin, across);
            var (vMin, vMax) = (plate.Outline.Min(V), plate.Outline.Max(V));
            var spacing = sys.StripWidthIn(plate.Outline);
            var strips = plateRibs[plate.Id].Select(id => model.FindMember(id)!)
                .Select(m => (Member: m, C: V(P(m.Start)), U0: U(P(m.Start)), U1: U(P(m.End)))).ToList();
            var ribIds = plateRibs[plate.Id].ToHashSet();
            var onBeam = model.Members.Where(m => m.Behavior == MemberBehavior.Frame && !ribIds.Contains(m.Id)).ToList();
            bool OnMember(Vector3 p) => onBeam.Any(m =>
            {
                var (a, b) = (P(m.Start), P(m.End));
                var t = Math.Clamp(Vector3.Dot(p - a, b - a) / Vector3.Dot(b - a, b - a), 0, 1);
                return (a + (b - a) * t - p).Length <= tolerance;
            });

            var moved = 0;
            foreach (var c in model.LoadCases)
            {
                foreach (var load in c.NodalLoads.Where(l => l.Fz != 0).ToList())
                {
                    var p = P(load.Node);
                    if (Math.Abs(Vector3.Dot(p - origin, normal)) > tolerance || !InsidePlate(plate, p, tolerance)
                        || model.Supports.Any(s => s.Node.Id == load.Node.Id) || OnMember(p))
                    {
                        continue;
                    }

                    var (u, v) = (U(p), V(p));
                    bool Under((Member Member, double C, double U0, double U1) s) => u > s.U0 + tolerance && u < s.U1 - tolerance;
                    var own = strips.Where(Under).OrderBy(s => Math.Abs(s.C - v)).FirstOrDefault();
                    if (own.Member is null)
                    {
                        continue;
                    }

                    var span = own.U1 - own.U0;
                    var b = width(sys.Topping!.Value, Math.Min(u - own.U0, own.U1 - u), span, vMax - vMin);
                    var (lo, hi) = (v - b / 2, v + b / 2);
                    var shares = strips.Where(Under)
                        .Select(s => (Strip: s, Width: Math.Min(hi, Math.Min(s.C + spacing / 2, vMax)) - Math.Max(lo, Math.Max(s.C - spacing / 2, vMin))))
                        .Where(x => x.Width > tolerance).ToList();
                    if (shares.Count == 0)
                    {
                        continue;
                    }

                    var total = shares.Sum(x => x.Width);
                    foreach (var (s, w) in shares)
                    {
                        c.Add(new MemberPointLoad(s.Member, LoadDirection.GlobalZ, load.Fz * w / total, u - s.U0));
                    }

                    c.ReplaceNodalLoad(load, load with { Fz = 0 });
                    moved++;
                }
            }

            if (moved > 0)
            {
                notes.Add($"Placa {plate.Id}: {moved} carga(s) concentrada(s) repartida(s) pelas faixas na largura efetiva da norma (vale com armadura transversal de pelo menos 0,2% da capa).");
            }
        }

        static bool IsDeck(Plate p) => p.System is { Type: SlabType.SteelDeck, Topping: > 0 };
    }

    /// <summary>
    /// Cargas das faixas do alveolar e do steel deck sem capa, que não têm casca: a pressão da placa vira carga uniforme
    /// em cada faixa, vezes a largura que ela leva (até o meio das vizinhas; a primeira e a última, até o contorno).
    /// </summary>
    private static void StripLoads(StructuralModel model, Plate plate, IReadOnlyList<int> strips, List<string> notes)
    {
        var sys = plate.System!;
        var normal = PlaneGeometry.Normal(plate.Outline);
        var direction = sys.Direction ?? (plate.Outline[1] - plate.Outline[0]);
        var across = Vector3.Cross(normal, (direction - normal * Vector3.Dot(direction, normal)).Normalized());
        var origin = plate.Outline[0];
        double V(Node n) => Vector3.Dot(new Vector3(n.X, n.Y, n.Z) - origin, across);
        var vs = plate.Outline.Select(p => Vector3.Dot(p - origin, across)).ToList();
        // Cada faixa leva até o meio das vizinhas; a primeira e a última, até o contorno.
        var lines = strips.Select(id => V(model.GetMember(id).Start)).Distinct().Order().ToList();
        double Width(double c)
        {
            var i = lines.FindIndex(x => Math.Abs(x - c) <= 1e-9);
            var lower = i == 0 ? vs.Min() : (lines[i - 1] + c) / 2;
            var upper = i == lines.Count - 1 ? vs.Max() : (lines[i + 1] + c) / 2;
            return upper - lower;
        }

        var width = strips.ToDictionary(id => id, id => Width(V(model.GetMember(id).Start)));
        foreach (var c in model.LoadCases)
        {
            foreach (var load in c.PlatePressures.Where(l => l.Plate == plate.Id))
            {
                // Pressão normal: força ao longo da normal da placa (na horizontal, ±Z), decomposta nos eixos globais.
                var components = load.Direction switch
                {
                    ShellLoadDirection.GlobalX => new[] { (LoadDirection.GlobalX, 1.0) },
                    ShellLoadDirection.GlobalY => new[] { (LoadDirection.GlobalY, 1.0) },
                    ShellLoadDirection.GlobalZ => new[] { (LoadDirection.GlobalZ, 1.0) },
                    _ => new[] { (LoadDirection.GlobalX, normal.X), (LoadDirection.GlobalY, normal.Y), (LoadDirection.GlobalZ, normal.Z) },
                };
                foreach (var (dir, factor) in components.Where(c => Math.Abs(c.Item2) > 1e-12))
                {
                    foreach (var id in strips)
                    {
                        c.Add(new MemberUniformLoad(model.GetMember(id), dir, factor * load.At(plate.Outline[0].Z) * width[id]));
                    }
                }
            }
        }
    }

    /// <summary>
    /// Regiões da laje (ADR 0132): o elemento cujo centro cai numa região maciça ou num capitel fica com a espessura
    /// dela, cheia na flexão; o do rebaixo é deslocado na normal (<see cref="Recess"/>). A malha passa pelos cantos das
    /// regiões, e a região é tomada pelo centro do elemento.
    /// </summary>
    private static IReadOnlyList<ShellElement> SlabRegions(StructuralModel model, Plate plate, IReadOnlyList<ShellElement> shells, List<int> solidShells, List<string> notes)
    {
        var regions = plate.Regions ?? Array.Empty<SlabRegion>();
        var normal = PlaneGeometry.Normal(plate.Outline);
        var origin = plate.Outline[0];
        var u = (plate.Outline[1] - origin).Normalized();
        var v = Vector3.Cross(normal, u);
        (double, double) To2D(Vector3 q) => (Vector3.Dot(q - origin, u), Vector3.Dot(q - origin, v));
        (double, double) Center(ShellElement shell) =>
            To2D(shell.Nodes.Aggregate(Vector3.Zero, (a, n) => a + new Vector3(n.X, n.Y, n.Z)) * (1.0 / shell.Nodes.Count));

        var recesses = regions.Where(r => r.Kind == SlabRegionKind.Recess && r.Offset is not null).Select(r => (Region: r, Polygon: r.Outline.Select(To2D).ToArray())).ToList();
        if (recesses.Count > 0)
        {
            shells = Recess(model, plate, shells, recesses, Center, normal, notes);
        }

        var thick = regions.Where(r => r.Kind != SlabRegionKind.Recess && r.Thickness is not null).ToList();
        if (thick.Count == 0)
        {
            return shells;
        }

        var polygons = thick.Select(r => (Region: r, Polygon: r.Outline.Select(To2D).ToArray())).ToList();
        var result = new List<ShellElement>(shells.Count);
        var changed = 0;
        foreach (var shell in shells)
        {
            var center = Center(shell);
            // Capitel ganha da região maciça quando as duas cobrem o elemento.
            var hit = polygons.Where(p => PanelLoadDistribution.Inside(p.Polygon, center))
                .OrderByDescending(p => p.Region.Kind == SlabRegionKind.Drop).Select(p => p.Region).FirstOrDefault();
            if (hit is null)
            {
                result.Add(shell);
                continue;
            }

            model.RemoveShell(shell.Id);
            var t = hit.Thickness!.Value;
            // Maciça: trabalha como placa, sem o fator de torção nem o Poisson nulo da nervurada, só com o fator da laje.
            var solid = shell.WithThickness(t, Reduced(plate, t));
            var twisted = (solid.Modifiers ?? new ShellModifiers()) with { Twist = plate.TwistFactor, Ribbed = false, Direction = plate.TwistFactor < 1 ? plate.DesignAxes().X : null };
            solid = solid.WithModifiers(twisted == new ShellModifiers() ? null : twisted);

            result.Add(model.AddShell(solid));
            solidShells.Add(solid.Id);
            changed++;
        }

        notes.Add($"Placa {plate.Id}: {changed} elementos da malha nas regiões maciças e capitéis, com a espessura da região.");
        return result;
    }

    /// <summary>
    /// Rebaixo: os elementos com centro na região passam para nós novos, deslocados do rebaixo na normal da placa. O nó
    /// original que segue em uso (elemento de fora, barra, apoio, restrição) fica ligado ao novo por corpo rígido, o
    /// degrau da laje; o que só servia ao rebaixo sai do modelo.
    /// </summary>
    private static IReadOnlyList<ShellElement> Recess(StructuralModel model, Plate plate, IReadOnlyList<ShellElement> shells,
        IReadOnlyList<(SlabRegion Region, (double, double)[] Polygon)> recesses, Func<ShellElement, (double, double)> center, Vector3 normal, List<string> notes)
    {
        var result = new List<ShellElement>(shells.Count);
        var moved = new Dictionary<int, Node>();
        var nextId = model.Nodes.Max(n => n.Id);
        var count = 0;
        var inside = shells.Select(sh => (Shell: sh, Hit: recesses.FirstOrDefault(r => PanelLoadDistribution.Inside(r.Polygon, center(sh))).Region)).ToList();
        foreach (var (shell, hit) in inside)
        {
            if (hit is null)
            {
                result.Add(shell);
                continue;
            }

            var offset = normal * hit.Offset!.Value;
            var nodes = shell.Nodes.Select(n => moved.TryGetValue(n.Id, out var m) ? m : moved[n.Id] = model.AddNode(++nextId, n.X + offset.X, n.Y + offset.Y, n.Z + offset.Z)).ToList();
            model.RemoveShell(shell.Id);
            result.Add(model.AddShell(shell.WithId(shell.Id, nodes)));
            count++;
        }

        var mine = result.Select(sh => sh.Id).ToHashSet();
        var outside = inside.Where(p => p.Hit is null).SelectMany(p => p.Shell.Nodes).Select(n => n.Id)
            .Concat(model.Shells.Where(sh => !mine.Contains(sh.Id)).SelectMany(sh => sh.Nodes).Select(n => n.Id))
            .Concat(model.Members.SelectMany(m => new[] { m.Start.Id, m.End.Id }))
            .Concat(model.Supports.Select(sp => sp.Node.Id))
            .Concat(model.RigidBodies.SelectMany(b => b.Nodes).Concat(model.Diaphragms.SelectMany(d => d.Nodes)).Concat(model.EqualConstraints.SelectMany(e => e.Nodes)).Select(n => n.Id))
            .Concat(model.LoadCases.SelectMany(c => c.NodalLoads).Select(l => l.Node.Id))
            .ToHashSet();
        var steps = 0;
        foreach (var (id, node) in moved)
        {
            if (outside.Contains(id))
            {
                model.AddRigidBody($"rebaixo da placa {plate.Id}, nó {id}", model.GetNode(id), node);
                steps++;
            }
            else
            {
                model.RemoveNode(id);
            }
        }

        notes.Add($"Placa {plate.Id}: {count} elementos no rebaixo, deslocados na normal; {steps} nós ligados ao plano da laje por corpo rígido no degrau.");
        return result;
    }

    /// <summary>
    /// A malha da placa sai em quadriláteros com as linhas de refino junto aos pilares (contorno e aberturas com lados
    /// paralelos ou perpendiculares ao primeiro, laje e não parede). Senão, triângulos sem refino: a viga que chega ao
    /// pilar pode perder cortante com malha grossa, e a verificação deixa pendência.
    /// </summary>
    public static bool RefinesAtColumns(Plate plate, double tolerance = 1e-6)
    {
        var o = plate.Outline;
        if (plate.Kind == PlateKind.Wall || o.Count < 4)
        {
            return false;
        }

        var u = (o[1] - o[0]).Normalized();
        var v = Vector3.Cross(PlaneGeometry.Normal(o), u);
        bool Orthogonal(IReadOnlyList<Vector3> polygon) => Enumerable.Range(0, polygon.Count).All(i =>
        {
            var side = polygon[(i + 1) % polygon.Count] - polygon[i];
            return Math.Abs(Vector3.Dot(side, u)) <= tolerance || Math.Abs(Vector3.Dot(side, v)) <= tolerance;
        });
        return Orthogonal(o) && (plate.Openings ?? Array.Empty<IReadOnlyList<Vector3>>()).All(Orthogonal);
    }

    /// <summary>
    /// Linhas de refino da malha de quadriláteros de uma laje em volta de cada pilar (barra que sai do plano): a h/4,
    /// h/8, ... até 12,5 cm do pilar nos dois eixos da placa, somadas à grade regular sem mudá-la. Com a malha uniforme, a
    /// laje em volta do pilar leva a carga direto ao nó dele e a viga que chega ao pilar perde cortante: no teste de
    /// 12 x 12 m com vigas a cada 6 m, −43% com passo de 1 m e −12% com 0,5 m; com as linhas, menos de 5% de 0,25 a 2 m
    /// (SlabBeamShearMeshTests). O canto reentrante também refina, até 0,5 m. A malha de triângulos (contorno inclinado) não refina.
    /// </summary>
    private static IReadOnlyList<Vector3> ColumnRefinement(StructuralModel model, Plate plate, double tolerance, bool rings = false)
    {
        var points = new List<Vector3>();
        if (plate.Kind == PlateKind.Wall || plate.MeshSize <= 0 || plate.Outline.Count < 3)
        {
            return points;
        }

        var o = plate.Outline;
        var normal = PlaneGeometry.Normal(o);
        var u = (o[1] - o[0]).Normalized();
        var v = Vector3.Cross(normal, u);
        bool InPlane(Node n) => Math.Abs(Vector3.Dot(new Vector3(n.X, n.Y, n.Z) - o[0], normal)) <= tolerance;
        bool OnOutline(Node n) => Enumerable.Range(0, o.Count).Any(i =>
        {
            var (a, ab, p) = (o[i], o[(i + 1) % o.Count] - o[i], new Vector3(n.X, n.Y, n.Z));
            var t = Math.Clamp(Vector3.Dot(p - a, ab) / Vector3.Dot(ab, ab), 0, 1);
            return (a + ab * t - p).Length <= tolerance;
        });
        var columns = model.Members
            .SelectMany(m => new[] { (At: m.Start, Other: m.End), (At: m.End, Other: m.Start) })
            .Where(e => InPlane(e.At) && !InPlane(e.Other) && (InsidePlate(plate, new Vector3(e.At.X, e.At.Y, e.At.Z), tolerance) || OnOutline(e.At)))
            .Select(e => e.At)
            .DistinctBy(n => n.Id);
        // h/4, h/8, ... até 12,5 cm (pelo menos uma linha): a malha de 2 m ainda perdia 12% só com h/4.
        var steps = new List<double> { plate.MeshSize / 4 };
        while (steps[^1] / 2 >= 0.125 - 1e-9)
        {
            steps.Add(steps[^1] / 2);
        }

        if (rings)
        {
            // Nos triângulos, o próprio pilar: a malha põe os anéis em volta dele.
            return [.. columns.Select(n => new Vector3(n.X, n.Y, n.Z))];
        }

        foreach (var n in columns)
        {
            var p = new Vector3(n.X, n.Y, n.Z);
            foreach (var d in steps)
            {
                points.AddRange(new[] { p + u * d, p - u * d, p + v * d, p - v * d });
            }
        }

        // Canto reentrante (laje em L): com malha acima de 0,5 m, a meia malha até chegar a 0,5 m. Com cascas de 1 m, o negativo
        // da nervura na linha do canto saía 40 % abaixo do da malha de 0,25 m.
        for (var i = 0; i < o.Count; i++)
        {
            var (before, after) = ((o[i] - o[(i + o.Count - 1) % o.Count]).Normalized(), (o[(i + 1) % o.Count] - o[i]).Normalized());
            if (Vector3.Dot(Vector3.Cross(before, after), normal) > -0.1)
            {
                continue;
            }

            for (var d = plate.MeshSize; d > 0.5 + 1e-9;)
            {
                d /= 2;
                points.AddRange(new[] { o[i] + u * d, o[i] - u * d, o[i] + v * d, o[i] - v * d });
            }
        }

        return points;
    }

    /// <summary>
    /// Nós da malha de triângulos ao longo das vigas no plano da laje: a cada passo da malha e, perto de cada ponta, a meia
    /// malha, um quarto, ... até 12,5 cm, como os anéis dos pilares. Sem eles, a viga só se ligava aos nós que caíam perto
    /// dela e perdia carga junto ao pilar central (SlabBeamShearMeshTests).
    /// </summary>
    private static IEnumerable<Vector3> BeamLinePoints(StructuralModel model, Plate plate, double tolerance)
    {
        if (plate.Kind == PlateKind.Wall || plate.MeshSize <= 0)
        {
            yield break;
        }

        var o = plate.Outline;
        var normal = PlaneGeometry.Normal(o);
        static Vector3 P(Node n) => new(n.X, n.Y, n.Z);
        bool InPlane(Node n) => Math.Abs(Vector3.Dot(P(n) - o[0], normal)) <= tolerance;
        var near = new List<double> { plate.MeshSize / 2 };
        while (near[^1] / 2 >= 0.125 - 1e-9)
        {
            near.Add(near[^1] / 2);
        }

        foreach (var m in model.Members.Where(m => InPlane(m.Start) && InPlane(m.End)))
        {
            var (a, b) = (P(m.Start), P(m.End));
            var length = (b - a).Length;
            var parts = Math.Max(1, (int)Math.Ceiling(2 * length / plate.MeshSize - 1e-9));
            var stations = Enumerable.Range(1, parts - 1).Select(k => length * k / parts)
                .Concat(near.SelectMany(d => new[] { d, length - d }))
                .Where(x => x > tolerance && x < length - tolerance)
                .Order().ToList();
            var kept = new List<double>();
            foreach (var x in stations)
            {
                // Um nó só onde dois cairiam perto (a grade regular e o refino da ponta).
                if (kept.Count == 0 || x - kept[^1] > 0.35 * Math.Min(Math.Min(x, length - x), plate.MeshSize))
                {
                    kept.Add(x);
                }
            }

            foreach (var x in kept)
            {
                // Longe do contorno e das aberturas na escala do refino: colado neles, o Delaunay não fecha o contorno
                // (a viga de borda já tem os nós do contorno).
                var p = a + (b - a) * (x / length);
                if (InsidePlate(plate, p, tolerance) && ToEdges(plate, p) > 0.35 * Math.Min(Math.Min(x, length - x), plate.MeshSize))
                {
                    yield return p;
                }
            }
        }
    }

    /// <summary>
    /// Pontos da reta em que cada outra placa encontra o plano desta (parede sob a laje, laje no meio da parede, paredes em T):
    /// as pontas e os cruzamentos com os lados desta e, na reta inclinada em relação à grade ou nos triângulos, um ponto a cada
    /// passo da malha. Sem eles, a placa malhada primeiro não tinha nós no encontro e a outra ficava solta dela, sem aviso.
    /// </summary>
    private static IEnumerable<Vector3> MeetingPoints(StructuralModel model, Plate plate, double tolerance, bool triangles = false)
    {
        var o = plate.Outline;
        var normal = PlaneGeometry.Normal(o);
        var u = (o[1] - o[0]).Normalized();
        var sides = new[] { o }.Concat(plate.Openings ?? []).SelectMany(loop => loop.Select((p, i) => (A: p, B: loop[(i + 1) % loop.Count]))).ToList();
        foreach (var other in model.Plates.Where(p => p.Id != plate.Id && p.Outline.Count >= 3))
        {
            var heights = other.Outline.Select(p => Vector3.Dot(p - o[0], normal)).ToList();
            if (heights.All(h => Math.Abs(h) <= tolerance))
                continue; // no mesmo plano
            var met = other.Outline.Where((_, i) => Math.Abs(heights[i]) <= tolerance).ToList();
            for (var i = 0; i < heights.Count; i++)
            {
                var j = (i + 1) % heights.Count;
                if (Math.Min(heights[i], heights[j]) < -tolerance && Math.Max(heights[i], heights[j]) > tolerance)
                    met.Add(other.Outline[i] + (other.Outline[j] - other.Outline[i]) * (heights[i] / (heights[i] - heights[j])));
            }

            if (met.Count < 2)
                continue;
            var start = met[0];
            var far = met.MaxBy(p => (p - start).Length);
            start = met.MaxBy(p => (p - far).Length);
            var length = (far - start).Length;
            if (length <= tolerance)
                continue;
            var dir = (far - start) * (1 / length);
            var across = Vector3.Cross(normal, dir);
            var stops = new List<double> { 0, length };
            foreach (var (a, b) in sides)
            {
                var (da, db) = (Vector3.Dot(a - start, across), Vector3.Dot(b - start, across));
                if (Math.Abs(da - db) > tolerance && Math.Min(da, db) <= tolerance && Math.Max(da, db) >= -tolerance
                    && Vector3.Dot(a + (b - a) * (da / (da - db)) - start, dir) is var t && t > tolerance && t < length - tolerance)
                    stops.Add(t);
            }

            foreach (var t in stops)
                yield return start + dir * t;
            var along = Math.Abs(Vector3.Dot(dir, u));
            if (!triangles && (along < 1e-6 || along > 1 - 1e-12))
                continue;
            var parts = Math.Max(1, (int)Math.Ceiling(length / plate.MeshSize - 1e-9));
            for (var k = 1; k < parts; k++)
                if (start + dir * (length * k / parts) is var p && ToEdges(plate, p) > 0.35 * plate.MeshSize)
                    yield return p;
        }
    }

    private static double ToEdges(Plate plate, Vector3 p) =>
        new[] { plate.Outline }.Concat(plate.Openings ?? []).SelectMany(loop => loop.Select((a, i) => (A: a, B: loop[(i + 1) % loop.Count])))
            .Min(e =>
            {
                var ab = e.B - e.A;
                var t = Math.Clamp(Vector3.Dot(p - e.A, ab) / Vector3.Dot(ab, ab), 0, 1);
                return (e.A + ab * t - p).Length;
            });

    /// <summary>
    /// Cantos das regiões da laje dentro dela: a malha passa por eles (linhas da grade nos quadriláteros, nós nos
    /// triângulos), e a região de lados alinhados à grade fica com o contorno exato na malha.
    /// </summary>
    private static IEnumerable<Vector3> RegionCorners(Plate plate, double tolerance) =>
        (plate.Regions ?? Array.Empty<SlabRegion>()).SelectMany(r => r.Outline)
            .Concat((plate.Tendons ?? Array.Empty<SlabTendon>()).SelectMany(t => t.Path)) // o cabo só quebra nos pontos do traçado
            .Where(p => InsidePlate(plate, p, tolerance));

    /// <summary>
    /// Pós-tração da laje (formato 35, ADR 0259): cargas equivalentes de cada cabo nos nós da malha sobre os pontos do
    /// traçado, com a força depois das perdas imediatas (atrito, cravação e encurtamento elástico). As perdas
    /// progressivas ficam com o Concreto.
    /// </summary>
    private static void TendonLoads(StructuralModel model, Plate plate, Vector3 normal, double tolerance, List<string> notes)
    {
        foreach (var tendon in plate.Tendons ?? Array.Empty<SlabTendon>())
        {
            var what = $"Placa {plate.Id}, cabo \"{tendon.Name}\"";
            var errors = tendon.Validate($"Placa {plate.Id}").ToList();
            var loadCase = model.LoadCases.FirstOrDefault(c => c.Name == tendon.LoadCase);
            if (errors.Count > 0 || loadCase is null)
            {
                notes.Add(errors.Count > 0
                    ? $"{string.Join(" ", errors)} O cabo ficou fora do cálculo."
                    : $"{what}: o caso \"{tendon.LoadCase}\" não existe; o cabo ficou fora do cálculo.");
                continue;
            }

            var path = tendon.Path
                .Select(p => model.Nodes.MinBy(n => (new Vector3(n.X, n.Y, n.Z) - p).Length))
                .ToList();
            if (path.Select((n, i) => n is null || (new Vector3(n.X, n.Y, n.Z) - tendon.Path[i]).Length > Math.Max(tolerance, 1e-6)).Any(x => x))
            {
                notes.Add($"{what}: a malha não passou pelos pontos do traçado (fora da laje, em abertura ou no rebaixo); o cabo ficou fora do cálculo.");
                continue;
            }

            var slip = tendon.AnchorSlip;
            if (slip > 0 && tendon.Area is null)
            {
                notes.Add($"{what}: sem a área do cabo, a cravação da ancoragem ficou fora do cálculo.");
                slip = 0;
            }

            ShellTendonLoads.AddTo(loadCase, new ShellTendon(path!, normal, tendon.Eccentricities, tendon.JackingForce)
            {
                CurvatureFriction = tendon.Friction,
                Wobble = tendon.Wobble,
                OtherLosses = tendon.ElasticShortening,
                AnchorSlip = slip,
                AxialRigidity = (tendon.Area ?? 0) * tendon.Ep,
                BothEnds = tendon.BothEnds,
            });
        }
    }

    private static bool InsidePlate(Plate plate, Vector3 p, double tolerance)
    {
        var normal = PlaneGeometry.Normal(plate.Outline);
        var origin = plate.Outline[0];
        var u = (plate.Outline[1] - origin).Normalized();
        var v = Vector3.Cross(normal, u);
        (double, double) To2D(Vector3 q) => (Vector3.Dot(q - origin, u), Vector3.Dot(q - origin, v));
        var point = To2D(p);
        bool In(IReadOnlyList<Vector3> polygon) => PanelLoadDistribution.Inside(polygon.Select(To2D).ToArray(), point);
        return In(plate.Outline) && !(plate.Openings ?? Array.Empty<IReadOnlyList<Vector3>>()).Any(In);
    }

    private sealed record Surface(Plate Plate, Vector3 Normal, IReadOnlyList<Node> Nodes);

    private static List<Surface> Surfaces(StructuralModel model, Dictionary<int, IReadOnlyList<int>> plateShells) =>
        [.. model.Plates.Where(p => p.Kind != PlateKind.Wall && plateShells.GetValueOrDefault(p.Id) is { Count: > 0 })
            .Select(p => new Surface(p, PlaneGeometry.Normal(p.Outline), [.. plateShells[p.Id].SelectMany(id => model.GetShell(id).Nodes).Distinct()]))];

    /// <summary>
    /// Viga no plano da laje fora das linhas da malha (torta em planta, ou com a borda da laje na face dela): os nós da malha mais
    /// perto do eixo, um por fila, entram na barra com trecho rígido do nó ao eixo. Só nos trechos sem nó sobre o eixo por mais de um
    /// lado da malha. Sem isso a viga passava solta por baixo da laje.
    /// </summary>
    private static IEnumerable<(double T, Node Node, Vector3? Offset)> Links(Member m, Surface surface, IReadOnlyList<(double T, Node Node, Vector3? Offset)> cuts)
    {
        var (plate, normal, nodes) = surface;
        var (a, b, size) = (m.StartPoint, m.EndPoint, plate.MeshSize);
        var length = (b - a).Length;
        if (length <= size || new[] { a, b }.Any(p => Math.Abs(Vector3.Dot(p - plate.Outline[0], normal)) > PanelLoadDistribution.PlaneTolerance))
            yield break;
        var dir = (b - a).Normalized();
        var mine = nodes.ToHashSet();
        var stations = cuts.Where(c => mine.Contains(c.Node)).Select(c => c.T * length).ToList();
        if (mine.Contains(m.Start)) stations.Add(0);
        if (mine.Contains(m.End)) stations.Add(length);
        bool Loose(double x) => stations.Where(s => s >= x).DefaultIfEmpty(length).Min() - stations.Where(s => s <= x).DefaultIfEmpty(0).Max() > 1.05 * size;
        var near = nodes.Except([m.Start, m.End, .. cuts.Select(c => c.Node)]).Select(n => (Node: n, At: new Vector3(n.X, n.Y, n.Z) - a)).Select(x => (x.Node, x.At, X: Vector3.Dot(x.At, dir)))
            .Where(x => x.X > EdgeSnap && x.X < length - EdgeSnap).Select(x => (x.Node, x.X, Arm: dir * x.X - x.At)).Where(x => x.Arm.Length <= size / 2 && Loose(x.X))
            .OrderBy(x => x.Arm.Length).ThenBy(x => x.X).ToList();
        if (near.Count == 0)
            yield break;
        var half = EdgeSnap + HalfWidth(m, Vector3.Cross(normal, dir));
        // Um nó por fila; os da mesma linha da malha, quase paralela à viga, entram todos (malha refinada junto ao pilar).
        var taken = stations.Select(s => (X: s, Arm: Vector3.Zero)).ToList();
        foreach (var (node, x, arm) in near)
        {
            if (taken.Any(s => Math.Abs(s.X - x) < 0.4 * size && (arm - s.Arm).Length > 0.5 * Math.Abs(s.X - x)) || arm.Length > half && !InsidePlate(plate, a + dir * x, 0))
                continue;
            taken.Add((x, arm));
            yield return (x / length, node, arm);
        }
    }

    /// <summary>
    /// Divide as barras de pórtico nos nós que caem sobre o eixo (nós da malha das placas), como
    /// <see cref="PanelMesher.SplitMembersAtNodes"/>, mas repartindo as cargas das barras entre os trechos.
    /// </summary>
    /// <param name="joints">Nós viga–pilar com dimensão: trecho rígido e mola na ponta da viga (<see cref="BeamColumnJoints"/>).</param>
    /// <param name="atNodes">Divide nos nós do modelo que caem sobre a barra; falso = só no fim do trecho rígido.</param>
    private static void SplitMembers(StructuralModel model, Dictionary<int, IReadOnlyList<MemberPiece>> result, double tolerance, List<string> notes,
        IReadOnlyList<BeamColumnEnd> joints, bool atNodes, IReadOnlyList<Surface>? surfaces = null, IReadOnlySet<int>? ribs = null)
    {
        var (linked, reach) = (new List<int>(), 0.0);
        var loose = new List<(int Member, double Gap)>();
        var constrained = model.RigidBodies.SelectMany(b => b.Nodes).Concat(model.EqualConstraints.SelectMany(e => e.Nodes)).Concat(model.Diaphragms.SelectMany(d => d.Nodes))
            .Concat(model.Supports.Select(x => x.Node)).Select(n => n.Id).ToHashSet();
        var masters = new HashSet<int>();
        // Dois nós da mesma barra a menos de 2 mm: um segue o outro. O trecho entre eles daria rigidez 10⁹ vezes a dos vizinhos.
        bool Tie(Node one, Node other)
        {
            foreach (var (master, slave) in new[] { (one, other), (other, one) })
                if (!constrained.Contains(slave.Id) && !masters.Contains(slave.Id) && (!constrained.Contains(master.Id) || model.Supports.Any(x => x.Node.Id == master.Id) && !Bound(master)))
                {
                    model.AddRigidBody($"nós a menos de 2 mm, {master.Id} e {slave.Id}", master, slave);
                    constrained.Add(slave.Id);
                    masters.Add(master.Id);
                    return true;
                }

            return false;
        }

        bool Bound(Node n) => model.RigidBodies.Any(b => b.Nodes.Skip(1).Contains(n)) || model.EqualConstraints.Any(e => e.Nodes.Contains(n)) || model.Diaphragms.Any(d => d.Nodes.Contains(n));
        var jointOf = joints.ToDictionary(j => (j.MemberId, j.AtStart));
        var nodes = model.Nodes.ToList(); // sem os nós dos trechos rígidos, que são de uma barra só
        var nextNode = nodes.Count == 0 ? 1 : nodes.Max(n => n.Id) + 1;
        var nextId = model.Members.Count == 0 ? 1 : model.Members.Max(m => m.Id) + 1;
        foreach (var m in model.Members.OrderBy(m => m.Id).ToList())
        {
            var a = new Vector3(m.Start.X, m.Start.Y, m.Start.Z);
            var axis = new Vector3(m.End.X, m.End.Y, m.End.Z) - a;
            var length = axis.Length;
            if (length <= tolerance)
            {
                continue;
            }

            // Com trecho rígido, o eixo físico (StartPoint–EndPoint) pode não passar pela linha dos nós (pilar fora do eixo da
            // viga): o nó da malha sobre o eixo físico também corta a barra, sem trecho rígido nele. Sem isso a borda da laje
            // sob a viga ficava solta (casa com pilar 7,5 cm fora do eixo: flecha de 54 mm para 7 m, sem aviso).
            var (pa, pb) = (m.StartPoint, m.EndPoint);
            var physical = pb - pa;
            var offset = m.OffsetAtStart.Length > 0 || m.OffsetAtEnd.Length > 0;
            var cuts = new List<(double T, Node Node, Vector3? Offset)>();
            // A mesma folga do NO_SOBRE_BARRA da conferência (relativa ao comprimento): nó que ela acusa sobre a barra é
            // ligado a ela. Com só 10⁻⁶ m, a viga do IFC (Duplex) ficava solta de 16 nós da malha da laje na borda.
            var near = Math.Max(tolerance, 1e-6 * length + Validation.ModelValidator.GeometricTolerance);
            foreach (var n in atNodes ? nodes : [])
            {
                if (ReferenceEquals(n, m.Start) || ReferenceEquals(n, m.End))
                {
                    continue;
                }

                var p = new Vector3(n.X, n.Y, n.Z) - a;
                var t = Vector3.Dot(p, axis) / (length * length);
                if (t > near / length && t < 1 - near / length && (p - axis * t).Length <= near)
                {
                    cuts.Add((t, n, null));
                    continue;
                }

                if (offset && physical.Length > tolerance)
                {
                    var q = new Vector3(n.X, n.Y, n.Z) - pa;
                    var u = Vector3.Dot(q, physical) / Vector3.Dot(physical, physical);
                    if (u > near / length && u < 1 - near / length && (q - physical * u).Length <= near)
                        cuts.Add((u, n, Vector3.Zero));
                }
            }

            if (surfaces is not null && Carries(m) && ribs?.Contains(m.Id) != true && surfaces.SelectMany(x => Links(m, x, cuts)).ToList() is { Count: > 0 } links)
            {
                linked.Add(m.Id);
                reach = Math.Max(reach, links.Max(c => c.Offset!.Value.Length));
                cuts.AddRange(links);
            }
            else if (surfaces is not null && Carries(m) && ribs?.Contains(m.Id) != true && surfaces.Select(x => LooseEdge(m, x, cuts)).DefaultIfEmpty(0).Max() is > 0 and var gap)
                loose.Add((m.Id, gap));

            var (joint0, joint1) = (jointOf.GetValueOrDefault((m.Id, true)), jointOf.GetValueOrDefault((m.Id, false)));
            var rigid0 = model.Analysis.RigidJoints ? (joint0?.RigidLength ?? 0) / length : 0;
            var rigid1 = 1 - (model.Analysis.RigidJoints ? (joint1?.RigidLength ?? 0) / length : 0);
            foreach (var t in new[] { rigid0, rigid1 })
            {
                // Nó da malha a menos de 3 cm serve de fim do trecho rígido.
                if (t is > 0 and < 1 && !cuts.Any(c => Math.Abs(c.T - t) * length < 0.03))
                {
                    var p = a + axis * t;
                    cuts.Add((t, model.AddNode(nextNode++, p.X, p.Y, p.Z), null));
                }
            }

            EndConnection AtEnd(EndConnection own, BeamColumnEnd? joint) => model.Analysis.FlexibleWideColumns && joint is { WidthRatio: < 1 }
                ? own with { My = joint.Spring }
                : own;
            var (connection0, connection1) = (AtEnd(m.ConnectionAtStart, joint0), AtEnd(m.ConnectionAtEnd, joint1));
            if (cuts.Count == 0)
            {
                if (connection0 != m.ConnectionAtStart || connection1 != m.ConnectionAtEnd)
                    Replace(model, m, [(Copy(m, m.Id, m.Start, m.End, connection0, connection1, m.OffsetAtStart, m.OffsetAtEnd, m.Foundation), 0, 1)]);
                continue;
            }

            // Empenamento impedido: o fator de Vlasov da barra inteira (torque constante) vai para a torção de cada
            // trecho, e os trechos em série dão a mesma rigidez à torção da barra. Seção variável: cada trecho leva as
            // seções da barra nas pontas dele e as intermediárias que caem nele.
            var warping = m.Behavior == MemberBehavior.Frame && m.IsPrismatic ? Member.WarpingFactor(m, m.Length) : 1.0;
            var modifiers = warping == 1.0 ? m.Modifiers
                : (m.Modifiers ?? new StiffnessModifiers()) with { Torsion = (m.Modifiers?.Torsion ?? 1.0) * warping };
            var deformable = m.Length;
            cuts.Sort((x, y) => x.T.CompareTo(y.T));
            // Viga paralela à linha dos nós (trechos rígidos iguais): o nó da malha na linha dos nós e o da borda sob o eixo
            // físico caem no mesmo ponto da barra e dariam trecho de comprimento nulo. Fica o do eixo físico.
            cuts = cuts.Where(c => c.Offset is not null || !cuts.Any(o => o.Offset == Vector3.Zero && Math.Abs(o.T - c.T) * length <= near)).ToList();
            var stations = new List<(double T, Node Node, Vector3? Offset)> { (0.0, m.Start, null) };
            foreach (var cut in cuts)
            {
                bool Close(double t) => Math.Abs(cut.T - t) * length <= ShortPiece;
                var last = stations[^1];
                if ((Close(last.T) && Tie(last.Node, cut.Node)) || (Close(1) && Tie(m.End, cut.Node)))
                    continue;
                // Nó ligado por trecho rígido na mesma posição de outro que não pode segui-lo: fica fora, para não dar trecho nulo.
                if (cut.Offset is { Length: > 0 } && (Close(last.T) || Close(1)))
                    continue;
                stations.Add(cut);
            }

            stations.Add((1.0, m.End, null));
            Vector3 Offset(int i) => stations[i].Offset ?? m.OffsetAtStart * (1 - stations[i].T) + m.OffsetAtEnd * stations[i].T;
            var parts = new List<(Member Piece, double T0, double T1)>();
            for (var i = 0; i + 1 < stations.Count; i++)
            {
                var (t0, n0, _) = stations[i];
                var (t1, n1, _) = stations[i + 1];
                ElasticFoundation? foundation = null;
                if (m.Foundation is { } f)
                {
                    var k0 = f.At(t0);
                    var k1 = f.At(t1);
                    foundation = new ElasticFoundation(k0[1], k0[2], k0[0], k1[1], k1[2], k1[0]) { Contact = f.Contact };
                }

                var middle = (t0 + t1) / 2;
                var stiff = middle < rigid0 ? joint0!.RigidLength : middle > rigid1 ? joint1!.RigidLength : 0; // comprimento do trecho rígido
                var piece = Copy(m, i == 0 ? m.Id : nextId++, n0, n1,
                    i == 0 ? connection0 : EndConnection.Rigid,
                    i + 2 == stations.Count ? connection1 : EndConnection.Rigid,
                    Offset(i), Offset(i + 1), foundation,
                    m.WebOpeningsBetween(t0 * deformable, t1 * deformable, i + 2 == stations.Count), modifiers: stiff > 0 ? BeamColumnJoints.Stiffen(m.Modifiers, stiff) : null);
                if (!m.IsPrismatic || m.WarpingRestraint != WarpingRestraint.None)
                {
                    // A barra deformável é linear em t (trechos rígidos interpolados), então a posição nela é t·L.
                    var (x0, x1) = (t0 * deformable, t1 * deformable);
                    piece = new Member(piece.Id, n0, n1, m.SectionAt(x0), m.Material, m.Behavior)
                    {
                        RollAngle = piece.RollAngle,
                        ConnectionAtStart = piece.ConnectionAtStart,
                        ConnectionAtEnd = piece.ConnectionAtEnd,
                        OffsetAtStart = piece.OffsetAtStart,
                        OffsetAtEnd = piece.OffsetAtEnd,
                        SectionAtEnd = m.IsPrismatic ? null : m.SectionAt(x1),
                        SectionStations = m.IsPrismatic ? null : m.SectionStations?
                            .Where(st => st.Position > x0 && st.Position < x1).Select(st => st with { Position = st.Position - x0 }).ToList(),
                        InertiaVariation = m.InertiaVariation,
                        AxialLimit = m.AxialLimit,
                        Modifiers = stiff > 0 ? BeamColumnJoints.Stiffen(modifiers, stiff) : modifiers,
                        Foundation = foundation,
                        Design = m.Design,
                        Criterion = m.Criterion,
                        Placement = m.Placement,
                        WindExtraWidth = m.WindExtraWidth,
                        WebOpenings = m.WebOpeningsBetween(x0, x1, i + 2 == stations.Count),
                    };
                }

                parts.Add((piece, t0, t1));
            }

            Replace(model, m, parts);
            result[m.Id] = parts.Select(p => new MemberPiece(p.Piece.Id, p.T0, p.T1)).ToList();
        }

        if (linked.Count > 0)
            notes.Add(string.Create(System.Globalization.CultureInfo.GetCultureInfo("pt-BR"),
                $"Vigas fora das linhas da malha da laje, ligadas aos nós mais próximos por trechos rígidos de até {reach * 100:0.#} cm: {string.Join(", ", linked)}."));
        if (loose.Count > 0)
            notes.Add(string.Create(System.Globalization.CultureInfo.GetCultureInfo("pt-BR"),
                $"Borda de laje paralela à viga e afastada dela mais que a meia largura (até {loose.Max(x => x.Gap) * 100:0.#} cm do eixo), sem nó em comum: a borda fica solta e a carga dela não vai à viga. Leve a borda até o eixo da viga. Vigas: {string.Join(", ", loose.Select(x => x.Member))}."));
    }

    /// <summary>
    /// Borda de laje paralela à viga, no plano dela, do lado de fora da meia largura e a até <see cref="LooseReach"/> do eixo, ao
    /// longo de metade da viga ou mais, sem nó da malha na viga: distância do eixo à borda, m, ou 0. Desenho que deixou a borda
    /// na face de fora da viga ou no alinhamento da parede, em vez do eixo.
    /// </summary>
    private static double LooseEdge(Member m, Surface surface, IReadOnlyList<(double T, Node Node, Vector3? Offset)> cuts)
    {
        var (plate, normal, nodes) = surface;
        var (a, b) = (m.StartPoint, m.EndPoint);
        var length = (b - a).Length;
        if (new[] { a, b }.Any(p => Math.Abs(Vector3.Dot(p - plate.Outline[0], normal)) > PanelLoadDistribution.PlaneTolerance)
            || nodes.Contains(m.Start) || nodes.Contains(m.End) || cuts.Any(c => nodes.Contains(c.Node)))
            return 0;
        var dir = (b - a).Normalized();
        var side = Vector3.Cross(normal, dir);
        var half = EdgeSnap + HalfWidth(m, side);
        var worst = 0.0;
        for (var e = 0; e < plate.Outline.Count; e++)
        {
            var (p0, p1) = (plate.Outline[e], plate.Outline[(e + 1) % plate.Outline.Count]);
            if (Math.Abs(Vector3.Dot((p1 - p0).Normalized(), dir)) < 0.999)
                continue;
            var gap = Math.Abs(Vector3.Dot(p0 - a, side));
            var (t0, t1) = (Vector3.Dot(p0 - a, dir), Vector3.Dot(p1 - a, dir));
            var overlap = Math.Min(length, Math.Max(t0, t1)) - Math.Max(0, Math.Min(t0, t1));
            if (gap > half && gap <= LooseReach && overlap >= 0.5 * length)
                worst = Math.Max(worst, gap);
        }

        return worst;
    }

    /// <summary>Até onde a borda paralela conta como da viga (desenho na face ou na parede), m.</summary>
    private const double LooseReach = 0.5;

    /// <summary>
    /// Barra de pórtico lançada com até <see cref="ShortPiece"/> (nó de ponta de viga a 1 mm do pilar): rigidez 10⁹ vezes a
    /// das vizinhas, que tira a precisão da solução e dava mecanismo falso. Vira ligação rígida entre os dois nós, só no
    /// cálculo, quando um dos nós está livre de apoio e de outra restrição e a barra não tem carga; senão fica como está.
    /// </summary>
    private static void TieTinyMembers(StructuralModel model, Dictionary<int, IReadOnlyList<MemberPiece>> pieces, List<string> notes)
    {
        var constrained = model.RigidBodies.SelectMany(b => b.Nodes).Concat(model.EqualConstraints.SelectMany(e => e.Nodes)).Concat(model.Diaphragms.SelectMany(d => d.Nodes))
            .Concat(model.Supports.Select(x => x.Node)).Select(n => n.Id).ToHashSet();
        var loaded = model.LoadCases.SelectMany(c => c.UniformLoads.Select(l => l.Member.Id).Concat(c.DistributedLoads.Select(l => l.Member.Id))
            .Concat(c.PointLoads.Select(l => l.Member.Id)).Concat(c.TemperatureLoads.Select(l => l.Member.Id)).Concat(c.PointMoments.Select(l => l.Member.Id))
            .Concat(c.DistributedMoments.Select(l => l.Member.Id)).Concat(c.Elongations.Select(l => l.Member.Id))).ToHashSet();
        var tied = new List<int>();
        foreach (var m in model.Members.Where(m => m.Behavior == MemberBehavior.Frame && !loaded.Contains(m.Id)
            && (new Vector3(m.End.X, m.End.Y, m.End.Z) - new Vector3(m.Start.X, m.Start.Y, m.Start.Z)).Length is > 0 and <= ShortPiece).ToList())
        {
            var (master, slave) = !constrained.Contains(m.End.Id) ? (m.Start, m.End) : !constrained.Contains(m.Start.Id) ? (m.End, m.Start) : (null, null);
            if (master is null || slave is null)
                continue;
            model.RemoveMember(m.Id);
            model.AddRigidBody($"barra {m.Id} de milímetros, nós {master.Id} e {slave.Id}", master, slave);
            constrained.Add(slave.Id);
            pieces[m.Id] = [];
            tied.Add(m.Id);
        }

        if (tied.Count > 0)
            notes.Add($"Barras de até {ShortPiece * 1000:0} mm viraram ligação rígida entre os dois nós, só no cálculo: {string.Join(", ", tied)}.");
    }

    /// <summary>Comprimento até o qual um trecho de barra entre dois nós vira ligação rígida, m.</summary>
    private const double ShortPiece = 0.002;

    /// <summary>
    /// Barras coladas em eixos diferentes (seção composta por trechos rígidos) com menos de
    /// <see cref="ModelValidator.MinimumEccentricPieces"/> trechos no vão: o normal é constante em cada elemento e não
    /// acompanha o momento, e a flecha sai (1 + 1/n²) vezes a da seção composta com n trechos (Cook, Malkus e Plesha, 3ª ed.,
    /// p. 221). Cada trecho é dividido em partes iguais, com nós comuns a todas as barras dele, até o vão ter pelo menos 8.
    /// </summary>
    private static void SubdivideComposite(StructuralModel model, Dictionary<int, IReadOnlyList<MemberPiece>> pieces, List<string> notes, double tolerance)
    {
        var groups = ModelValidator.CoarseCompositePieces(model);
        if (groups.Count == 0)
        {
            return;
        }

        var divided = new List<int>();
        foreach (var (members, parts) in groups)
        {
            var geometry = members.ToDictionary(m => m.Id, m => (Start: At(m.Start), Length: (At(m.End) - At(m.Start)).Length));
            var owner = members.ToDictionary(m => m.Id, m => Owner(pieces, m.Id));
            foreach (var (id, list) in PanelMesher.SubdivideTogether(model, members, parts, tolerance))
            {
                Record(pieces, owner[id], geometry[id], id, list);
                divided.Add(owner[id].Original);
            }
        }

        if (divided.Count > 0)
        {
            notes.Add($"Barras coladas em eixos diferentes divididas no cálculo para ter ao menos {ModelValidator.MinimumEccentricPieces} trechos por vão, com nós comuns: {string.Join(", ", divided.Distinct().Order())}.");
        }
    }

    private static Vector3 At(Node n) => new(n.X, n.Y, n.Z);

    // Barra atual → barra do usuário e fração inicial e final nela.
    private static (int Original, double T0, double T1) Owner(Dictionary<int, IReadOnlyList<MemberPiece>> pieces, int id)
    {
        foreach (var (original, list) in pieces)
        {
            if (list.FirstOrDefault(p => p.MemberId == id) is { } p)
                return (original, p.Start, p.End);
        }

        return (id, 0, 1);
    }

    // Troca, nos trechos da barra do usuário, o trecho dividido pelas partes, com a fração de cada uma medida na barra do usuário.
    private static void Record(Dictionary<int, IReadOnlyList<MemberPiece>> pieces, (int Original, double T0, double T1) owner,
        (Vector3 Start, double Length) geometry, int id, IReadOnlyList<Member> parts)
    {
        var (original, t0, t1) = owner;
        double T(Node n) => t0 + (t1 - t0) * (At(n) - geometry.Start).Length / geometry.Length;
        var list = pieces.TryGetValue(original, out var existing) ? existing.ToList() : new List<MemberPiece> { new(original, 0, 1) };
        var index = list.FindIndex(p => p.MemberId == id);
        list.RemoveAt(index);
        list.InsertRange(index, parts.Select(m => new MemberPiece(m.Id, T(m.Start), T(m.End))));
        pieces[original] = list;
    }

    /// <summary>
    /// Divide cada barra em <paramref name="divisions"/> partes iguais e junta os trechos aos da divisão pelas placas:
    /// a fração de cada trecho novo é medida na barra do usuário.
    /// </summary>
    private static void Subdivide(StructuralModel model, int divisions, Dictionary<int, IReadOnlyList<MemberPiece>> pieces, double tolerance)
    {
        if (divisions <= 1)
        {
            return;
        }

        // Barra atual → (barra do usuário, fração inicial e final nela) e geometria antes da divisão.
        var owner = model.Members.ToDictionary(m => m.Id, m => (Original: m.Id, T0: 0.0, T1: 1.0));
        foreach (var (original, list) in pieces)
        {
            foreach (var p in list)
            {
                owner[p.MemberId] = (original, p.Start, p.End);
            }
        }

        static Vector3 At(Node n) => new(n.X, n.Y, n.Z);
        var geometry = model.Members.ToDictionary(m => m.Id, m => (Start: At(m.Start), Length: (At(m.End) - At(m.Start)).Length));

        // O trecho que a malha da laje já deixou no tamanho pedido fica como está: dividi-lo só aumenta o sistema.
        bool Fine(int id) => owner[id].T1 - owner[id].T0 <= 1.0 / divisions + 1e-9;
        foreach (var (id, parts) in PanelMesher.SubdivideMembers(model, divisions, tolerance, Fine))
        {
            var (original, t0, t1) = owner[id];
            var (a, length) = geometry[id];
            double T(Node n) => t0 + (t1 - t0) * (At(n) - a).Length / length;
            var list = pieces.TryGetValue(original, out var existing) ? existing.ToList() : new List<MemberPiece> { new(original, 0, 1) };
            var index = list.FindIndex(p => p.MemberId == id);
            list.RemoveAt(index);
            list.InsertRange(index, parts.Select(m => new MemberPiece(m.Id, T(m.Start), T(m.End))));
            pieces[original] = list;
        }
    }

    /// <summary>Troca a barra pelos trechos no modelo e nas cargas de todos os casos.</summary>
    private static void Replace(StructuralModel model, Member old, IReadOnlyList<(Member Piece, double T0, double T1)> parts)
    {
        model.RemoveMember(old.Id);
        foreach (var (piece, _, _) in parts)
        {
            model.AddMember(piece);
        }

        // Um caso não mexe no outro, e cada troca percorre as cargas do caso inteiro.
        Parallel.ForEach(model.LoadCases, c => c.ReplaceMember(old, parts));
    }

    private static Member Copy(
        Member m, int id, Node start, Node end, EndConnection atStart, EndConnection atEnd, Vector3 offsetAtStart, Vector3 offsetAtEnd,
        ElasticFoundation? foundation, IReadOnlyList<MemberWebOpening>? openings = null, double? roll = null,
        StiffnessModifiers? modifiers = null) =>
        new(id, start, end, m.Section, m.Material, m.Behavior)
        {
            RollAngle = roll ?? m.RollAngle,
            ConnectionAtStart = atStart,
            ConnectionAtEnd = atEnd,
            OffsetAtStart = offsetAtStart,
            OffsetAtEnd = offsetAtEnd,
            WarpingRestraint = m.WarpingRestraint,
            SectionAtEnd = m.SectionAtEnd,
            SectionStations = m.SectionStations,
            InertiaVariation = m.InertiaVariation,
            AxialLimit = m.AxialLimit,
            Modifiers = modifiers ?? m.Modifiers,
            Foundation = foundation,
            Design = m.Design,
            Criterion = m.Criterion,
            Placement = m.Placement,
            WindExtraWidth = m.WindExtraWidth,
            WebOpenings = openings ?? m.WebOpenings,
        };
}
