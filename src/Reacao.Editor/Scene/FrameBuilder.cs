using System.Globalization;

namespace Reacao.Editor.Scene;

/// <summary>
/// Projeta a cena com a câmera e monta o quadro (<see cref="Frame"/>). Desenho por pintor: faces ordenadas de trás
/// para a frente, com descarte das faces de costas. Serve ao controle Skia da tela e às figuras do memorial.
/// </summary>
public static class FrameBuilder
{
    /// <summary>Máximo de linhas da grade em cada direção.</summary>
    public const int MaxGridLines = 60;

    public static Frame Build(SceneModel scene, Camera camera, double width, double height, DisplayOptions? options = null)
    {
        options ??= new DisplayOptions();
        var body = new List<BodyPrim>();
        var axes = new List<(Vec2, Vec2, int)>();
        var light = (camera.EyeDirection + camera.Up * 0.6 - camera.Right * 0.4).Normalized();
        var range = options.Range;

        (Vec2 P, double D, bool V) Proj(Vec3 p) => camera.Project(p, width, height);

        bool InRange(Vec3 p) => range is null || range.Contains(p);

        foreach (var m in scene.Members)
        {
            var inRange = InRange(m.Start) && InRange(m.End);
            var a = Proj(m.Start);
            var b = Proj(m.End);
            if (!a.V || !b.V)
                continue;
            if (!inRange)
            {
                if (options.ShowGhosts)
                    body.Add(new LinePrim(a.P, b.P, LineKind.Ghost, m.Id, double.MaxValue));
                // Vista de um plano só (planta de um nível): a barra que atravessa ou toca o plano aparece cortada,
                // com o contorno da seção no ponto de corte (a base dos pilares na planta do nível 0).
                if (options.ShowProfiles && m.Outline is { } cut && range is { } r && r.Max - r.Min < ViewRange.Tolerance
                    && CutPoint(m, r) is { } at)
                {
                    var axis = (m.End - m.Start).Normalized();
                    AddCap(body, cut.Loops, m, at, FacesEye(axis, at, camera) ? axis : -axis, camera, light, Proj, q => m.LocalY * q.U + m.LocalZ * q.V);
                }

                continue;
            }

            axes.Add((a.P, b.P, m.Id));
            if (options.ShowProfiles && m.Outline is { } outline)
            {
                if (!options.GpuBodies)
                    AddPrism(body, m, outline, camera, light, Proj);
            }
            else
                body.Add(new LinePrim(a.P, b.P, m.TensionOnly ? LineKind.Tie : LineKind.Member, m.Id, (a.D + b.D) / 2));
        }

        // Com mapa de resultados, as cascas do modelo de análise (lajes já em malha) tomam o lugar das do documento.
        var map = options.Results?.Map ?? options.WindMap;
        foreach (var face in map?.Faces ?? [])
        {
            if (!face.Corners.All(InRange))
                continue;
            var pts = face.Corners.Select(Proj).ToArray();
            if (pts.All(p => p.V))
                body.Add(new MapFacePrim(pts.Select(p => p.P).ToArray(), map!.Color(face.Value), face.ShellId, pts.Average(p => p.D)));
        }

        foreach (var sh in map is null ? scene.Shells : [])
        {
            if (!sh.Corners.All(InRange))
                continue;
            var pts = sh.Corners.Select(Proj).ToArray();
            if (pts.Any(p => !p.V))
                continue;
            var n = Vec3.Cross(sh.Corners[1] - sh.Corners[0], sh.Corners[2] - sh.Corners[0]).Normalized();
            body.Add(new FacePrim(pts.Select(p => p.P).ToArray(), Shade(n, light), FaceKind.Shell, sh.Id, pts.Average(p => p.D)));
        }

        foreach (var sf in map is null ? scene.SolidFaces : [])
        {
            if (!sf.Corners.All(InRange))
                continue;
            var pts = sf.Corners.Select(Proj).ToArray();
            if (pts.Any(p => !p.V))
                continue;
            var n = Vec3.Cross(sf.Corners[1] - sf.Corners[0], sf.Corners[2] - sf.Corners[0]).Normalized();
            body.Add(new FacePrim(pts.Select(p => p.P).ToArray(), Shade(n, light), FaceKind.Solid, sf.SolidId, pts.Average(p => p.D)));
        }

        foreach (var plate in options.ShowProfiles && !options.GpuBodies && map is null ? scene.Plates : [])
        {
            if (plate.Drawing is not { } slab || !plate.Corners.All(InRange))
                continue;
            foreach (var face in slab.Faces)
            {
                var pts = face.Select(Proj).ToArray();
                var n = Vec3.Cross(face[1] - face[0], face[2] - face[0]).Normalized();
                if (pts.All(p => p.V))
                    body.Add(new FacePrim(pts.Select(p => p.P).ToArray(), Shade(n, light), FaceKind.Slab, plate.Id, pts.Average(p => p.D)) { Concrete = true });
            }
        }

        foreach (var (ff, kind) in scene.FoundationFaces.Select(f => (f, FaceKind.Foundation)).Concat(scene.StairFaces.Select(f => (f, FaceKind.Stair))))
        {
            if (!ff.Corners.Any(InRange))
                continue;
            var pts = ff.Corners.Select(Proj).ToArray();
            if (pts.Any(p => !p.V))
                continue;
            var n = Vec3.Cross(ff.Corners[1] - ff.Corners[0], ff.Corners[2] - ff.Corners[0]).Normalized();
            body.Add(new FacePrim(pts.Select(p => p.P).ToArray(), Shade(n, light), kind, ff.SolidId, pts.Average(p => p.D)) { Concrete = true });
        }

        // Pintor: o mais distante primeiro; os fantasmas (profundidade máxima) vão para o fundo.
        body.Sort((x, y) => y.Depth.CompareTo(x.Depth));

        var nodes = new List<NodePrim>(scene.Nodes.Count);
        var labels = new List<LabelPrim>();
        foreach (var n in scene.Nodes)
        {
            var p = Proj(n.Position);
            if (!p.V || !options.ShowNodes)
                continue;
            var inRange = InRange(n.Position);
            nodes.Add(new NodePrim(p.P, n.Id, inRange));
            if (options.ShowNodeNumbers && inRange)
                labels.Add(new LabelPrim(p.P, n.Id.ToString(CultureInfo.InvariantCulture)));
        }

        // Ligações: um símbolo em cima de cada nó com barras (tela de 07/12): semirrígido vence rotulado, que vence
        // engastado, como no grupo do nó no painel Projeto. MemberId é a primeira barra que define o símbolo.
        var joints = new List<JointPrim>();
        if (options.ShowJoints)
        {
            var atNode = new Dictionary<int, (Vec3 At, Editing.JointKind Kind, int Member)>();
            void Add(int node, Vec3 at, Editing.JointKind kind, int member)
            {
                if (!atNode.TryGetValue(node, out var cur) || kind > cur.Kind)
                    atNode[node] = (at, kind, member);
            }

            foreach (var m in scene.Members)
            {
                if (InRange(m.Start))
                    Add(m.StartNode, m.Start, m.JointAtStart, m.Id);
                if (InRange(m.End))
                    Add(m.EndNode, m.End, m.JointAtEnd, m.Id);
            }

            foreach (var (node, j) in atNode)
            {
                var p = Proj(j.At);
                if (p.V)
                    joints.Add(new JointPrim(p.P, j.Kind, j.Member, node));
            }
        }

        // Eixos estruturais na cota do plano da grade (planta) ou na mais baixa do modelo; esticados 1 m nas pontas.
        var axesPrims = new List<GridAxisPrim>();
        var crossings = new List<(Vec2, Vec3)>();
        if (scene.GridAxes.Count > 0)
        {
            var z = options.GridPlane is { } gp && Math.Abs(gp.Normal.Z) > 0.99 ? gp.Origin.Z : scene.Bounds.IsEmpty ? 0 : scene.Bounds.Min.Z;
            foreach (var a in scene.GridAxes)
            {
                var s = new Vec3(a.StartX, a.StartY, z);
                var e = new Vec3(a.EndX, a.EndY, z);
                var pa = Proj(s);
                var pb = Proj(e);
                if (pa.V && pb.V && (pb.P - pa.P).Length > 4)
                    axesPrims.Add(new GridAxisPrim(pa.P, pb.P, a.Name));
            }

            for (var i = 0; i < scene.GridAxes.Count; i++)
            for (var j = i + 1; j < scene.GridAxes.Count; j++)
            {
                if (Cross(scene.GridAxes[i], scene.GridAxes[j]) is { } c)
                {
                    var w = new Vec3(c.X, c.Y, z);
                    var p = Proj(w);
                    if (p.V)
                        crossings.Add((p.P, w));
                }
            }
        }

        // Níveis nas vistas de lado (elevação e corte): linha na cota, esticada 1 m além do modelo, com o nome.
        var levels = new List<LevelPrim>();
        if (scene.Levels.Count > 0 && options.GridPlane is { } side && Math.Abs(side.Normal.Z) < 0.01 && !scene.Bounds.IsEmpty)
        {
            var along = side.AxisA;
            double lo = double.MaxValue, hi = double.MinValue;
            foreach (var c in new[] { scene.Bounds.Min, scene.Bounds.Max })
            {
                lo = Math.Min(lo, Vec3.Dot(c, along));
                hi = Math.Max(hi, Vec3.Dot(c, along));
            }

            var origin = side.Origin - along * Vec3.Dot(side.Origin, along);
            foreach (var lv in scene.Levels)
            {
                var a = Proj(origin + along * (lo - 1) + new Vec3(0, 0, lv.Elevation - origin.Z));
                var b = Proj(origin + along * (hi + 1) + new Vec3(0, 0, lv.Elevation - origin.Z));
                if (a.V && b.V)
                    levels.Add(new LevelPrim(a.P, b.P, lv.Name, lv.Elevation));
            }
        }

        var (spans, forces) = PanelArrows(scene, Proj);
        var marks = SectionMarkPrims(scene, options, p => { var q = Proj(p); return (q.P, q.V); });

        var supports = new List<SupportPrim>();
        if (options.ShowSupports)
        {
            var scale = camera.Scale(height);
            foreach (var s in scene.Supports)
            {
                if (!InRange(s.Position))
                    continue;
                var p = Proj(s.Position);
                var q = Proj(s.Position - Vec3.UnitZ);
                if (!p.V || !q.V)
                    continue;
                var d = q.P - p.P;
                // Z quase de frente para o olho (planta): símbolo sem direção.
                var down = d.Length < 0.3 * scale ? new Vec2(0, 0) : d * (1 / d.Length);
                supports.Add(new SupportPrim(p.P, s.Kind, down, s.NodeId));
            }
        }

        var (beamLabels, columnLabels) = options.ShowPieceNames && range is not null ? PieceLabels(scene, camera, range, height, Proj) : ([], []);
        var drawn = scene.Plates.Where(p => p.Drawing is not null && p.Corners.All(InRange)).ToList();

        var arrows = new List<ArrowPrim>();
        var loadLines = new List<(Vec2, Vec2)>();
        var loadLabels = new List<LoadLabelPrim>();
        if (options.ShowLoads)
            BuildLoads(scene, camera, width, height, InRange, arrows, loadLines, loadLabels);

        var result = options.Results is { } overlay ? BuildResults(overlay, camera, width, height, InRange, options.DiagramMembers) : default;

        var (grid, step) = options.ShowGrid ? BuildGrid(scene, camera, width, height, options) : ([], 0);

        return new Frame
        {
            Width = width,
            Height = height,
            Options = options,
            MemberColors = options.MemberColorOverride ?? (options.ShowLayerColors ? scene.MemberColors : new Dictionary<int, uint>()),
            Grid = grid,
            Body = body,
            Nodes = nodes,
            Joints = joints,
            GridAxes = axesPrims,
            Levels = levels,
            SectionMarks = marks,
            Underlay = UnderlayLines(options, camera, width, height),
            UnderlayTexts = UnderlayTexts(options, camera, width, height),
            UnderlayFaces = UnderlayFaces(options, camera, width, height),
            AxisCrossings = crossings,
            Supports = supports,
            Labels = labels,
            BeamLabels = beamLabels,
            ColumnLabels = columnLabels,
            PlateSpans = drawn.SelectMany(p => SpanArrows(p, Proj)).ToList(),
            PlateTendons = drawn.SelectMany(p => p.Drawing!.Tendons).Select(t => t.Select(Proj).ToList())
                .Where(t => t.All(q => q.V)).Select(t => t.Select(q => q.P).ToArray()).ToList(),
            MemberAxes = axes,
            GridStep = step,
            Arrows = arrows,
            LoadLines = loadLines,
            LoadLabels = loadLabels,
            Panels = scene.Panels
                .Select(p => (Pts: p.Corners.Select(c => camera.Project(c, width, height)).ToList(), p))
                .Where(x => x.Pts.All(s => s.Visible))
                .Select(x => (x.Pts.Select(s => s.Screen).ToArray(), x.p.Id, x.p.Load)).ToList(),
            Plates = scene.Plates
                .Select(p => (Pts: p.Corners.Select(c => camera.Project(c, width, height)).ToList(), p))
                .Where(x => x.Pts.All(s => s.Visible) && x.p.Corners.All(InRange))
                .Select(x => (x.Pts.Select(s => s.Screen).ToArray(), x.p.Id, x.p.Load, x.p.Thickness,
                    x.p.Openings.Select(o => o.Select(c => camera.Project(c, width, height).Screen).ToArray()).ToArray())).ToList(),
            Stairs = StairsInPlan(scene, range, camera, Proj),
            PlateMesh = options.PlateMesh.Select(e => e.Select(c => camera.Project(c, width, height)).ToList())
                .Where(e => e.All(s => s.Visible)).Select(e => e.Select(s => s.Screen).ToArray()).ToList(),
            PanelSpans = spans,
            PanelForces = options.ShowLoads ? forces : [],
            DeformedLines = result.Deformed ?? [],
            DeformedTraces = result.Traces ?? [],
            DeformedMax = result.MaxDisplacement,
            Map = map,
            DiagramFills = result.Fills ?? [],
            DiagramLines = result.Lines ?? [],
            ReactionArrows = result.Arrows ?? [],
            ResultLabels = result.Labels ?? [],
        };
    }

    // Só na planta (de uma cota ou de todas): no 3D e nas elevações a escada aparece com os degraus.
    private static List<StairPrim> StairsInPlan(SceneModel scene, ViewRange? range, Camera camera, Func<Vec3, (Vec2 P, double D, bool V)> proj)
    {
        if (Math.Abs(camera.EyeDirection.Z) < 0.999 || scene.Stairs.Count == 0 || range is not null && Math.Abs(range.Normal.Z) < 0.999)
            return [];
        var z = range is null ? 0 : (range.Min + range.Max) / 2 * Math.Sign(range.Normal.Z);
        var list = new List<StairPrim>();
        foreach (var run in range is null ? scene.Stairs : StairSymbol.InPlan(scene.Stairs, z, scene.Levels.Where(l => l.Elevation > z + 2).Select(l => (double?)l.Elevation).Min()))
        {
            var s = StairSymbol.Of(run);
            var points = s.Outline.Concat(s.Lines.SelectMany(l => new[] { l.A, l.B })).Append(s.From).Append(s.To).Select(proj).ToList();
            if (!points.All(p => p.V))
                continue;
            Vec2 P(Vec3 w) => proj(w).P;
            list.Add(new StairPrim(run.Id, s.Outline.Select(P).ToArray(), s.Lines.Select(l => (P(l.A), P(l.B))).ToList(), P(s.From), P(s.To),
                string.Create(CultureInfo.GetCultureInfo("pt-BR"), $"E{run.Id}  {run.Risers} × {run.Riser * 100:0.#} / {run.Tread * 100:0.#}")));
        }

        return list;
    }

    /// <summary>Setas do sentido da laje no centro dela: 15 % da menor largura para cada lado, até 0,6 m.</summary>
    private static IEnumerable<(Vec2 A, Vec2 B, int Id)> SpanArrows(ScenePlate plate, Func<Vec3, (Vec2 P, double D, bool V)> proj)
    {
        var center = plate.Corners.Aggregate(Vec3.Zero, (a, b) => a + b) / plate.Corners.Count;
        double Size(Vec3 d) => plate.Corners.Max(c => Vec3.Dot(c, d)) - plate.Corners.Min(c => Vec3.Dot(c, d));
        var directions = plate.Drawing!.Directions;
        var half = Math.Min(0.6, 0.15 * Math.Min(Size(directions[0]), Size(Vec3.Cross(plate.Drawing.Up, directions[0]))));
        foreach (var d in directions)
        {
            var (a, b) = (proj(center - d * half), proj(center + d * half));
            if (a.V && b.V)
                yield return (a.P, b.P, plate.Id);
        }
    }

    /// <summary>
    /// Nomes na planta de um nível: vigas inteiras no plano e pilares que o tocam ou atravessam (um por posição, com o
    /// lance de baixo na frente). Os trechos seguidos da mesma viga, com a mesma seção e carga e sem pilar no meio, levam
    /// um nome só.
    /// </summary>
    private static (List<BeamLabelPrim> Beams, List<ColumnLabelPrim> Columns) PieceLabels(SceneModel scene, Camera camera, ViewRange range, double height,
        Func<Vec3, (Vec2 P, double D, bool V)> proj)
    {
        var plane = ViewRange.At(range.Normal, (range.Min + range.Max) / 2);
        bool Vertical(SceneMember m) => Math.Abs((m.End - m.Start).Normalized().Z) > 0.98;
        var columns = new Dictionary<int, (SceneMember Member, ColumnLabelPrim Label)>();
        foreach (var m in scene.Members.Where(m => m.Label is not null && Vertical(m)))
        {
            if (CutPoint(m, plane) is not { } at)
                continue;
            var node = plane.Contains(m.Start) ? m.StartNode : plane.Contains(m.End) ? m.EndNode : -m.Id;
            if (columns.TryGetValue(node, out var other) && Math.Min(other.Member.Start.Z, other.Member.End.Z) <= Math.Min(m.Start.Z, m.End.Z))
                continue;
            var outline = (m.Outline?.BoxLoops[0].Points ?? [(0, 0)]).Select(q => proj(at + m.LocalY * q.U + m.LocalZ * q.V)).ToArray();
            if (outline.All(p => p.V))
                columns[node] = (m, new ColumnLabelPrim(m.Id, outline.Select(p => p.P).ToArray(), m.Label!, scene.ColumnStates.GetValueOrDefault(node)));
        }

        var beams = new List<BeamLabelPrim>();
        var runs = scene.Members.Where(m => m.Label is not null && !Vertical(m) && range.Contains(m.Start) && range.Contains(m.End))
            .GroupBy(m => (m.Label, m.SectionName, m.LineLoad));
        foreach (var same in runs)
        {
            var left = same.ToList();
            while (left.Count > 0)
            {
                // Cresce o trecho pelas pontas enquanto a barra vizinha segue alinhada e não há pilar no nó.
                var first = left[0];
                left.RemoveAt(0);
                var axis = (first.End - first.Start).Normalized();
                var (from, to, start, end) = (first.StartNode, first.EndNode, first.SolidStart ?? first.Start, first.SolidEnd ?? first.End);
                for (var grew = true; grew;)
                {
                    grew = false;
                    foreach (var m in left)
                    {
                        if (Math.Abs(Vec3.Dot((m.End - m.Start).Normalized(), axis)) < 0.9999)
                            continue;
                        var forward = Vec3.Dot(m.End - m.Start, axis) > 0;
                        var (n0, n1) = forward ? (m.StartNode, m.EndNode) : (m.EndNode, m.StartNode);
                        var (p0, p1) = forward ? (m.SolidStart ?? m.Start, m.SolidEnd ?? m.End) : (m.SolidEnd ?? m.End, m.SolidStart ?? m.Start);
                        if (n0 == to && !columns.ContainsKey(to))
                            (to, end) = (n1, p1);
                        else if (n1 == from && !columns.ContainsKey(from))
                            (from, start) = (n0, p0);
                        else
                            continue;
                        left.Remove(m);
                        grew = true;
                        break;
                    }
                }

                var (a, b) = (proj(start), proj(end));
                if (!a.V || !b.V)
                    continue;
                var d = b.P - a.P;
                var angle = Math.Atan2(d.Y, d.X);
                // De pé, e o texto na vertical lido de baixo para cima.
                if (angle > Math.PI / 2 - 1e-6)
                    angle -= Math.PI;
                else if (angle <= -Math.PI / 2 - 1e-6)
                    angle += Math.PI;
                var across = Vec3.Cross(camera.EyeDirection, axis).Normalized();
                var half = first.Outline?.BoxLoops[0].Points.Max(q => Math.Abs(Vec3.Dot(first.LocalY * q.U + first.LocalZ * q.V, across))) ?? 0;
                beams.Add(new BeamLabelPrim(first.Id, (a.P + b.P) * 0.5, angle, d.Length, half * camera.Scale(height), first.Label!,
                    first.SectionName.StartsWith("Ret ", StringComparison.Ordinal) ? first.SectionName[4..] : first.SectionName, first.LineLoad.Permanent, first.LineLoad.Variable));
            }
        }

        return (beams, columns.Values.Select(c => c.Label).ToList());
    }

    private record struct ResultPrims(List<Vec2[]>? Deformed, List<DiagramPrim>? Fills, List<Vec2[]>? Lines, List<ArrowPrim>? Arrows,
        List<ResultLabelPrim>? Labels, List<DeformedPrim>? Traces = null, double MaxDisplacement = 0);

    /// <summary>Projeta a deformada, os diagramas (quadriláteros entre o eixo e a curva) e as reações.</summary>
    private static ResultPrims BuildResults(Results.ResultOverlay o, Camera camera, double width, double height, Func<Vec3, bool> inRange,
        IReadOnlySet<int>? diagramMembers = null)
    {
        Vec2[]? Line(IReadOnlyList<Vec3> pts)
        {
            var list = new Vec2[pts.Count];
            for (var i = 0; i < pts.Count; i++)
            {
                var p = camera.Project(pts[i], width, height);
                if (!p.Visible)
                    return null;
                list[i] = p.Screen;
            }

            return list;
        }

        var traces = new List<DeformedPrim>();
        foreach (var d in o.Deformed.Where(d => inRange(d.Start) && inRange(d.End)))
        {
            if (Line(d.Points) is not { } pts)
                continue;
            var mags = d.Displacements.Count == pts.Length ? d.Displacements.Select(u => u.Length).ToArray() : new double[pts.Length];
            traces.Add(new DeformedPrim(d.MemberId, pts, mags));
        }

        var deformed = traces.Select(t => t.Points).ToList();
        var fills = new List<DiagramPrim>();
        var lines = new List<Vec2[]>();
        var labels = new List<ResultLabelPrim>();
        foreach (var d in o.Diagrams)
        {
            if (!inRange(d.Base[0]) || !inRange(d.Base[^1]) || diagramMembers is not null && !diagramMembers.Contains(d.MemberId))
                continue;
            var curves = d.Lower is null ? new[] { (d.Curve, d.Values) } : new[] { (d.Curve, d.Values), (d.Lower, d.LowerValues ?? d.Values) };
            foreach (var (curve, values) in curves)
            {
                var b = Line(d.Base);
                var c = Line(curve);
                if (b is null || c is null)
                    continue;
                for (var i = 0; i + 1 < b.Length; i++)
                {
                    var positive = values.Count <= i + 1 || values[i] + values[i + 1] >= 0;
                    fills.Add(new DiagramPrim([b[i], b[i + 1], c[i + 1], c[i]], positive, d.MemberId));
                }

                lines.Add(c);
            }

            foreach (var (at, value) in d.Labels)
            {
                var p = camera.Project(at, width, height);
                if (p.Visible)
                    labels.Add(new ResultLabelPrim(p.Screen, value, o.Unit));
            }
        }

        var arrows = new List<ArrowPrim>();
        var max = o.Reactions.Select(r => Math.Max(r.Force.Length, r.MinForce?.Length ?? 0)).DefaultIfEmpty(0).Max();
        var maxMoment = o.Reactions.Select(r => Math.Max(r.Moment.Length, r.MinMoment?.Length ?? 0)).DefaultIfEmpty(0).Max();
        foreach (var r in o.Reactions)
        {
            if (!inRange(r.At))
                continue;
            var head = camera.Project(r.At, width, height);
            if (!head.Visible)
                continue;
            // Na envoltória, as duas setas quando o sinal troca (compressão e arrancamento no mesmo apoio); com o mesmo
            // sinal, uma seta no maior valor e o menor escrito embaixo dela. O momento do engaste sai igual, em seta dupla
            // (vetor pela regra da mão direita), como o das cargas nodais.
            static (Vec3 Axis, double Value, double? Other)[] Components(Vec3 hi, Vec3? min) => min is not { } lo
                ? [(Vec3.UnitX, hi.X, null), (Vec3.UnitY, hi.Y, null), (Vec3.UnitZ, hi.Z, null)]
                : new[] { (Vec3.UnitX, hi.X, lo.X), (Vec3.UnitY, hi.Y, lo.Y), (Vec3.UnitZ, hi.Z, lo.Z) }
                    .SelectMany(c => c.Item2 > 0 && c.Item3 < 0 ? new[] { (c.Item1, c.Item2, (double?)null), (c.Item1, c.Item3, null) }
                        : c.Item2 >= 0 ? [(c.Item1, c.Item2, c.Item3)] : [(c.Item1, c.Item3, c.Item2)]).ToArray();
            var all = Components(r.Force, r.MinForce).Select(c => (c.Axis, c.Value, c.Other, Moment: false))
                .Concat(Components(r.Moment, r.MinMoment).Select(c => (c.Axis, c.Value, c.Other, Moment: true)));
            foreach (var (axis, value, other, moment) in all)
            {
                var limit = moment ? maxMoment : max;
                if (Math.Abs(value) < Math.Max(limit * 1e-3, 1e-9))
                    continue;
                // A reação age sobre a estrutura: a seta chega ao apoio no sentido da força.
                var b = camera.Project(r.At - axis * Math.Sign(value), width, height);
                var d = head.Screen - b.Screen;
                if (d.Length < 0.2 * camera.Scale(height))
                    continue;
                var u = d * (1 / d.Length);
                var tail = head.Screen - u * NodalArrowLength;
                arrows.Add(new ArrowPrim(tail, head.Screen, r.NodeId, true) { IsMoment = moment });
                var unit = moment ? "kN·m" : "kN";
                labels.Add(new ResultLabelPrim(tail - u * 8, value, unit));
                if (other is { } v && Math.Abs(v - value) >= Math.Max(limit * 1e-3, 1e-9))
                    labels.Add(new ResultLabelPrim(tail - u * 8 + new Vec2(0, 14), v, unit));
            }
        }

        return new ResultPrims(deformed, fills, lines, arrows, Spread(labels), traces, o.MaxDisplacement);
    }

    /// <summary>Largura e altura (pixels) da caixa de um rótulo de resultado, para tirar os que se sobrepõem.</summary>
    public const double LabelWidth = 44, LabelHeight = 13;

    /// <summary>
    /// Rótulos sem sobreposição: do maior valor para o menor, fica cada rótulo cuja caixa não cobre a de um que já ficou.
    /// </summary>
    internal static List<ResultLabelPrim> Spread(List<ResultLabelPrim> labels)
    {
        var kept = new List<ResultLabelPrim>(labels.Count);
        foreach (var l in labels.OrderByDescending(l => Math.Abs(l.Value)))
        {
            if (!kept.Any(k => Math.Abs(k.P.X - l.P.X) < LabelWidth && Math.Abs(k.P.Y - l.P.Y) < LabelHeight))
                kept.Add(l);
        }

        return kept;
    }

    /// <summary>Comprimento das setas na tela (pixels): nodais e distribuídas (para o maior valor).</summary>
    public const double NodalArrowLength = 46, MemberArrowLength = 30;

    /// <summary>
    /// Setas das cargas em pixels fixos (não em escala com o valor do mundo), com o valor escrito; nas distribuídas o
    /// comprimento acompanha a variação entre as pontas. Setas que apontam para o olho viram só o rótulo.
    /// </summary>
    private static void BuildLoads(SceneModel scene, Camera camera, double width, double height, Func<Vec3, bool> inRange,
        List<ArrowPrim> arrows, List<(Vec2, Vec2)> lines, List<LoadLabelPrim> labels)
    {
        Vec2? ScreenDir(Vec3 at, Vec3 dir)
        {
            var a = camera.Project(at, width, height);
            var b = camera.Project(at + dir, width, height);
            if (!a.Visible || !b.Visible)
                return null;
            var d = b.Screen - a.Screen;
            var s = camera.Scale(height);
            return d.Length < 0.2 * s ? new Vec2(0, 0) : d * (1 / d.Length);
        }

        foreach (var x in scene.Imposed)
        {
            if (!inRange(x.At) || camera.Project(x.At, width, height) is not { Visible: true } p)
                continue;
            labels.Add(new LoadLabelPrim(p.Screen + new Vec2(0, -8), x.Value, x.NodeId is not null) { Imposed = (x.Symbol, x.Unit), Row = x.Row });
        }

        foreach (var l in scene.NodalLoads)
        {
            if (!inRange(l.At))
                continue;
            var head = camera.Project(l.At, width, height);
            var dir = ScreenDir(l.At, l.Force.Normalized());
            if (!head.Visible || dir is not { } d)
                continue;
            var tail = head.Screen - d * NodalArrowLength;
            // O momento sai do nó (vetor da mão direita), a força chega nele.
            var (from, to) = l.IsMoment ? (head.Screen, head.Screen + d * NodalArrowLength) : (tail, head.Screen);
            if (d.Length > 0)
                arrows.Add(new ArrowPrim(from, to, l.NodeId, true, l.Source) { IsMoment = l.IsMoment });
            labels.Add(new LoadLabelPrim(d.Length > 0 ? (l.IsMoment ? to : tail) : head.Screen + new Vec2(6, -18), l.Force.Length, true) { IsMoment = l.IsMoment });
        }

        // Cargas que os panos mandam às barras: setas a cada 3 pontos do perfil, contorno por todos e o maior valor.
        var panelMax = scene.PanelBeamLoads.SelectMany(p => p.Values).Select(Math.Abs).DefaultIfEmpty(0).Max();
        foreach (var l in panelMax > 0 ? scene.PanelBeamLoads : [])
        {
            if (!inRange(l.A) || !inRange(l.B))
                continue;
            var dir = ScreenDir((l.A + l.B) * 0.5, l.Direction);
            if (dir is not { } d || d.Length == 0)
                continue;
            var n = l.Values.Count;
            Vec2? previous = null;
            for (var i = 0; i < n; i++)
            {
                var head = camera.Project(l.A + (l.B - l.A) * ((i + 0.5) / n), width, height);
                if (!head.Visible)
                    continue;
                var tail = head.Screen - d * (MemberArrowLength * l.Values[i] / panelMax);
                if (i % 3 == 1 && Math.Abs(l.Values[i]) > 1e-9)
                    arrows.Add(new ArrowPrim(tail, head.Screen, l.MemberId, false));
                if (previous is { } p)
                    lines.Add((p, tail));
                previous = tail;
            }

            var peak = l.Values.Select(Math.Abs).Max();
            if (peak > 1e-9)
            {
                var at = l.Values.Select(Math.Abs).ToList().IndexOf(peak);
                var where = camera.Project(l.A + (l.B - l.A) * ((at + 0.5) / n), width, height).Screen - d * (MemberArrowLength + 10);
                labels.Add(new LoadLabelPrim(where, peak, false));
            }
        }

        foreach (var l in scene.PointLoads)
        {
            if (!inRange(l.At))
                continue;
            var head = camera.Project(l.At, width, height);
            var dir = ScreenDir(l.At, l.Force.Normalized());
            if (!head.Visible || dir is not { } d)
                continue;
            var tail = head.Screen - d * NodalArrowLength;
            if (d.Length > 0)
                arrows.Add(new ArrowPrim(tail, head.Screen, l.MemberId, false, l.Source));
            labels.Add(new LoadLabelPrim(d.Length > 0 ? tail : head.Screen + new Vec2(6, -18), l.Force.Length, true));
        }

        foreach (var l in scene.MemberLoads)
        {
            if (!inRange(l.A) || !inRange(l.B))
                continue;
            var max = Math.Max(Math.Abs(l.StartValue), Math.Abs(l.EndValue));
            if (max == 0)
                continue;
            var sign = Math.Abs(l.StartValue) >= Math.Abs(l.EndValue) ? Math.Sign(l.StartValue) : Math.Sign(l.EndValue);
            var dir = ScreenDir((l.A + l.B) * 0.5, l.Direction * sign);
            if (dir is not { } d || d.Length == 0)
                continue;
            const int n = 7;
            Vec2? previous = null;
            for (var i = 0; i < n; i++)
            {
                var t = i / (double)(n - 1);
                var value = l.StartValue + (l.EndValue - l.StartValue) * t;
                var head = camera.Project(l.A + (l.B - l.A) * t, width, height);
                if (!head.Visible)
                    continue;
                // Com sinal: o trecho de sentido contrário ao do maior valor fica do outro lado do eixo.
                var tail = head.Screen - d * (MemberArrowLength * value * sign / max);
                if (Math.Abs(value) > 1e-12)
                    arrows.Add(new ArrowPrim(tail, head.Screen, l.MemberId, false, l.Source));
                if (previous is { } p)
                    lines.Add((p, tail));
                previous = tail;
            }

            var mid = camera.Project((l.A + l.B) * 0.5, width, height).Screen - d * (MemberArrowLength + 10);
            labels.Add(new LoadLabelPrim(mid, l.StartValue == l.EndValue ? Math.Abs(l.StartValue) : Math.Abs((l.StartValue + l.EndValue) / 2), false));
        }
    }

    private static double Shade(Vec3 normal, Vec3 light) => 0.35 + 0.65 * Math.Abs(Vec3.Dot(normal, light));

    private static bool FacesEye(Vec3 normal, Vec3 pointOnFace, Camera camera) =>
        camera.Projection == Projection.Orthographic
            ? Vec3.Dot(normal, camera.EyeDirection) > 1e-9
            : Vec3.Dot(normal, camera.Eye - pointOnFace) > 1e-9;

    /// <summary>Extrusão do contorno ao longo da barra: faces laterais de cada laço e as duas tampas.</summary>
    /// <summary>
    /// Setas dos panos: a do vão no centro (uma direção: ao longo do vão; duas direções: nos dois lados do pano), com 40 %
    /// da largura do pano naquela direção, e as das cargas (direção e sentido) no centro e a meio caminho dos cantos,
    /// com 15 % da diagonal, chegando ao plano do pano.
    /// </summary>
    internal static (List<(Vec2, Vec2, int)> Spans, List<ArrowPrim> Forces) PanelArrows(SceneModel scene,
        Func<Vec3, (Vec2 P, double D, bool V)> proj)
    {
        var spans = new List<(Vec2, Vec2, int)>();
        var forces = new List<ArrowPrim>();
        foreach (var p in scene.Panels.Where(p => p.Corners.Count >= 3))
        {
            var c = p.Corners.Aggregate(Vec3.Zero, (a, b) => a + b) * (1.0 / p.Corners.Count);
            var normal = Vec3.Cross(p.Corners[1] - p.Corners[0], p.Corners[2] - p.Corners[0]).Normalized();
            var first = (p.Corners[1] - p.Corners[0]).Normalized();
            var dirs = p.Span is { } s ? [(s - normal * Vec3.Dot(s, normal)).Normalized()] : new[] { first, Vec3.Cross(normal, first).Normalized() };
            foreach (var d in dirs)
            {
                var half = 0.2 * (p.Corners.Max(v => Vec3.Dot(v, d)) - p.Corners.Min(v => Vec3.Dot(v, d)));
                var (a, b) = (proj(c - d * half), proj(c + d * half));
                if (a.V && b.V)
                    spans.Add((a.P, b.P, p.Id));
            }

            if (p.Forces is not { Count: > 0 })
                continue;
            var diagonal = p.Corners.Max(v => (v - p.Corners[0]).Length);
            var at = new[] { c }.Concat(p.Corners.Select(v => c + (v - c) * 0.5)).ToList();
            foreach (var f in p.Forces)
            {
                var u = f.Normalized() * (0.15 * diagonal);
                foreach (var x in at)
                {
                    var (tail, head) = (proj(x - u), proj(x));
                    if (tail.V && head.V)
                        forces.Add(new ArrowPrim(tail.P, head.P, p.Id, false));
                }
            }
        }

        return (spans, forces);
    }

    /// <summary>Ponto onde o eixo da barra cruza o plano da faixa (barra não paralela a ele), ou nulo.</summary>
    internal static Vec3? CutPoint(SceneMember m, ViewRange plane)
    {
        double d0 = Vec3.Dot(m.Start, plane.Normal), d1 = Vec3.Dot(m.End, plane.Normal);
        if (Math.Abs(d1 - d0) < ViewRange.Tolerance)
            return null;
        var t = (plane.Min - d0) / (d1 - d0);
        return t is >= -1e-9 and <= 1 + 1e-9 ? m.Start + (m.End - m.Start) * t : null;
    }

    private static void AddPrism(List<BodyPrim> body, SceneMember m, ProfileOutline outline, Camera camera, Vec3 light,
        Func<Vec3, (Vec2 P, double D, bool V)> proj)
    {
        Vec3 Offset((double U, double V) q) => m.LocalY * q.U + m.LocalZ * q.V;
        var (start, end) = (m.SolidStart ?? m.Start, m.SolidEnd ?? m.End);
        var axis = (end - start).Normalized();
        var loops = Pixels(m, outline, proj) < SmallProfilePixels ? outline.BoxLoops : outline.DrawLoops;
        var a = proj(start);
        var b = proj(end);
        var segments = a.V && b.V ? Math.Clamp((int)Math.Ceiling((b.P - a.P).Length / SegmentPixels), 1, MaxSegments) : 1;

        foreach (var loop in loops)
        {
            var pts = loop.Points;
            for (var i = 0; i < pts.Count; i++)
            {
                var q0 = pts[i];
                var q1 = pts[(i + 1) % pts.Count];
                double du = q1.U - q0.U, dv = q1.V - q0.V, l = Math.Sqrt(du * du + dv * dv);
                if (l < 1e-12)
                    continue;
                // Externo anti-horário e furo horário: (dv, −du) aponta para fora do material nos dois casos.
                var normal = (m.LocalY * (dv / l) - m.LocalZ * (du / l)).Normalized();
                var w0 = start + Offset(q0);
                var w1 = start + Offset(q1);
                var w2 = end + Offset(q1);
                var w3 = end + Offset(q0);
                if (!FacesEye(normal, (w0 + w2) * 0.5, camera))
                    continue;
                // Face longa em trechos: o pintor ordena cada trecho pela própria profundidade, e a barra não some atrás
                // da malha da laje ou da parede que passa por ela.
                for (var k = 0; k < segments; k++)
                {
                    double t0 = (double)k / segments, t1 = (double)(k + 1) / segments;
                    var s = new[] { proj(w0 + (w3 - w0) * t0), proj(w1 + (w2 - w1) * t0), proj(w1 + (w2 - w1) * t1), proj(w0 + (w3 - w0) * t1) };
                    if (s.Any(x => !x.V))
                        continue;
                    body.Add(new FacePrim(s.Select(x => x.P).ToArray(), Shade(normal, light), FaceKind.Member, m.Id, s.Average(x => x.D))
                    {
                        Edges = segments == 1 ? null : [k == 0, true, k == segments - 1, true],
                        Concrete = m.Concrete,
                    });
                }
            }
        }

        AddCap(body, loops, m, start, -axis, camera, light, proj, Offset);
        AddCap(body, loops, m, end, axis, camera, light, proj, Offset);
    }

    /// <summary>Comprimento na tela (pixels) de cada trecho das faces laterais da barra, e o máximo de trechos.</summary>
    private const double SegmentPixels = 40;

    private const int MaxSegments = 32;

    /// <summary>Abaixo disto (maior lado da seção na tela, em pixels) a barra é desenhada como caixa.</summary>
    private const double SmallProfilePixels = 7;

    /// <summary>Maior lado da seção na tela, no meio da barra.</summary>
    private static double Pixels(SceneMember m, ProfileOutline outline, Func<Vec3, (Vec2 P, double D, bool V)> proj)
    {
        var mid = (m.Start + m.End) * 0.5;
        var c = proj(mid);
        var u = proj(mid + m.LocalY * outline.Width);
        var v = proj(mid + m.LocalZ * outline.Height);
        if (!c.V || !u.V || !v.V)
            return double.PositiveInfinity;
        return Math.Max((u.P - c.P).Length, (v.P - c.P).Length);
    }

    private static void AddCap(List<BodyPrim> body, IReadOnlyList<OutlineLoop> loops, SceneMember m, Vec3 at, Vec3 normal, Camera camera,
        Vec3 light, Func<Vec3, (Vec2 P, double D, bool V)> proj, Func<(double U, double V), Vec3> offset)
    {
        if (!FacesEye(normal, at, camera))
            return;
        var outer = new List<Vec2>();
        var holes = new List<Vec2[]>();
        double depth = 0;
        var count = 0;
        foreach (var loop in loops)
        {
            var s = loop.Points.Select(q => proj(at + offset(q))).ToArray();
            if (s.Any(x => !x.V))
                return;
            depth += s.Sum(x => x.D);
            count += s.Length;
            if (loop.IsHole)
                holes.Add(s.Select(x => x.P).ToArray());
            else if (outer.Count == 0)
                outer.AddRange(s.Select(x => x.P));
            else
                holes.Add(s.Select(x => x.P).ToArray());
        }

        if (outer.Count < 3)
            return;
        body.Add(new FacePrim(outer.ToArray(), Shade(normal, light), FaceKind.Member, m.Id, depth / count, holes.Count > 0 ? holes : null) { Concrete = m.Concrete });
    }

    /// <summary>Passo "redondo" (1, 2 ou 5 × 10ⁿ metros) que dá no máximo <paramref name="maxLines"/> linhas.</summary>
    public static double NiceStep(double extent, int maxLines = 24)
    {
        if (!(extent > 0))
            return 1;
        var raw = extent / maxLines;
        var p = Math.Pow(10, Math.Floor(Math.Log10(raw)));
        foreach (var k in new[] { 1.0, 2.0, 5.0, 10.0 })
        {
            if (k * p >= raw)
                return k * p;
        }

        return 10 * p;
    }

    private static (IReadOnlyList<LinePrim>, double) BuildGrid(SceneModel scene, Camera camera, double width, double height, DisplayOptions options)
    {
        var bounds = scene.Bounds;
        if (bounds.IsEmpty)
            bounds = new Bounds3(new Vec3(-5, -5, 0), new Vec3(5, 5, 0));
        var plane = options.GridPlane ?? WorkPlane.Horizontal(bounds.Min.Z);

        // Plano visto de lado (de quina): a grade vira uma linha e só atrapalha.
        if (Math.Abs(Vec3.Dot(plane.Normal, camera.EyeDirection)) < 0.05)
            return ([], 0);

        double minA = double.MaxValue, maxA = double.MinValue, minB = double.MaxValue, maxB = double.MinValue;
        foreach (var c in bounds.Corners())
        {
            var d = c - plane.Origin;
            var a = Vec3.Dot(d, plane.AxisA);
            var b = Vec3.Dot(d, plane.AxisB);
            (minA, maxA) = (Math.Min(minA, a), Math.Max(maxA, a));
            (minB, maxB) = (Math.Min(minB, b), Math.Max(maxB, b));
        }

        var extent = Math.Max(Math.Max(maxA - minA, maxB - minB), 1);
        var step = NiceStep(extent);
        var pad = Math.Max(step * 2, extent * 0.15);
        minA = Math.Floor((minA - pad) / step) * step;
        maxA = Math.Ceiling((maxA + pad) / step) * step;
        minB = Math.Floor((minB - pad) / step) * step;
        maxB = Math.Ceiling((maxB + pad) / step) * step;

        var lines = new List<LinePrim>();
        void Add(Vec3 p, Vec3 q, bool major)
        {
            var a = camera.Project(p, width, height);
            var b = camera.Project(q, width, height);
            if (a.Visible && b.Visible)
                lines.Add(new LinePrim(a.Screen, b.Screen, major ? LineKind.GridMajor : LineKind.Grid, 0, (a.Depth + b.Depth) / 2) { World = (p, q) });
        }

        var major = step * 5;
        for (var i = 0; i <= MaxGridLines && minA + i * step <= maxA + 1e-9; i++)
        {
            var a = minA + i * step;
            Add(plane.Origin + plane.AxisA * a + plane.AxisB * minB, plane.Origin + plane.AxisA * a + plane.AxisB * maxB, IsMultiple(a, major));
        }

        for (var i = 0; i <= MaxGridLines && minB + i * step <= maxB + 1e-9; i++)
        {
            var b = minB + i * step;
            Add(plane.Origin + plane.AxisB * b + plane.AxisA * minA, plane.Origin + plane.AxisB * b + plane.AxisA * maxA, IsMultiple(b, major));
        }

        return (lines, step);
    }

    private static bool IsMultiple(double value, double step)
    {
        var r = Math.Abs(value / step - Math.Round(value / step));
        return r < 1e-6;
    }

    /// <summary>Cruzamento de dois eixos em planta (nos segmentos), ou nulo se paralelos ou sem cruzamento.</summary>
    private static (double X, double Y)? Cross(Reacao.Core.Model.GridAxis a, Reacao.Core.Model.GridAxis b)
    {
        double x1 = a.StartX, y1 = a.StartY, x2 = a.EndX, y2 = a.EndY, x3 = b.StartX, y3 = b.StartY, x4 = b.EndX, y4 = b.EndY;
        var den = (x1 - x2) * (y3 - y4) - (y1 - y2) * (x3 - x4);
        if (Math.Abs(den) < 1e-12)
            return null;
        var t = ((x1 - x3) * (y3 - y4) - (y1 - y3) * (x3 - x4)) / den;
        var u = -((x1 - x2) * (y1 - y3) - (y1 - y2) * (x1 - x3)) / den;
        if (t < -1e-9 || t > 1 + 1e-9 || u < -1e-9 || u > 1 + 1e-9)
            return null;
        return (x1 + t * (x2 - x1), y1 + t * (y2 - y1));
    }

    /// <summary>
    /// Ponto da deformada mais perto do cursor (até <paramref name="tolerance"/> px): a barra, a fração do comprimento
    /// (0 no início, 1 no fim) e o ponto na tela. Serve para a sonda ao passar o mouse sobre o pórtico deformado.
    /// </summary>
    public static (int MemberId, double T, Vec2 Screen)? PickDeformed(Frame frame, Vec2 cursor, double tolerance = 8)
    {
        (int, double, Vec2)? best = null;
        var bestD = tolerance;
        foreach (var d in frame.DeformedTraces)
        {
            var n = d.Points.Length - 1;
            for (var i = 0; i < n; i++)
            {
                var a = d.Points[i];
                var ab = d.Points[i + 1] - a;
                var len2 = ab.X * ab.X + ab.Y * ab.Y;
                var t = len2 > 0 ? Math.Clamp(((cursor.X - a.X) * ab.X + (cursor.Y - a.Y) * ab.Y) / len2, 0, 1) : 0;
                var p = a + ab * t;
                var dist = (p - cursor).Length;
                if (dist <= bestD)
                {
                    bestD = dist;
                    best = (d.MemberId, (i + t) / n, p);
                }
            }
        }

        return best;
    }

    /// <summary>
    /// Marcas dos cortes guardados (ADR 0038), como no Revit. Na planta (grade horizontal): a linha na cota da planta, o
    /// sentido em que se olha e a faixa da profundidade. No 3D (sem faixa): o plano do corte, da base ao topo do modelo.
    /// Elevações e cortes não mostram marcas.
    /// </summary>
    private static List<SectionMarkPrim> SectionMarkPrims(SceneModel scene, DisplayOptions options, Func<Vec3, (Vec2 P, bool V)> proj)
    {
        var list = new List<SectionMarkPrim>();
        if (options.SectionMarks.Count == 0 || scene.Bounds.IsEmpty)
            return list;
        var plan = options.SectionMarksInPlan;
        var z = plan && options.Range is { } r && Math.Abs(r.Normal.Z) > 0.99 ? r.Max : scene.Bounds.Min.Z;
        var top = scene.Bounds.Max.Z;
        foreach (var m in options.SectionMarks)
        {
            Vec3 At(Vec3 p, double h) => new(p.X, p.Y, h);
            var (a, b, look) = (At(m.A, z), At(m.B, z), m.Look);
            var pa = proj(a);
            var pb = proj(b);
            var pl = proj(a + look);
            if (!pa.V || !pb.V || !pl.V)
                continue;
            var screenLook = pl.P - pa.P;
            screenLook = screenLook.Length < 1e-9 ? new Vec2(0, 0) : screenLook * (1 / screenLook.Length);
            var box = new[] { a, b, b + look * m.Depth, a + look * m.Depth }.Select(proj).ToList();
            Vec2[]? plane = null;
            if (!plan)
            {
                var corners = new[] { a, b, At(m.B, top), At(m.A, top) }.Select(proj).ToList();
                if (corners.All(c => c.V))
                    plane = corners.Select(c => c.P).ToArray();
            }

            list.Add(new SectionMarkPrim(m.Name, pa.P, pb.P, screenLook, box.All(c => c.V) ? box.Select(c => c.P).ToArray() : [], plane));
        }

        return list;
    }

    /// <summary>
    /// Linhas da máscara na faixa da vista e na tela (as que ficam inteiras de um lado de fora da tela saem, para
    /// desenho grande não pesar no desenho nem no snap).
    /// </summary>
    private static List<UnderlayPrim> UnderlayLines(DisplayOptions options, Camera camera, double width, double height)
    {
        var list = new List<UnderlayPrim>();
        const double margin = 20;
        foreach (var s in options.Underlay.Lines)
        {
            if (options.Range is { } r && !(r.Contains(s.A) && r.Contains(s.B)))
                continue;
            var a = camera.Project(s.A, width, height);
            var b = camera.Project(s.B, width, height);
            if (!a.Visible || !b.Visible)
                continue;
            var (p, q) = (a.Screen, b.Screen);
            if ((p.X < -margin && q.X < -margin) || (p.X > width + margin && q.X > width + margin)
                || (p.Y < -margin && q.Y < -margin) || (p.Y > height + margin && q.Y > height + margin))
                continue;
            list.Add(new UnderlayPrim(p, q, s.A, s.B, s.Color));
        }

        return list;
    }

    /// <summary>Faces do IFC de fundo projetadas, da mais longe para a mais perto (pintor), com a opacidade na cor.</summary>
    private static List<UnderlayFacePrim> UnderlayFaces(DisplayOptions options, Camera camera, double width, double height)
    {
        var g = options.Underlay;
        // Com a placa de vídeo, as faces vão direto para ela (GlSceneView): projetar e ordenar aqui a cada quadro só pesaria.
        if (options.GpuBodies || g.Faces.Count == 0 || !(g.FaceOpacity > 0))
            return [];
        var alpha = (uint)Math.Round(Math.Clamp(g.FaceOpacity, 0, 1) * 255) << 24;
        var list = new List<(double Depth, UnderlayFacePrim Prim)>();
        foreach (var f in g.Faces)
        {
            if (options.Range is { } r && !f.Points.All(r.Contains))
                continue;
            var pts = f.Points.Select(p => camera.Project(p, width, height)).ToList();
            if (pts.Any(p => !p.Visible))
                continue;
            var depth = f.Points.Average(p => Vec3.Dot(p, camera.EyeDirection));
            list.Add((depth, new UnderlayFacePrim([.. pts.Select(p => p.Screen)], alpha | (f.Color & 0xFFFFFF))));
        }

        return [.. list.OrderBy(x => x.Depth).Select(x => x.Prim)];
    }

    private static List<UnderlayTextPrim> UnderlayTexts(DisplayOptions options, Camera camera, double width, double height)
    {
        var list = new List<UnderlayTextPrim>();
        foreach (var t in options.Underlay.Texts)
        {
            if (options.Range is { } r && !r.Contains(t.At))
                continue;
            var (cos, sin) = (Math.Cos(t.Rotation), Math.Sin(t.Rotation));
            var at = camera.Project(t.At, width, height);
            var along = camera.Project(t.At + new Vec3(cos, sin, 0) * t.Height, width, height);
            var up = camera.Project(t.At + new Vec3(-sin, cos, 0) * t.Height, width, height);
            if (!at.Visible || !along.Visible || !up.Visible)
                continue;
            var size = (up.Screen - at.Screen).Length;
            if (size < 4 || at.Screen.X < -200 || at.Screen.X > width + 50 || at.Screen.Y < -50 || at.Screen.Y > height + 50)
                continue;
            var d = along.Screen - at.Screen;
            list.Add(new UnderlayTextPrim(at.Screen, size, Math.Atan2(d.Y, d.X), t.Value, t.Color));
        }

        return list;
    }
}
