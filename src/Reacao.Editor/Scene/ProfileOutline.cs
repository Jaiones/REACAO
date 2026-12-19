using Reacao.Catalogs.Profiles;
using Reacao.Core.Model;

namespace Reacao.Editor.Scene;

/// <summary>Laço do contorno da seção, nas coordenadas (u, v) da seção, em metros.</summary>
/// <param name="Points">Vértices, sem repetir o primeiro. Contorno externo no sentido anti-horário; furo no horário.</param>
/// <param name="IsHole">Furo (tubos).</param>
public sealed record OutlineLoop(IReadOnlyList<(double U, double V)> Points, bool IsHole);

/// <summary>
/// Contorno da seção para o desenho em perfil real, centrado no centroide, com u no y local da barra e v no z local.
/// Vem do contorno real do catálogo (<c>SectionProperties.Contour</c>: raios, mesas inclinadas, furos); sem ele, é
/// montado pelas cotas, simplificado. Perfil deitado: <see cref="Lying"/> (ADR 0032).
/// </summary>
public sealed class ProfileOutline
{
    /// <summary>
    /// Retângulo equivalente de uma seção digitada (<see cref="CatalogOutlineSource.EquivalentRectangle"/>), não a
    /// forma real.
    /// </summary>
    public bool IsEquivalent { get; init; }

    public ProfileOutline(IReadOnlyList<OutlineLoop> loops)
    {
        if (loops.Count == 0)
            throw new ArgumentException("O contorno precisa de pelo menos um laço.", nameof(loops));
        var oriented = loops.Select(Orient).ToList();
        var (area, cu, cv) = Centroid(oriented);
        Area = area;
        Loops = oriented
            .Select(l => new OutlineLoop(l.Points.Select(p => (p.U - cu, p.V - cv)).ToArray(), l.IsHole))
            .ToArray();
        Width = Loops.SelectMany(l => l.Points).Max(p => p.U) - Loops.SelectMany(l => l.Points).Min(p => p.U);
        Height = Loops.SelectMany(l => l.Points).Max(p => p.V) - Loops.SelectMany(l => l.Points).Min(p => p.V);
    }

    public IReadOnlyList<OutlineLoop> Loops { get; }

    /// <summary>
    /// Laços para o desenho 3D: os arcos das concordâncias viram poucas cordas (desvio de até 20°), o que corta as faces
    /// de uma cantoneira de ~100 para ~18 (tela de 08/12, item 2: treliças pesadas).
    /// </summary>
    public IReadOnlyList<OutlineLoop> DrawLoops => _drawLoops ??= Loops.Select(l => new OutlineLoop(Simplify(l.Points, 20), l.IsHole)).ToArray();

    /// <summary>Retângulo que envolve o contorno: o desenho das barras que ficam com poucos pixels na tela.</summary>
    public IReadOnlyList<OutlineLoop> BoxLoops => _boxLoops ??= BoxOf();

    private IReadOnlyList<OutlineLoop>? _drawLoops;
    private IReadOnlyList<OutlineLoop>? _boxLoops;

    private OutlineLoop[] BoxOf()
    {
        var pts = Loops.SelectMany(l => l.Points).ToArray();
        double u0 = pts.Min(p => p.U), u1 = pts.Max(p => p.U), v0 = pts.Min(p => p.V), v1 = pts.Max(p => p.V);
        return [new OutlineLoop([(u0, v0), (u1, v0), (u1, v1), (u0, v1)], false)]; // anti-horário, como os externos
    }

    /// <summary>
    /// Mantém um ponto quando a direção do lado seguinte já girou mais que <paramref name="degrees"/> desde o último
    /// ponto mantido (giro acumulado: um lado longo seguido de arco não engole o arco).
    /// </summary>
    internal static IReadOnlyList<(double U, double V)> Simplify(IReadOnlyList<(double U, double V)> pts, double degrees)
    {
        if (pts.Count <= 4)
            return pts;
        var cos = Math.Cos(degrees * Math.PI / 180);
        (double U, double V) Dir(int i)
        {
            var a = pts[i];
            var b = pts[(i + 1) % pts.Count];
            double du = b.U - a.U, dv = b.V - a.V, l = Math.Sqrt(du * du + dv * dv);
            return l < 1e-12 ? (0, 0) : (du / l, dv / l);
        }

        // As pontas dos lados longos (alma, mesas) ficam sempre: o arco que vem depois começa no lugar certo.
        double extent = Math.Max(pts.Max(p => p.U) - pts.Min(p => p.U), pts.Max(p => p.V) - pts.Min(p => p.V));
        double Len(int i)
        {
            var a = pts[i];
            var b = pts[(i + 1) % pts.Count];
            return Math.Sqrt((b.U - a.U) * (b.U - a.U) + (b.V - a.V) * (b.V - a.V));
        }

        var keep = new bool[pts.Count];
        keep[0] = true;
        for (var i = 0; i < pts.Count; i++)
        {
            if (Len(i) > 0.15 * extent)
                keep[i] = keep[(i + 1) % pts.Count] = true;
        }

        var reference = Dir(0);
        for (var i = 1; i < pts.Count; i++)
        {
            var d = Dir(i);
            if (keep[i])
            {
                reference = d;
                continue;
            }

            if (d == (0, 0))
                continue;
            if (reference == (0, 0) || reference.U * d.U + reference.V * d.V < cos)
            {
                keep[i] = true;
                reference = d;
            }
        }

        var kept = pts.Where((_, i) => keep[i]).ToList();
        return kept.Count >= 3 ? kept : pts;
    }

    /// <summary>Área líquida do contorno simplificado (externos menos furos).</summary>
    public double Area { get; }

    public double Width { get; }

    public double Height { get; }

    /// <summary>Área com sinal (positiva no sentido anti-horário).</summary>
    public static double SignedArea(IReadOnlyList<(double U, double V)> pts)
    {
        double a = 0;
        for (var i = 0; i < pts.Count; i++)
        {
            var p = pts[i];
            var q = pts[(i + 1) % pts.Count];
            a += p.U * q.V - q.U * p.V;
        }

        return a / 2;
    }

    private static OutlineLoop Orient(OutlineLoop loop)
    {
        var ccw = SignedArea(loop.Points) > 0;
        return ccw == !loop.IsHole ? loop : loop with { Points = loop.Points.Reverse().ToArray() };
    }

    private static (double Area, double U, double V) Centroid(IEnumerable<OutlineLoop> loops)
    {
        double a = 0, su = 0, sv = 0;
        foreach (var l in loops)
        {
            var pts = l.Points;
            for (var i = 0; i < pts.Count; i++)
            {
                var p = pts[i];
                var q = pts[(i + 1) % pts.Count];
                var cross = p.U * q.V - q.U * p.V;
                a += cross;
                su += (p.U + q.U) * cross;
                sv += (p.V + q.V) * cross;
            }
        }

        a /= 2;
        return Math.Abs(a) < 1e-15 ? (0, 0, 0) : (a, su / (6 * a), sv / (6 * a));
    }

    // Construtores dos formatos

    private static OutlineLoop Poly(params (double U, double V)[] p) => new(p, false);

    private static OutlineLoop Circle(double r, bool hole = false, int segments = 24) =>
        new(Enumerable.Range(0, segments).Select(i => (r * Math.Cos(2 * Math.PI * i / segments), r * Math.Sin(2 * Math.PI * i / segments))).ToArray(), hole);

    private static OutlineLoop Rect(double w, double h, bool hole = false) =>
        new(new[] { (-w / 2, -h / 2), (w / 2, -h / 2), (w / 2, h / 2), (-w / 2, h / 2) }, hole);

    /// <summary>Retângulo de cantos arredondados (raio limitado à metade do menor lado).</summary>
    private static OutlineLoop RoundedRect(double w, double h, double r, bool hole = false, int segments = 6)
    {
        r = Math.Clamp(r, 0, Math.Min(w, h) / 2);
        if (r <= 0)
            return Rect(w, h, hole);
        var pts = new List<(double, double)>();
        var centers = new[] { (w / 2 - r, -h / 2 + r), (w / 2 - r, h / 2 - r), (-w / 2 + r, h / 2 - r), (-w / 2 + r, -h / 2 + r) };
        for (var c = 0; c < 4; c++)
        {
            var start = -Math.PI / 2 + c * Math.PI / 2;
            for (var i = 0; i <= segments; i++)
            {
                var a = start + Math.PI / 2 * i / segments;
                pts.Add((centers[c].Item1 + r * Math.Cos(a), centers[c].Item2 + r * Math.Sin(a)));
            }
        }

        return new OutlineLoop(pts, hole);
    }

    /// <summary>I (ou trilho) com mesas de larguras e espessuras próprias; v de 0 a d.</summary>
    internal static OutlineLoop IShape(double d, double bTop, double tTop, double bBot, double tBot, double tw) => Poly(
        (-bBot / 2, 0), (bBot / 2, 0), (bBot / 2, tBot), (tw / 2, tBot), (tw / 2, d - tTop), (bTop / 2, d - tTop),
        (bTop / 2, d), (-bTop / 2, d), (-bTop / 2, d - tTop), (-tw / 2, d - tTop), (-tw / 2, tBot), (-bBot / 2, tBot));

    /// <summary>
    /// Chapa fina dobrada: a linha média com espessura <paramref name="t"/> vira um polígono por deslocamento de ±t/2,
    /// com cantos em esquadria.
    /// </summary>
    internal static OutlineLoop ThinWalled(IReadOnlyList<(double U, double V)> centerline, double t)
    {
        var n = centerline.Count;
        var left = new (double U, double V)[n];
        var right = new (double U, double V)[n];
        for (var i = 0; i < n; i++)
        {
            var (nu, nv) = OffsetNormal(centerline, i);
            left[i] = (centerline[i].U + nu * t / 2, centerline[i].V + nv * t / 2);
            right[i] = (centerline[i].U - nu * t / 2, centerline[i].V - nv * t / 2);
        }

        return new OutlineLoop(left.Concat(right.Reverse()).ToArray(), false);
    }

    /// <summary>Normal à esquerda no vértice i, com o comprimento da esquadria (1/cos da meia-dobra).</summary>
    private static (double U, double V) OffsetNormal(IReadOnlyList<(double U, double V)> c, int i)
    {
        static (double, double) Normal((double U, double V) a, (double U, double V) b)
        {
            double du = b.U - a.U, dv = b.V - a.V, l = Math.Sqrt(du * du + dv * dv);
            return l > 0 ? (-dv / l, du / l) : (0, 0);
        }

        if (i == 0)
            return Normal(c[0], c[1]);
        if (i == c.Count - 1)
            return Normal(c[^2], c[^1]);
        var (au, av) = Normal(c[i - 1], c[i]);
        var (bu, bv) = Normal(c[i], c[i + 1]);
        double mu = au + bu, mv = av + bv, ml = Math.Sqrt(mu * mu + mv * mv);
        if (ml < 1e-12)
            return (au, av);
        mu /= ml;
        mv /= ml;
        var cos = mu * au + mv * av;
        var k = 1 / Math.Max(cos, 0.2);
        return (mu * k, mv * k);
    }

    /// <summary>Contorno real do catálogo, nos eixos centroidais da seção (x → u, y → v, perfil em pé).</summary>
    public static ProfileOutline FromContour(Reacao.Catalogs.Sections.SectionContour contour) =>
        new(contour.Loops.Select(l => new OutlineLoop(l.Points.Select(p => (p.X, p.Y)).ToArray(), l.IsHole)).ToArray());

    /// <summary>
    /// O mesmo contorno com o perfil deitado, no giro que o catálogo usa para <c>Section.Bounds</c>: o x da seção vai
    /// no z local e o y da seção no −y local, isto é, (u, v) → (−v, u).
    /// </summary>
    public ProfileOutline Lying() =>
        new(Loops.Select(l => new OutlineLoop(l.Points.Select(p => (-p.V, p.U)).ToArray(), l.IsHole)).ToArray());

    /// <summary>Contorno de um perfil de catálogo: o real (<c>Properties.Contour</c>) ou, sem ele, pelas cotas (mm).</summary>
    public static ProfileOutline? FromCatalog(CatalogProfile p)
    {
        if (p.Properties.Contour is { } contour)
            return FromContour(contour);

        double M(string k, double fallbackMm = double.NaN) =>
            (p.Dimensions.TryGetValue(k, out var v) ? v : fallbackMm) * 1e-3;
        bool Has(string k) => p.Dimensions.ContainsKey(k);

        OutlineLoop[] loops;
        switch (p.Shape)
        {
            case ProfileShape.ParallelFlangeI:
            case ProfileShape.TaperedFlangeI:
                loops = [IShape(M("d"), M("bf"), M("tf"), M("bf"), M("tf"), M("tw"))];
                break;
            case ProfileShape.MonosymmetricI:
                loops = Has("bf")
                    ? [IShape(M("d"), M("bf"), M("tfs"), M("bf"), M("tfi"), M("tw"))]
                    : [IShape(M("d"), M("bfs"), M("tfs"), M("bfi"), M("tfi"), M("tw"))];
                break;
            case ProfileShape.Rail:
                loops = [IShape(M("h"), M("c"), M("hc"), M("b"), M("hp"), M("tw"))];
                break;
            case ProfileShape.TaperedFlangeChannel:
            {
                double d = M("d"), b = M("bf"), tw = M("tw"), tf = M("tf");
                loops = [Poly((0, 0), (b, 0), (b, tf), (tw, tf), (tw, d - tf), (b, d - tf), (b, d), (0, d))];
                break;
            }
            case ProfileShape.Tee:
            {
                double d = M("d"), b = M("bf"), tw = M("tw"), tf = M("tf");
                loops = [Poly((-tw / 2, 0), (tw / 2, 0), (tw / 2, d - tf), (b / 2, d - tf), (b / 2, d), (-b / 2, d), (-b / 2, d - tf), (-tw / 2, d - tf))];
                break;
            }
            case ProfileShape.Angle:
            {
                double a = Has("a") ? M("a") : M("b"), b = M("b"), t = M("t");
                loops = [Poly((0, 0), (b, 0), (b, t), (t, t), (t, a), (0, a))];
                break;
            }
            case ProfileShape.RoundBar:
                loops = [Circle(M("d") / 2)];
                break;
            case ProfileShape.FlatBar:
                loops = [Rect(M("t"), M("b"))];
                break;
            case ProfileShape.CircularTube:
                loops = [Circle(M("d") / 2), Circle(M("d") / 2 - M("t"), hole: true)];
                break;
            case ProfileShape.RectangularTube:
            {
                double b = M("b"), h = M("h"), t = M("t"), r = M("r", 0);
                loops = [RoundedRect(b, h, r), RoundedRect(b - 2 * t, h - 2 * t, r - t, hole: true)];
                break;
            }
            case ProfileShape.ColdFormedChannel:
            {
                double bw = M("bw"), bf = M("bf"), t = M("t");
                loops = [ThinWalled([(bf, t / 2), (t / 2, t / 2), (t / 2, bw - t / 2), (bf, bw - t / 2)], t)];
                break;
            }
            case ProfileShape.ColdFormedLippedChannel:
            {
                double bw = M("bw"), bf = M("bf"), d = M("D"), t = M("t"), x = bf - t / 2;
                loops = [ThinWalled([(x, d), (x, t / 2), (t / 2, t / 2), (t / 2, bw - t / 2), (x, bw - t / 2), (x, bw - d)], t)];
                break;
            }
            case ProfileShape.ColdFormedAngle:
            {
                double a = M("a"), b = M("b"), t = M("t");
                loops = [ThinWalled([(b, t / 2), (t / 2, t / 2), (t / 2, a)], t)];
                break;
            }
            case ProfileShape.ColdFormedLippedAngle:
            {
                double a = M("a"), b = M("b"), d = M("D"), t = M("t");
                loops = [ThinWalled([(b - t / 2, d), (b - t / 2, t / 2), (t / 2, t / 2), (t / 2, a - t / 2), (d, a - t / 2)], t)];
                break;
            }
            case ProfileShape.ColdFormedZ:
            case ProfileShape.ColdFormedLippedZ:
            {
                double bw = M("bw"), t = M("t");
                double bs = Has("bf") ? M("bf") : M("bfs"), bi = Has("bf") ? M("bf") : M("bfi");
                var line = new List<(double, double)> { (-bi + t / 2, t / 2), (0, t / 2), (0, bw - t / 2), (bs - t / 2, bw - t / 2) };
                if (p.Shape == ProfileShape.ColdFormedLippedZ)
                {
                    double ds = Has("D") ? M("D") : M("Ds"), di = Has("D") ? M("D") : M("Di");
                    line.Insert(0, (-bi + t / 2, di));
                    line.Add((bs - t / 2, bw - ds));
                }

                loops = [ThinWalled(line, t)];
                break;
            }
            case ProfileShape.ColdFormedHat:
            {
                double bw = M("bw"), bf = M("bf"), d = M("D"), t = M("t");
                double xw = bf / 2 - t / 2, xl = bf / 2 - t + d;
                loops = [ThinWalled([(-xl, t / 2), (-xw, t / 2), (-xw, bw - t / 2), (xw, bw - t / 2), (xw, t / 2), (xl, t / 2)], t)];
                break;
            }
            case ProfileShape.ColdFormedTrapezoidalHat:
            {
                double h = M("h"), bt = M("bt"), bb = M("bb"), bf = M("bf"), t = M("t");
                loops = [ThinWalled([(-bb / 2 - bf, t / 2), (-bb / 2, t / 2), (-bt / 2, h - t / 2), (bt / 2, h - t / 2), (bb / 2, t / 2), (bb / 2 + bf, t / 2)], t)];
                break;
            }
            default:
                return null;
        }

        return loops.Any(l => l.Points.Any(q => double.IsNaN(q.U) || double.IsNaN(q.V))) ? null : new ProfileOutline(loops);
    }
}

/// <summary>Fonte dos contornos das seções do modelo.</summary>
public interface IProfileOutlineSource
{
    /// <summary>Contorno da seção; nulo quando não se conhece a forma (a barra fica só como linha).</summary>
    ProfileOutline? Find(Section section);
}

/// <summary>
/// Procura a seção pela designação (o nome da seção do núcleo) nos catálogos embutidos e nos perfis do usuário
/// (<see cref="Catalog.UserProfileRegistry"/>).
/// </summary>
public sealed class CatalogOutlineSource(Catalog.UserProfileRegistry? registry = null) : IProfileOutlineSource
{
    public static CatalogOutlineSource Instance { get; } = new(Catalog.UserProfileRegistry.Shared);

    private readonly Dictionary<string, ProfileOutline?> _cache = new(StringComparer.Ordinal);
    private readonly object _gate = new();
    private int _version = -1;

    public ProfileOutline? Find(Section section)
    {
        lock (_gate)
        {
            if (registry is not null && registry.Version != _version)
            {
                _cache.Clear();
                _version = registry.Version;
            }

            // O mesmo perfil em pé e deitado são contornos diferentes na tela.
            var key = section.AxisOnLocalY == SectionAxis.Y ? section.Name + "\u0001deitado" : section.Name;
            if (_cache.TryGetValue(key, out var cached))
                return cached;
            ProfileOutline? outline = null;
            try
            {
                // Seção composta (formato 11): o contorno montado pelas quatro partes.
                if (Catalog.CompositeReferences.Build(section.Profile, registry) is { Properties.Contour: { } contour })
                    outline = ProfileOutline.FromContour(contour);
                else if ((registry is null ? ProfileCatalogs.FindAll(section.Name).FirstOrDefault() : registry.Find(section.Name)) is { } profile)
                    outline = ProfileOutline.FromCatalog(profile);
                if (outline is not null && section.AxisOnLocalY == SectionAxis.Y)
                    outline = outline.Lying();
                outline ??= EquivalentRectangle(section);
            }
            catch (Exception e) when (e is ArgumentException or KeyNotFoundException or InvalidOperationException)
            {
                outline = null;
            }

            _cache[key] = outline;
            return outline;
        }
    }

    /// <summary>
    /// Retângulo com a mesma área e a mesma inércia em torno do y local (h = √(12 I_y / A), b = A / h), para a seção
    /// digitada que não é de catálogo nem paramétrica: a barra aparece com um volume da ordem do real em vez de linha.
    /// Nulo sem área ou inércia.
    /// </summary>
    public static ProfileOutline? EquivalentRectangle(Section section)
    {
        if (!(section.Area > 0) || !(section.InertiaY > 0) || !double.IsFinite(section.Area) || !double.IsFinite(section.InertiaY))
            return null;
        var h = Math.Sqrt(12 * section.InertiaY / section.Area);
        var b = section.Area / h;
        return new ProfileOutline([new OutlineLoop([(-b / 2, -h / 2), (b / 2, -h / 2), (b / 2, h / 2), (-b / 2, h / 2)], false)])
            { IsEquivalent = true };
    }
}
