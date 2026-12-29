namespace Reacao.Editor.Scene;

/// <summary>Triângulos de um elemento na malha: vértices de <see cref="First"/> a <see cref="First"/> + <see cref="Count"/>.</summary>
/// <param name="Color">Cor fixa (mapa de resultados), ou nula para a cor do tipo, da camada e da seleção.</param>
public readonly record struct MeshGroup(FaceKind Kind, int Id, int First, int Count, Bounds3 Box, uint? Color = null, bool Concrete = false);

/// <summary>Linha da cena sem perfil: barra em linha, tirante ou fantasma (fora da faixa da vista).</summary>
public readonly record struct MeshLine(int Id, LineKind Kind, Vec3 A, Vec3 B);

/// <summary>
/// Malha 3D da cena para a vista OpenGL (pedido do João, 19/12: peças sumindo atrás das malhas). Diferente do
/// <see cref="FrameBuilder"/>, não depende da câmera: é montada quando o modelo ou as opções de desenho mudam, e a
/// placa de vídeo resolve quem fica na frente pixel a pixel. Coordenadas relativas a <see cref="Origin"/>, em
/// precisão simples (coordenadas grandes, como UTM, perdem precisão em float).
/// </summary>
public sealed class SceneMesh
{
    /// <summary>Vértices dos triângulos, seis floats cada: posição (relativa à origem) e normal.</summary>
    public required float[] Triangles { get; init; }

    public required IReadOnlyList<MeshGroup> Groups { get; init; }

    /// <summary>Arestas vivas (pares de pontos, três floats cada, relativos à origem): contorno das tampas e quinas.</summary>
    public required float[] Edges { get; init; }

    public required IReadOnlyList<MeshLine> Lines { get; init; }

    public required Vec3 Origin { get; init; }

    public required Bounds3 Bounds { get; init; }

    public int VertexCount => Triangles.Length / 6;

    /// <summary>Acima deste giro entre lados vizinhos do contorno a quina é viva (aresta e normal própria).</summary>
    private const double SharpDegrees = 30;

    public static SceneMesh Build(SceneModel scene, DisplayOptions? options = null)
    {
        options ??= new DisplayOptions();
        var range = options.Range;
        bool InRange(Vec3 p) => range is null || range.Contains(p);
        var origin = scene.Bounds.IsEmpty ? Vec3.Zero : scene.Bounds.Center;
        var b = new Builder(origin);

        foreach (var m in scene.Members)
        {
            if (!(InRange(m.Start) && InRange(m.End)))
            {
                if (options.ShowGhosts)
                    b.Lines.Add(new MeshLine(m.Id, LineKind.Ghost, m.Start, m.End));
                // Planta de um nível: a barra que atravessa o plano aparece cortada, com a seção no ponto de corte.
                if (options.ShowProfiles && m.Outline is { } cut && range is { } r && r.Max - r.Min < ViewRange.Tolerance
                    && FrameBuilder.CutPoint(m, r) is { } at)
                {
                    b.Begin(FaceKind.Member, m.Id, m.Concrete);
                    b.Cap(m, cut.DrawLoops, at, (m.End - m.Start).Normalized());
                    b.End();
                }

                continue;
            }

            if (options.ShowProfiles && m.Outline is { } outline)
            {
                b.Begin(FaceKind.Member, m.Id, m.Concrete);
                b.Prism(m, outline.DrawLoops);
                b.End();
            }
            else
            {
                b.Lines.Add(new MeshLine(m.Id, m.TensionOnly ? LineKind.Tie : LineKind.Member, m.Start, m.End));
            }
        }

        // Com mapa de resultados, as cascas do modelo de análise tomam o lugar das do documento (como no FrameBuilder).
        var map = options.Results?.Map ?? options.WindMap;
        foreach (var face in map?.Faces ?? [])
        {
            if (!face.Corners.All(InRange))
                continue;
            b.Begin(FaceKind.Shell, face.ShellId, color: map!.Color(face.Value));
            b.Polygon(face.Corners);
            b.End();
        }

        foreach (var sh in map is null ? scene.Shells : [])
        {
            if (!sh.Corners.All(InRange))
                continue;
            b.Begin(FaceKind.Shell, sh.Id);
            b.Polygon(sh.Corners);
            b.End();
        }

        foreach (var sf in map is null ? scene.SolidFaces : [])
        {
            if (!sf.Corners.All(InRange))
                continue;
            b.Begin(FaceKind.Solid, sf.SolidId);
            b.Polygon(sf.Corners);
            b.End();
        }

        foreach (var p in options.ShowProfiles && map is null ? scene.Plates : [])
        {
            if (p.Drawing is not { } slab || !p.Corners.All(InRange))
                continue;
            b.Begin(FaceKind.Slab, p.Id, concrete: true);
            foreach (var face in slab.Faces)
                b.Polygon(face);
            b.End();
        }

        foreach (var (ff, kind) in scene.FoundationFaces.Select(f => (f, FaceKind.Foundation)).Concat(scene.StairFaces.Select(f => (f, FaceKind.Stair))))
        {
            if (!ff.Corners.Any(InRange))
                continue;
            b.Begin(kind, ff.SolidId, concrete: true);
            b.Polygon(ff.Corners);
            b.End();
        }

        return b.Finish(scene.Bounds);
    }

    /// <summary>
    /// Malha de polígonos soltos (as chapas da ligação), cada um com o tipo e o número da peça, e linhas (os eixos das
    /// barras que chegam ao nó).
    /// </summary>
    public static SceneMesh FromPolygons(IEnumerable<(int Id, IReadOnlyList<Vec3> Corners)> polygons, IEnumerable<MeshLine>? lines = null)
    {
        var list = polygons.ToList();
        var bounds = Bounds3.Empty;
        foreach (var p in list.SelectMany(x => x.Corners))
            bounds = bounds.Include(p);
        var extra = lines?.ToList() ?? [];
        foreach (var l in extra)
            bounds = bounds.Include(l.A).Include(l.B);
        var b = new Builder(bounds.IsEmpty ? Vec3.Zero : bounds.Center);
        foreach (var (id, corners) in list)
        {
            b.Begin(FaceKind.Solid, id);
            b.Polygon(corners);
            b.End();
        }

        b.Lines.AddRange(extra);
        return b.Finish(bounds);
    }

    /// <summary>
    /// Elemento cuja face o raio (da câmera, pelo cursor) toca primeiro: o que se vê na frente, não o que o pintor
    /// desenhou por último. Möller e Trumbore (1997), com a caixa de cada elemento antes dos triângulos.
    /// </summary>
    public (FaceKind Kind, int Id, double Distance)? Pick(Vec3 origin, Vec3 direction)
    {
        var o = origin - Origin;
        (FaceKind, int, double)? best = null;
        var bestT = double.PositiveInfinity;
        var t = Triangles;
        foreach (var g in Groups)
        {
            if (g.Kind == FaceKind.Foundation || !HitsBox(origin, direction, g.Box, bestT))
                continue;
            for (var v = g.First; v < g.First + g.Count; v += 3)
            {
                var hit = Intersect(o, direction, P(t, v), P(t, v + 1), P(t, v + 2));
                if (hit is { } d && d < bestT)
                {
                    bestT = d;
                    best = (g.Kind, g.Id, d);
                }
            }
        }

        return best;
    }

    private static Vec3 P(float[] t, int vertex) => new(t[vertex * 6], t[vertex * 6 + 1], t[vertex * 6 + 2]);

    private static double? Intersect(Vec3 o, Vec3 d, Vec3 a, Vec3 b, Vec3 c)
    {
        var e1 = b - a;
        var e2 = c - a;
        var p = Vec3.Cross(d, e2);
        var det = Vec3.Dot(e1, p);
        if (Math.Abs(det) < 1e-14)
            return null;
        var inv = 1 / det;
        var s = o - a;
        var u = Vec3.Dot(s, p) * inv;
        if (u < 0 || u > 1)
            return null;
        var q = Vec3.Cross(s, e1);
        var v = Vec3.Dot(d, q) * inv;
        if (v < 0 || u + v > 1)
            return null;
        var t = Vec3.Dot(e2, q) * inv;
        return t > 0 ? t : null;
    }

    /// <summary>O raio entra na caixa (com folga) antes de <paramref name="maxT"/>.</summary>
    private static bool HitsBox(Vec3 o, Vec3 d, Bounds3 box, double maxT)
    {
        double t0 = 0, t1 = maxT;
        for (var axis = 0; axis < 3; axis++)
        {
            double min = box.Min[axis] - 1e-6, max = box.Max[axis] + 1e-6, oa = o[axis], da = d[axis];
            if (Math.Abs(da) < 1e-15)
            {
                if (oa < min || oa > max)
                    return false;
                continue;
            }

            double ta = (min - oa) / da, tb = (max - oa) / da;
            if (ta > tb)
                (ta, tb) = (tb, ta);
            t0 = Math.Max(t0, ta);
            t1 = Math.Min(t1, tb);
            if (t0 > t1)
                return false;
        }

        return true;
    }

    private sealed class Builder(Vec3 origin)
    {
        private readonly List<float> _tris = [];
        private readonly List<float> _edges = [];
        private readonly List<MeshGroup> _groups = [];
        public readonly List<MeshLine> Lines = [];

        private FaceKind _kind;
        private int _id;
        private uint? _color;
        private bool _concrete;
        private int _first;
        private Bounds3 _box;

        public void Begin(FaceKind kind, int id, bool concrete = false, uint? color = null)
        {
            (_kind, _id, _concrete, _color) = (kind, id, concrete, color);
            _first = _tris.Count / 6;
            _box = Bounds3.Empty;
        }

        public void End()
        {
            var count = _tris.Count / 6 - _first;
            if (count > 0)
                _groups.Add(new MeshGroup(_kind, _id, _first, count, _box, _color, _concrete));
        }

        public SceneMesh Finish(Bounds3 bounds) => new()
        {
            Triangles = [.. _tris],
            Edges = [.. _edges],
            Groups = _groups,
            Lines = Lines,
            Origin = origin,
            Bounds = bounds,
        };

        private void Vertex(Vec3 p, Vec3 n)
        {
            _box = _box.Include(p);
            var q = p - origin;
            _tris.Add((float)q.X);
            _tris.Add((float)q.Y);
            _tris.Add((float)q.Z);
            _tris.Add((float)n.X);
            _tris.Add((float)n.Y);
            _tris.Add((float)n.Z);
        }

        private void Tri(Vec3 a, Vec3 na, Vec3 b, Vec3 nb, Vec3 c, Vec3 nc)
        {
            Vertex(a, na);
            Vertex(b, nb);
            Vertex(c, nc);
        }

        private void Edge(Vec3 a, Vec3 b)
        {
            var (qa, qb) = (a - origin, b - origin);
            _edges.AddRange([(float)qa.X, (float)qa.Y, (float)qa.Z, (float)qb.X, (float)qb.Y, (float)qb.Z]);
        }

        /// <summary>
        /// Polígono plano (casca, face de sólido, face do mapa, chapa): triângulos e o contorno como aresta. Até quatro
        /// cantos vai em leque; com mais, pode ser côncavo (chapa recortada) e passa pelo recorte de orelhas.
        /// </summary>
        public void Polygon(IReadOnlyList<Vec3> c)
        {
            if (c.Count < 3)
                return;
            var n = Normal(c);
            if (c.Count <= 4)
            {
                for (var i = 1; i + 1 < c.Count; i++)
                    Tri(c[0], n, c[i], n, c[i + 1], n);
            }
            else
            {
                var ax = (c[1] - c[0]).Normalized();
                var ay = Vec3.Cross(n, ax);
                var flat = c.Select(p => (Vec3.Dot(p - c[0], ax), Vec3.Dot(p - c[0], ay))).ToList();
                var (_, tris) = Triangulator.Triangulate(flat);
                for (var i = 0; i + 2 < tris.Count; i += 3)
                    Tri(c[tris[i]], n, c[tris[i + 1]], n, c[tris[i + 2]], n);
            }

            for (var i = 0; i < c.Count; i++)
                Edge(c[i], c[(i + 1) % c.Count]);
        }

        /// <summary>
        /// Extrusão do contorno ao longo da barra. Quinas vivas (giro acima de 30°) ganham aresta e normal própria;
        /// as suaves (tubos, cantos arredondados) têm a normal média, e a luz corre lisa pela curva.
        /// </summary>
        public void Prism(SceneMember m, IReadOnlyList<OutlineLoop> loops)
        {
            Vec3 Off((double U, double V) q) => m.LocalY * q.U + m.LocalZ * q.V;
            var (start, end) = (m.SolidStart ?? m.Start, m.SolidEnd ?? m.End);
            var cosSharp = Math.Cos(SharpDegrees * Math.PI / 180);
            foreach (var loop in loops)
            {
                var pts = loop.Points;
                var n = pts.Count;
                if (n < 2)
                    continue;
                // Normal para fora de cada lado: externo anti-horário e furo horário, (dv, −du) aponta para fora nos dois.
                var side = new Vec3[n];
                for (var i = 0; i < n; i++)
                {
                    var (q0, q1) = (pts[i], pts[(i + 1) % n]);
                    double du = q1.U - q0.U, dv = q1.V - q0.V;
                    side[i] = (m.LocalY * dv - m.LocalZ * du).Normalized();
                }

                for (var i = 0; i < n; i++)
                {
                    var (q0, q1) = (pts[i], pts[(i + 1) % n]);
                    if (Math.Abs(q1.U - q0.U) + Math.Abs(q1.V - q0.V) < 1e-12)
                        continue;
                    var prev = side[(i - 1 + n) % n];
                    var next = side[(i + 1) % n];
                    var sharp0 = Vec3.Dot(prev, side[i]) < cosSharp;
                    var sharp1 = Vec3.Dot(side[i], next) < cosSharp;
                    var n0 = sharp0 ? side[i] : (prev + side[i]).Normalized();
                    var n1 = sharp1 ? side[i] : (side[i] + next).Normalized();
                    var (w0, w1) = (start + Off(q0), start + Off(q1));
                    var (w2, w3) = (end + Off(q1), end + Off(q0));
                    Tri(w0, n0, w1, n1, w2, n1);
                    Tri(w0, n0, w2, n1, w3, n0);
                    if (sharp0)
                        Edge(w0, w3);
                }
            }

            var axis = (end - start).Normalized();
            Cap(m, loops, start, -axis);
            Cap(m, loops, end, axis);
        }

        /// <summary>Tampa plana da seção em <paramref name="at"/>, cada contorno externo com os furos que caem dentro dele.</summary>
        public void Cap(SceneMember m, IReadOnlyList<OutlineLoop> loops, Vec3 at, Vec3 normal)
        {
            Vec3 W((double U, double V) q) => at + m.LocalY * q.U + m.LocalZ * q.V;
            if (!_caps.TryGetValue(loops, out var cap))
                _caps[loops] = cap = Triangles(loops);
            foreach (var (points, tris) in cap)
            {
                for (var i = 0; i + 2 < tris.Count; i += 3)
                    Tri(W(points[tris[i]]), normal, W(points[tris[i + 1]]), normal, W(points[tris[i + 2]]), normal);
            }

            foreach (var loop in loops)
                for (var i = 0; i < loop.Points.Count; i++)
                    Edge(W(loop.Points[i]), W(loop.Points[(i + 1) % loop.Points.Count]));
        }

        // Tampa de cada perfil, recortada uma vez: num prédio de milhares de barras são poucos perfis.
        private readonly Dictionary<IReadOnlyList<OutlineLoop>, List<(IReadOnlyList<(double U, double V)> Points, IReadOnlyList<int> Triangles)>> _caps =
            new(ReferenceEqualityComparer.Instance);

        private static List<(IReadOnlyList<(double U, double V)> Points, IReadOnlyList<int> Triangles)> Triangles(IReadOnlyList<OutlineLoop> loops)
        {
            var holes = loops.Where(l => l.IsHole && l.Points.Count >= 3).ToList();
            return loops.Where(l => !l.IsHole && l.Points.Count >= 3)
                .Select(outer => Triangulator.Triangulate(outer.Points,
                    holes.Where(h => Contains(outer.Points, h.Points[0])).Select(h => h.Points).ToList()))
                .ToList();
        }

        /// <summary>Normal de Newell: vale para polígono côncavo e com cantos alinhados.</summary>
        private static Vec3 Normal(IReadOnlyList<Vec3> c)
        {
            var n = Vec3.Zero;
            for (var i = 0; i < c.Count; i++)
            {
                var (a, b) = (c[i], c[(i + 1) % c.Count]);
                n += new Vec3((a.Y - b.Y) * (a.Z + b.Z), (a.Z - b.Z) * (a.X + b.X), (a.X - b.X) * (a.Y + b.Y));
            }

            return n.Normalized();
        }

        private static bool Contains(IReadOnlyList<(double U, double V)> poly, (double U, double V) p)
        {
            var inside = false;
            for (int i = 0, j = poly.Count - 1; i < poly.Count; j = i++)
            {
                if ((poly[i].V > p.V) != (poly[j].V > p.V)
                    && p.U < (poly[j].U - poly[i].U) * (p.V - poly[i].V) / (poly[j].V - poly[i].V) + poly[i].U)
                    inside = !inside;
            }

            return inside;
        }
    }
}
